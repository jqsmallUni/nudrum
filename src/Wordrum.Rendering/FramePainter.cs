using SkiaSharp;
using Wordrum.Core.Model;

namespace Wordrum.Rendering;

/// <summary>
/// What to draw. The preview shows everything; exports can leave the background out, or draw one layer only: the
/// lyrics (text, rhyme highlights, beat lines and the beat ruler) or the drum overlay.
/// </summary>
public sealed record PaintOptions
{
    public static readonly PaintOptions Default = new();

    public bool Background { get; init; } = true;

    public bool Lyrics { get; init; } = true;

    public bool Drums { get; init; } = true;
}

/// <summary>
/// The paint stage: draws a <see cref="FrameDescription"/> onto a Skia canvas in canvas units. The caller sets up the
/// transform from canvas units to output pixels, so the same frame paints at any resolution.
/// </summary>
public static class FramePainter
{
    public static void Paint(SKCanvas canvas, FrameDescription frame, PaintOptions? options = null)
    {
        options ??= PaintOptions.Default;
        var area = new SKRect(0, 0, frame.Width, frame.Height);

        int save = canvas.Save();
        try
        {
            canvas.ClipRect(area);
            using var paint = new SKPaint { IsAntialias = true };

            if (options.Background)
            {
                paint.Color = frame.Background;
                canvas.DrawRect(area, paint);
            }

            if (options.Lyrics)
            {
                if (frame.Lines.Count > 0)
                {
                    paint.Style = SKPaintStyle.Stroke;
                    foreach (LineItem line in frame.Lines)
                    {
                        paint.Color = line.Colour;
                        paint.StrokeWidth = line.Thickness;
                        canvas.DrawLine(line.X, 0, line.X, frame.Height, paint);
                    }
                    paint.Style = SKPaintStyle.Fill;
                }

                foreach (BandItem band in frame.Bands)
                {
                    paint.Color = band.Colour.WithAlpha((byte)(band.Colour.Alpha * band.Alpha));
                    canvas.DrawRect(band.Rect, paint);
                }

                foreach (GlyphItem glyph in frame.Glyphs)
                {
                    paint.Color = glyph.Colour.WithAlpha((byte)(glyph.Colour.Alpha * glyph.Alpha));
                    bool transformed = glyph.Clip is not null || glyph.Scale != 1 || glyph.ScaleX != 1;
                    if (transformed)
                    {
                        canvas.Save();
                        if (glyph.Clip is { } clip)
                            canvas.ClipRect(clip);
                        if (glyph.Scale != 1)
                            canvas.Scale(glyph.Scale, glyph.Scale, glyph.Pivot.X, glyph.Pivot.Y);
                        if (glyph.ScaleX != 1)
                            canvas.Scale(glyph.ScaleX, 1, glyph.X, glyph.Y);
                    }
                    canvas.DrawText(glyph.Blob, glyph.X, glyph.Y, paint);
                    if (transformed)
                        canvas.Restore();
                }

                foreach (BandItem overlay in frame.Overlays)
                {
                    paint.Color = overlay.Colour.WithAlpha((byte)(overlay.Colour.Alpha * overlay.Alpha));
                    canvas.DrawRect(overlay.Rect, paint);
                }
            }

            if (options.Drums)
                PaintSymbols(canvas, frame.Symbols, paint);

            if (options.Lyrics && frame.Ruler is { } ruler)
                PaintRuler(canvas, ruler, paint);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    /// <summary>
    /// Paints the frame centred in <paramref name="bounds"/>, scaled to fit with its aspect ratio kept, and returns
    /// the transform used (canvas units to <paramref name="bounds"/>' space) for hit testing.
    /// </summary>
    public static SKMatrix PaintFitted(SKCanvas canvas, FrameDescription frame, SKRect bounds, PaintOptions? options = null)
    {
        float scale = Math.Min(bounds.Width / frame.Width, bounds.Height / frame.Height);
        float dx = bounds.Left + (bounds.Width - frame.Width * scale) / 2;
        float dy = bounds.Top + (bounds.Height - frame.Height * scale) / 2;
        SKMatrix matrix = SKMatrix.CreateScaleTranslation(scale, scale, dx, dy);

        int save = canvas.Save();
        canvas.Concat(in matrix);
        Paint(canvas, frame, options);
        canvas.RestoreToCount(save);
        return matrix;
    }

    /// <summary>The drum overlay: each symbol filled or outlined, inverting what's behind it where it asks to.</summary>
    private static void PaintSymbols(SKCanvas canvas, List<SymbolItem> symbols, SKPaint paint)
    {
        foreach (SymbolItem symbol in symbols)
        {
            if (symbol.Alpha <= 0.002f || symbol.Size <= 0 || symbol.Shape == DrumSymbolShape.None)
                continue;
            float half = symbol.Size / 2, x = symbol.Centre.X, y = symbol.Centre.Y;
            paint.Color = symbol.Colour.WithAlpha((byte)Math.Clamp(symbol.Colour.Alpha * symbol.Alpha, 0, 255));
            paint.BlendMode = symbol.Invert ? SKBlendMode.Difference : SKBlendMode.SrcOver;
            paint.Style = symbol.Outline ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            paint.StrokeWidth = Math.Max(1, symbol.Size * 0.11f);
            paint.StrokeJoin = SKStrokeJoin.Miter;
            // An outline is drawn inside the symbol's size, so outlined and filled symbols are the same size.
            float inset = symbol.Outline ? paint.StrokeWidth / 2 : 0;
            switch (symbol.Shape)
            {
                case DrumSymbolShape.Dot:
                    canvas.DrawCircle(x, y, half - inset, paint);
                    break;
                case DrumSymbolShape.Square:
                {
                    float side = half * 0.85f - inset; // a square looks bigger than a dot or diamond of the same height
                    canvas.DrawRect(new SKRect(x - side, y - side, x + side, y + side), paint);
                    break;
                }
                case DrumSymbolShape.Diamond:
                {
                    float r = half - inset * 1.41f;
                    using var path = new SKPath();
                    path.MoveTo(x, y - r);
                    path.LineTo(x + r, y);
                    path.LineTo(x, y + r);
                    path.LineTo(x - r, y);
                    path.Close();
                    canvas.DrawPath(path, paint);
                    break;
                }
                case DrumSymbolShape.Star:
                {
                    float outer = half - inset * 1.5f, inner = outer * 0.45f;
                    using var path = new SKPath();
                    for (int k = 0; k < 10; k++)
                    {
                        float r = k % 2 == 0 ? outer : inner, angle = -MathF.PI / 2 + k * MathF.PI / 5;
                        float px = x + r * MathF.Cos(angle), py = y + r * MathF.Sin(angle);
                        if (k == 0)
                            path.MoveTo(px, py);
                        else
                            path.LineTo(px, py);
                    }
                    path.Close();
                    canvas.DrawPath(path, paint);
                    break;
                }
                case DrumSymbolShape.Line:
                {
                    float w = Math.Max(1.5f, symbol.Size * 0.16f) / 2;
                    canvas.DrawRect(new SKRect(x - w + inset, y - half + inset, x + w - inset, y + half - inset), paint);
                    break;
                }
            }
        }
        paint.BlendMode = SKBlendMode.SrcOver;
        paint.Style = SKPaintStyle.Fill;
    }

    /// <summary>The beat ruler: its rounded strip, the ticks and numbers clipped to it, and the playhead with its cap.</summary>
    private static void PaintRuler(SKCanvas canvas, RulerFrame ruler, SKPaint paint)
    {
        var shape = new SKRoundRect(ruler.Strip, ruler.Radius);
        paint.Style = SKPaintStyle.Fill;
        paint.Color = ruler.Background;
        canvas.DrawRoundRect(shape, paint);

        int save = canvas.Save();
        canvas.ClipRoundRect(shape, antialias: true);
        foreach (RectItem tick in ruler.Ticks)
        {
            paint.Color = tick.Colour;
            canvas.DrawRect(tick.Rect, paint);
        }
        foreach (LabelItem label in ruler.Labels)
        {
            using var font = new SKFont(label.Typeface, label.Size);
            paint.Color = label.Colour;
            canvas.DrawText(label.Text, label.X, label.Y, font, paint);
        }
        if (ruler.Playhead is { } head)
        {
            paint.Color = head.Colour;
            canvas.DrawRect(new SKRect(head.X - head.Width / 2, head.Top, head.X + head.Width / 2, head.Bottom), paint);
            using var cap = new SKPath();
            cap.MoveTo(head.X - head.CapWidth / 2, head.Top);
            cap.LineTo(head.X + head.CapWidth / 2, head.Top);
            cap.LineTo(head.X, head.Top + head.CapHeight);
            cap.Close();
            canvas.DrawPath(cap, paint);
        }
        canvas.RestoreToCount(save);

        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 1;
        paint.Color = ruler.Border;
        canvas.DrawRoundRect(shape, paint);
        paint.Style = SKPaintStyle.Fill;
    }
}
