using System.Runtime.Loader;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace SiennaEditor;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        RegisterMacBundleLibraries();
        UiText.Initialize();
        if (CommandLine.IsCommand(args)) return CommandLine.Run(args);
        string[] paths = DesktopFileActivation.GetPaths(args);
        using var activation = new DesktopFileActivation();
        if (!activation.TryBecomePrimary())
        {
            if (DesktopFileActivation.SendAsync(paths).GetAwaiter().GetResult()) return 0;
            if (!activation.TryBecomePrimary()) return 1;
        }
        return AppBuilder.Configure(() => new App { DesktopActivation = activation })
            .UsePlatformDetect().StartWithClassicDesktopLifetime(paths);
    }

    private static void RegisterMacBundleLibraries()
    {
        if (!OperatingSystem.IsMacOS() || Path.GetDirectoryName(Environment.ProcessPath) is not { } executableDirectory)
            return;
        string libraries = Path.GetFullPath(Path.Combine(executableDirectory, "..", "Resources", "lib"));
        if (!Directory.Exists(libraries)) return;
        // The signed macOS bundle stores managed sidecars as resources, separate from the native host.
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name is not ("CriFsV2Lib" or "CriFsV2Lib.Definitions")) return null;
            string path = Path.Combine(libraries, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
    }
}

public sealed class App : Application
{
    internal DesktopFileActivation? DesktopActivation { get; init; }

    public override void Initialize()
    {
        Name = "Sienna Editor";
        UiText.InstallResources(this);
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null)
        {
            Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml")
        });
        UiPalette.Initialize(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new EditorWindow();
            desktop.MainWindow = window;
            var pending = new Queue<string>(desktop.Args ?? []);
            var lifetime = this.TryGetFeature<IActivatableLifetime>();
            bool opened = false, opening = false;
            if (lifetime is not null) lifetime.Activated += FileActivated;
            window.BecameIdle += Drain;
            DesktopActivation?.Listen(paths => Dispatcher.UIThread.Post(() => Enqueue(paths)));
            window.Opened += (_, _) =>
            {
                opened = true;
                Drain();
            };
            window.Closed += (_, _) =>
            {
                opened = false;
                window.BecameIdle -= Drain;
                if (lifetime is not null) lifetime.Activated -= FileActivated;
            };

            void FileActivated(object? sender, ActivatedEventArgs args)
            {
                if (args is not FileActivatedEventArgs files) return;
                Dispatcher.UIThread.Post(() => Enqueue(files.Files.Select(file => file.TryGetLocalPath()).OfType<string>()));
            }

            void Enqueue(IEnumerable<string> paths)
            {
                foreach (string path in paths)
                    if (!pending.Contains(path)) pending.Enqueue(path);
                if (opened)
                {
                    if (window.WindowState == Avalonia.Controls.WindowState.Minimized)
                        window.WindowState = Avalonia.Controls.WindowState.Normal;
                    window.Activate();
                }
                Drain();
            }

            async void Drain()
            {
                if (!opened || opening || window.IsBusy) return;
                opening = true;
                try
                {
                    while (opened && !window.IsBusy && pending.TryDequeue(out string? path))
                        await window.OpenAssociatedPathAsync(path);
                }
                finally
                {
                    opening = false;
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
