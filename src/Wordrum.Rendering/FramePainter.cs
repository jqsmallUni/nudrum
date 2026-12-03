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
                if (frame.Grid is { } grid)
                    PaintGrid(canvas, grid, paint);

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

    /// <summary>
    /// The drum overlay. Each symbol is drawn turned by its rotation, filled or outlined, with its glow (a blurred copy
    /// behind it) and its own blur; one that inverts is drawn into a layer that's blended onto the frame by difference,
    /// glow and all, as the designs do.
    /// </summary>
    private static void PaintSymbols(SKCanvas canvas, List<SymbolItem> symbols, SKPaint paint)
    {
        foreach (SymbolItem symbol in symbols)
        {
            if (symbol.Alpha <= 0.002f || symbol.Size <= 0 || symbol.Shape == DrumSymbolShape.None)
                continue;
            int save = canvas.Save();
            if (symbol.Invert)
            {
                float reach = symbol.Size + symbol.GlowRadius * 3;
                using var blend = new SKPaint { BlendMode = SKBlendMode.Difference };
                canvas.SaveLayer(new SKRect(symbol.Centre.X - reach, symbol.Centre.Y - reach, symbol.Centre.X + reach, symbol.Centre.Y + reach), blend);
            }
            if (symbol.Rotation != 0)
                canvas.RotateDegrees(symbol.Rotation, symbol.Centre.X, symbol.Centre.Y);

            using SKPath path = SymbolPath(symbol, out float stroke);
            paint.StrokeWidth = stroke;
            paint.StrokeJoin = SKStrokeJoin.Miter;
            paint.Style = symbol.Outline ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            // Glow and blur work as Figma's do: the drawn shape is blurred as a picture (a layer with a Gaussian image
            // filter), not by its outline, so thin shapes such as hi-hat ticks soften instead of vanishing (the GPU's
            // outline blur drops thin rounded shapes). Figma's blur value is twice the Gaussian's deviation.
            SKRect bounds = SKRect.Create(symbol.Centre.X - symbol.Size * 2, symbol.Centre.Y - symbol.Size * 2, symbol.Size * 4, symbol.Size * 4);
            bounds.Inflate(symbol.GlowRadius * 3 + symbol.Blur * 2, symbol.GlowRadius * 3 + symbol.Blur * 2);
            if (symbol.Glow > 0 && symbol.GlowRadius > 0)
            {
                using var glowFilter = SKImageFilter.CreateBlur(symbol.GlowRadius, symbol.GlowRadius);
                using var glowLayer = new SKPaint { ImageFilter = glowFilter };
                canvas.SaveLayer(bounds, glowLayer);
                paint.Color = symbol.Colour.WithAlpha((byte)Math.Clamp(symbol.Colour.Alpha * symbol.Alpha * symbol.Glow, 0, 255));
                canvas.DrawPath(path, paint);
                canvas.Restore();
            }
            float sigma = symbol.Blur / 2;
            using SKImageFilter? softFilter = sigma > 0.01f ? SKImageFilter.CreateBlur(sigma, sigma) : null;
            using var softLayer = new SKPaint { ImageFilter = softFilter };
            if (softFilter is not null)
                canvas.SaveLayer(bounds, softLayer);
            paint.Color = symbol.Colour.WithAlpha((byte)Math.Clamp(symbol.Colour.Alpha * symbol.Alpha, 0, 255));
            canvas.DrawPath(path, paint);
            canvas.RestoreToCount(save);
        }
        paint.Style = SKPaintStyle.Fill;
    }

    /// <summary>
    /// A symbol's outline, centred on it, upright. An outline is drawn inside the symbol's size (so outlined and filled
    /// symbols are the same size); <paramref name="stroke"/> is its width.
    /// </summary>
    private static SKPath SymbolPath(SymbolItem symbol, out float stroke)
    {
        float half = symbol.Size / 2, x = symbol.Centre.X, y = symbol.Centre.Y;
        stroke = Math.Max(1, symbol.Size * 0.11f);
        float inset = symbol.Outline ? stroke / 2 : 0;
        var path = new SKPath();
        switch (symbol.Shape)
        {
            case DrumSymbolShape.Dot:
                path.AddCircle(x, y, half - inset);
                break;
            case DrumSymbolShape.Square:
            {
                float side = half * 0.85f - inset; // a square looks bigger than a dot or diamond of the same height
                path.AddRect(new SKRect(x - side, y - side, x + side, y + side));
                break;
            }
            case DrumSymbolShape.Diamond:
            {
                float r = half - inset * 1.41f;
                path.MoveTo(x, y - r);
                path.LineTo(x + r, y);
                path.LineTo(x, y + r);
                path.LineTo(x - r, y);
                path.Close();
                break;
            }
            case DrumSymbolShape.Star:
                AddStar(path, x, y, half - inset * 1.5f, 0.45f, 5, -MathF.PI / 2);
                break;
            case DrumSymbolShape.Cog:
                // Eight points, the notches at 60% of the radius, and a hole of a quarter of it, after the designs' snare.
                AddStar(path, x, y, half - inset * 1.5f, 0.6f, 8, 0);
                path.AddCircle(x, y, half * 0.25f, SKPathDirection.CounterClockwise);
                path.FillType = SKPathFillType.EvenOdd;
                break;
            case DrumSymbolShape.Line:
            {
                // A tick 0.235 as wide as it's tall, its ends rounded, like the designs' hi-hats.
                float w = Math.Max(1.5f, symbol.Size * 0.235f) / 2;
                path.AddRoundRect(new SKRect(x - w + inset, y - half + inset, x + w - inset, y + half - inset), w, w);
                break;
            }
        }
        return path;
    }

    /// <summary>A star of <paramref name="points"/> points, its notches at <paramref name="inner"/> of its radius.</summary>
    private static void AddStar(SKPath path, float x, float y, float outer, float inner, int points, float start)
    {
        for (int k = 0; k < points * 2; k++)
        {
            float r = k % 2 == 0 ? outer : outer * inner, angle = start + k * MathF.PI / points;
            float px = x + r * MathF.Cos(angle), py = y + r * MathF.Sin(angle);
            if (k == 0)
                path.MoveTo(px, py);
            else
                path.LineTo(px, py);
        }
        path.Close();
    }

    /// <summary>
    /// The grid ruler, behind the text: each line a vertical gradient, clear at both ends; the syllables' marks (ticks,
    /// or diamonds that may glow); and the beat numbers.
    /// </summary>
    private static void PaintGrid(SKCanvas canvas, GridFrame grid, SKPaint paint)
    {
        foreach (GridLineItem line in grid.Lines)
        {
            if (line.Bottom <= line.Top)
                continue;
            float fade = Math.Clamp(line.Fade, 0, 0.5f);
            using var shader = SKShader.CreateLinearGradient(new SKPoint(line.X, line.Top), new SKPoint(line.X, line.Bottom),
                [line.Colour.WithAlpha(0), line.Colour, line.Colour, line.Colour.WithAlpha(0)], [0, fade, 1 - fade, 1], SKShaderTileMode.Clamp);
            paint.Shader = shader;
            canvas.DrawRect(new SKRect(line.X - line.Width / 2, line.Top, line.X + line.Width / 2, line.Bottom), paint);
            paint.Shader = null;
        }

        foreach (MarkItem mark in grid.Marks)
        {
            if (mark.Alpha <= 0.002f || mark.Height <= 0)
                continue;
            using var path = new SKPath();
            float w = mark.Width / 2, h = mark.Height / 2;
            if (mark.Shape == SyllableMark.Diamond)
            {
                path.MoveTo(mark.X, mark.Y - h);
                path.LineTo(mark.X + w, mark.Y);
                path.LineTo(mark.X, mark.Y + h);
                path.LineTo(mark.X - w, mark.Y);
                path.Close();
            }
            else
            {
                float radius = Math.Min(w, h);
                path.AddRoundRect(new SKRect(mark.X - w, mark.Y - h, mark.X + w, mark.Y + h), radius, radius);
            }
            if (mark.Glow > 0 && mark.GlowRadius > 0)
            {
                using var glow = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, mark.GlowRadius);
                paint.MaskFilter = glow;
                paint.Color = mark.Colour.WithAlpha((byte)Math.Clamp(mark.Colour.Alpha * mark.Alpha * mark.Glow, 0, 255));
                canvas.DrawPath(path, paint);
                paint.MaskFilter = null;
            }
            paint.Color = mark.Colour.WithAlpha((byte)Math.Clamp(mark.Colour.Alpha * mark.Alpha, 0, 255));
            canvas.DrawPath(path, paint);
        }

        foreach (LabelItem label in grid.Labels)
        {
            using var font = new SKFont(label.Typeface, label.Size);
            paint.Color = label.Colour;
            canvas.DrawText(label.Text, label.X, label.Y, font, paint);
        }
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
