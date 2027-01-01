using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle;
using SkiaSharp;
using static SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.InMatch.InMatchProfile;

namespace SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.InMatch;

/// <summary>The same character drawn for the player's window and for the rival's.</summary>
internal sealed record InMatchPortraits(SKImage Player, SKImage Rival) : IDisposable
{
    public void Dispose()
    {
        Player.Dispose();
        Rival.Dispose();
    }
}

internal sealed class InMatchRenderer(InMatchAssets assets) : IDisposable
{
    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear);
    private static readonly SKColor Pitch = new(38, 112, 104);
    private readonly ChronicleTextEffects effects = new(assets.Font, assets.Atlas, FrameWidth, FrameHeight);

    public WriteableBitmap Render(ChronicleLayout body, ChronicleLine name, int visible, InMatchPortraits? portraits, bool isRival)
    {
        var bitmap = new WriteableBitmap(new PixelSize(FrameWidth, FrameHeight), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var pixels = bitmap.Lock();
            using var output = SKSurface.Create(new SKImageInfo(FrameWidth, FrameHeight, SKColorType.Bgra8888, SKAlphaType.Premul),
                pixels.Address, pixels.RowBytes);
            var canvas = output.Canvas;
            canvas.Clear(Pitch);
            DrawWindow(canvas, isRival ? assets.Rival : assets.Player, isRival ? portraits?.Rival : portraits?.Player,
                body, name, visible, isRival);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private void DrawWindow(SKCanvas canvas, InMatchWindow window, SKImage? portrait, ChronicleLayout body,
        ChronicleLine name, int visible, bool isRival)
    {
        double widest = body.Lines.Max(line => Width(line, assets.Font, BodySize));
        double nameWidth = Width(name, assets.Font, NameSize);
        double grow = Math.Clamp((widest - 370) / (TextWidth - 370), 0, 1);
        double growName = Math.Clamp((nameWidth - 78) / (NameWidth - 78), 0, 1);
        canvas.DrawImage(window.Base, Place(-140, 181, 730 * (1 + 0.33 * grow), 180), Sampling);
        foreach (var pattern in window.Patterns)
            canvas.DrawImage(pattern, Place(314 + 242 * grow, 179, 224, 180), Sampling);
        canvas.DrawImage(window.Line, Place(11, 179, 676, 32), Sampling);
        if (name.Glyphs.Count > 0)
            canvas.DrawImage(window.Name, Place(157, 122, 172 * (1 + 2.023 * growName), 128), Sampling);

        if (portrait is not null)
        {
            var area = Place(-38, 133, PortraitSize, PortraitSize);
            canvas.SaveLayer();
            canvas.DrawImage(portrait, area, Sampling);
            using var mask = new SKPaint { BlendMode = SKBlendMode.DstIn };
            canvas.DrawImage(window.PortraitMask, area, Sampling, mask);
            canvas.Restore();
        }

        double first = TextCenterY - (body.Lines.Count - 1) * LineStep / 2;
        bool tooTall = body.Lines.Count > MaximumLines;
        for (int i = 0; i < body.Lines.Count; i++)
        {
            double excess = Width(body.Lines[i], assets.Font, BodySize) - TextWidth;
            if (excess <= 0 && !tooTall) continue;
            using var warning = new SKPaint { Color = new SKColor(255, 40, 40, 110) };
            double middle = first + i * LineStep;
            canvas.DrawRect(tooTall ? Place(TextLeft, middle - LineStep / 2, TextWidth + Math.Max(0, excess), LineStep)
                : Place(TextLeft + TextWidth, middle - LineStep / 2, excess, LineStep), warning);
        }
        using (var limit = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 110),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1,
            PathEffect = SKPathEffect.CreateDash([8, 6], 0)
        })
            canvas.DrawRect(Place(TextLeft, TextCenterY - TextHeight / 2, TextWidth, TextHeight), limit);

        effects.DrawText(canvas, body.Lines.Select((line, i) => (line,
                Start(TextLeft, Width(line, assets.Font, BodySize)), Top(first + i * LineStep, BodySize))),
            BodySize, visible, 2, new SKPoint3(1, 1, 1), new SKPoint3(20 / 255f, 20 / 255f, 20 / 255f));
        if (name.Glyphs.Count > 0)
            effects.DrawText(canvas, [(name, Start(NameLeft, nameWidth), Top(NameCenterY, NameSize))],
                NameSize, int.MaxValue, 2.5f, new SKPoint3(1, 216 / 255f, 59 / 255f), new SKPoint3(59 / 255f, 47 / 255f, 0));

        // The rival's window mirrors the player's, with the text against the other side.
        double Start(double edge, double width) => isRival ? FrameWidth - edge - width : edge;

        SKRect Place(double x, double y, double width, double height)
        {
            double start = Start(x, width);
            return new((float)start, (float)(y - FrameTop), (float)(start + width), (float)(y - FrameTop + height));
        }

        // Letters sit slightly above the middle of their cell on screen.
        double Top(double middle, double size) => middle - FrameTop - 1.4 - assets.Font.CellHeight * assets.Font.VerticalScale * size / 2;
    }

    public void Dispose() => effects.Dispose();
}

internal sealed class InMatchPreviewCanvas : Control
{
    private WriteableBitmap? frame;

    public void Show(WriteableBitmap? next)
    {
        frame?.Dispose();
        frame = next;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 960;
        return new Size(width, width * FrameHeight / FrameWidth);
    }

    public override void Render(DrawingContext context)
    {
        if (frame is not null) context.DrawImage(frame, new Rect(frame.Size), new Rect(Bounds.Size));
    }
}
