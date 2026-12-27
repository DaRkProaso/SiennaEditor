using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SiennaEditor;

internal sealed class DesktopFileActivation : IDisposable
{
    private const int MaximumMessageBytes = 1024 * 1024;
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(5);
    private static readonly string Endpoint = "sienna-" + Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Environment.UserName + "\n" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))))[..24];

    private readonly Mutex mutex = new(false, Endpoint);
    private readonly CancellationTokenSource stopping = new();
    private Task? listener;
    private bool ownsMutex;

    internal bool TryBecomePrimary()
    {
        try { ownsMutex = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        return ownsMutex;
    }

    internal static string[] GetPaths(IEnumerable<string> arguments) =>
        arguments.Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath).ToArray();

    internal static async Task<bool> SendAsync(string[] paths)
    {
        using var timeout = new CancellationTokenSource(ConnectionTimeout);
        try
        {
            using var pipe = new NamedPipeClientStream(".", Endpoint, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            byte[] message = JsonSerializer.SerializeToUtf8Bytes(paths);
            if (message.Length > MaximumMessageBytes) return false;
            byte[] header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, message.Length);
            await pipe.WriteAsync(header, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(message, timeout.Token).ConfigureAwait(false);
            return await pipe.ReadAsync(header.AsMemory(0, 1), timeout.Token).ConfigureAwait(false) == 1 && header[0] == 1;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            Trace.WriteLine(error);
            return false;
        }
    }

    internal void Listen(Action<string[]> activate) => listener = ListenAsync(activate, stopping.Token);

    private static async Task ListenAsync(Action<string[]> activate, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Endpoint, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
                request.CancelAfter(ConnectionTimeout);
                byte[] header = new byte[sizeof(int)];
                await pipe.ReadExactlyAsync(header, request.Token).ConfigureAwait(false);
                int length = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (length <= 0 || length > MaximumMessageBytes) continue;
                byte[] payload = new byte[length];
                await pipe.ReadExactlyAsync(payload, request.Token).ConfigureAwait(false);
                if (JsonSerializer.Deserialize<string[]>(payload) is not { } paths ||
                    paths.Any(path => path is null || !Path.IsPathFullyQualified(path))) continue;
                activate(GetPaths(paths));
                await pipe.WriteAsync(new byte[] { 1 }, request.Token).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException error)
            {
                Trace.WriteLine(error);
                return;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or JsonException or ArgumentException)
            {
                if (token.IsCancellationRequested) return;
                Trace.WriteLine(error);
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        try { listener?.GetAwaiter().GetResult(); }
        finally
        {
            stopping.Dispose();
            if (ownsMutex) mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
