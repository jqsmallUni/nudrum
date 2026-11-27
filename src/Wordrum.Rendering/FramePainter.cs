using SkiaSharp;

namespace Wordrum.Rendering;

/// <summary>
/// What to draw. The preview shows everything; exports can leave the background out, or draw one layer only: the
/// lyrics (text, rhyme highlights, beat lines and the beat ruler) or the drum effects.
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

            if (options.Drums)
                PaintEffects(canvas, frame.Effects, paint);
            if (!options.Lyrics)
                return;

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

            if (frame.Ruler is { } ruler)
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

    /// <summary>Drum effects: glows as radial gradients, rings as outlines, dots filled.</summary>
    private static void PaintEffects(SKCanvas canvas, List<EffectItem> effects, SKPaint paint)
    {
        foreach (EffectItem effect in effects)
        {
            if (effect.Alpha <= 0.002f || effect.Radius <= 0)
                continue;
            SKColor colour = effect.Colour.WithAlpha((byte)Math.Clamp(effect.Colour.Alpha * effect.Alpha, 0, 255));
            switch (effect.Shape)
            {
                case EffectShape.Glow:
                    using (var shader = SKShader.CreateRadialGradient(effect.Centre, effect.Radius,
                        [colour, colour.WithAlpha((byte)(colour.Alpha * 0.6f)), colour.WithAlpha(0)], [0, 0.3f, 1], SKShaderTileMode.Clamp))
                    {
                        paint.Shader = shader;
                        canvas.DrawCircle(effect.Centre, effect.Radius, paint);
                        paint.Shader = null;
                    }
                    break;
                case EffectShape.Ring:
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = effect.Stroke;
                    paint.Color = colour;
                    canvas.DrawCircle(effect.Centre, effect.Radius, paint);
                    paint.Style = SKPaintStyle.Fill;
                    break;
                case EffectShape.Dot:
                    paint.Color = colour;
                    canvas.DrawCircle(effect.Centre, effect.Radius, paint);
                    break;
            }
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
