using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using static SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle.ChroniclePreviewCanvas;

namespace SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle;

internal sealed class ChronicleTextEffects : IDisposable
{
    private const int Padding = 4;
    private readonly int width, height;
    private readonly int cellHeight;
    private readonly double scaleX, scaleY;
    private readonly int rubyCellHeight;
    private readonly SKImage[] atlas;
    private readonly SKSurface mask;
    private const string OutlineShader = """
        uniform shader glyphMask;
        uniform float radius;
        uniform float3 fillColor;
        uniform float3 outlineColor;

        half4 main(float2 p)
        {
            half center = glyphMask.eval(p).a;
            half coverage = center;
            float diagonal = radius * 0.707107;
            coverage = max(coverage, glyphMask.eval(p + float2(radius, 0)).a);
            coverage = max(coverage, glyphMask.eval(p - float2(radius, 0)).a);
            coverage = max(coverage, glyphMask.eval(p + float2(0, radius)).a);
            coverage = max(coverage, glyphMask.eval(p - float2(0, radius)).a);
            coverage = max(coverage, glyphMask.eval(p + float2(diagonal, diagonal)).a);
            coverage = max(coverage, glyphMask.eval(p - float2(diagonal, diagonal)).a);
            coverage = max(coverage, glyphMask.eval(p + float2(diagonal, -diagonal)).a);
            coverage = max(coverage, glyphMask.eval(p - float2(diagonal, -diagonal)).a);
            return half4(mix(outlineColor, fillColor, center) * coverage, coverage);
        }
        """;
    private readonly SKRuntimeEffect outlineEffect;

    public ChronicleTextEffects(ChronicleFont font, SKImage[] atlas, int width = FrameWidth, int height = PanelHeight)
    {
        this.width = width;
        this.height = height;
        cellHeight = font.CellHeight;
        scaleX = font.HorizontalScale;
        scaleY = font.VerticalScale;
        rubyCellHeight = font.Ruby?.CellHeight ?? 0;
        this.atlas = atlas;
        outlineEffect = SKRuntimeEffect.CreateShader(OutlineShader, out string error)
            ?? throw new InvalidOperationException(error);
        mask = SKSurface.Create(new SKImageInfo(width + 2 * Padding, height + 2 * Padding));
    }

    public WriteableBitmap Render(ChronicleLayout body, ChronicleLine name, int visible, double textOrigin)
    {
        var bitmap = new WriteableBitmap(new PixelSize(FrameWidth, PanelHeight), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var pixels = bitmap.Lock();
            using var output = SKSurface.Create(new SKImageInfo(FrameWidth, PanelHeight, SKColorType.Bgra8888, SKAlphaType.Premul),
                pixels.Address, pixels.RowBytes);
            var canvas = output.Canvas;
            canvas.Clear(SKColors.Transparent);

            double y = TextY;
            mask.Canvas.Clear(SKColors.Transparent);
            foreach (var line in body.Lines)
            {
                if (y >= PanelHeight + Padding) break;
                DrawLine(line, textOrigin, y, scaleX, scaleY, visible);
                y += LineStep;
            }
            Compose(canvas, 2.7f, new SKPoint3(1, 1, 1), new SKPoint3(20 / 255f, 20 / 255f, 20 / 255f),
                RubyTop(TextY, scaleY), y - LineStep + cellHeight * scaleY);

            if (name.Glyphs.Count > 0)
            {
                mask.Canvas.Clear(SKColors.Transparent);
                DrawLine(name, SpeakerX, SpeakerY, scaleX * 0.8, scaleY * 0.8, int.MaxValue);
                Compose(canvas, 2.7f, new SKPoint3(1, 216 / 255f, 59 / 255f), new SKPoint3(59 / 255f, 47 / 255f, 0),
                    RubyTop(SpeakerY, scaleY * 0.8), SpeakerY + cellHeight * scaleY * 0.8);
            }
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Draws lines at any size relative to the dialogue text of Chronicle Mode.</summary>
    internal void DrawText(SKCanvas output, IEnumerable<(ChronicleLine Line, double X, double Y)> lines, double size,
        int visible, float outlineWidth, SKPoint3 fill, SKPoint3 outline)
    {
        mask.Canvas.Clear(SKColors.Transparent);
        double left = width, top = height, right = 0, bottom = 0;
        foreach (var (line, x, y) in lines)
        {
            DrawLine(line, x, y, scaleX * size, scaleY * size, visible);
            top = Math.Min(top, RubyTop(y, scaleY * size));
            bottom = Math.Max(bottom, y + cellHeight * scaleY * size);
            left = Math.Min(left, x);
            right = Math.Max(right, x + line.Width * scaleX * size);
        }
        if (bottom > top && right > left)
            Compose(output, outlineWidth, fill, outline, top, bottom, Math.Max(0, left - 2 * Padding), Math.Min(width, right + 2 * Padding));
    }

    private void DrawLine(ChronicleLine line, double x, double y, double scaleX, double scaleY, int visible)
    {
        foreach (var (glyph, offset, order) in line.Glyphs)
        {
            if (order > visible) break;
            DrawGlyph(glyph, x + offset * scaleX, y, scaleX, scaleY, cellHeight);
        }
        foreach (var (glyph, offset, order) in line.Readings)
        {
            if (order > visible) break;
            DrawGlyph(glyph, x + offset * scaleX, RubyTop(y, scaleY), scaleX * ChronicleFont.RubyScale,
                scaleY * ChronicleFont.RubyScale, rubyCellHeight);
        }
    }

    internal const double RubyLift = 5;

    private double RubyTop(double top, double scaleY) =>
        rubyCellHeight == 0 ? top : top - (rubyCellHeight - 10) * scaleY * ChronicleFont.RubyScale - RubyLift;

    private void DrawGlyph(ChronicleGlyph glyph, double left, double top, double scaleX, double scaleY, int height)
    {
        if (left >= width + Padding) return;
        var source = new SKRect(glyph.X, glyph.Y, glyph.X + glyph.Width, glyph.Y + height);
        var target = new SKRect((float)(left + Padding), (float)(top + Padding),
            (float)(left + Padding + glyph.Width * scaleX), (float)(top + Padding + height * scaleY));
        mask.Canvas.DrawImage(atlas[glyph.Channel], source, target, new SKSamplingOptions(SKFilterMode.Linear));
    }

    private void Compose(SKCanvas output, float radius, SKPoint3 fill, SKPoint3 outline, double top, double bottom,
        double left = 0, double? right = null)
    {
        using var coverage = mask.Snapshot();
        using var glyphMask = coverage.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal,
            new SKSamplingOptions(SKFilterMode.Linear), SKMatrix.CreateTranslation(-Padding, -Padding));
        var uniforms = new SKRuntimeEffectUniforms(outlineEffect)
        {
            ["radius"] = radius,
            ["fillColor"] = fill,
            ["outlineColor"] = outline
        };
        var children = new SKRuntimeEffectChildren(outlineEffect) { ["glyphMask"] = glyphMask };
        using var shader = outlineEffect.ToShader(uniforms, children);
        using var paint = new SKPaint { Shader = shader };
        output.DrawRect((float)left, (float)top - Padding, (float)((right ?? width) - left), (float)(bottom - top + 2 * Padding), paint);
    }

    public void Dispose()
    {
        mask.Dispose();
        outlineEffect.Dispose();
    }
}
