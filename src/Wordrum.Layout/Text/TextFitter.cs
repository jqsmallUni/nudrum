using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Fonts;

namespace Wordrum.Layout.Text;

/// <summary>
/// A syllable shaped and fitted to its slot, ready to draw. <see cref="Positions"/> are relative to the run's
/// origin on the baseline and already include <see cref="ScaleX"/>. <see cref="InkBounds"/> is the drawn area
/// relative to the same origin. The <see cref="Blob"/> is immutable, so the render thread can draw it at any time.
/// </summary>
public sealed record FittedText(
    string Text,
    SKTypeface Typeface,
    float Weight,
    float Width,
    float Size,
    float ScaleX,
    ushort[] Glyphs,
    SKPoint[] Positions,
    int[] Clusters,
    float AdvanceWidth,
    SKRect InkBounds,
    SKTextBlob? Blob);

/// <summary>
/// Fits text into a slot of a given width: first by moving the variable-font axes along the fitting curve, then by
/// stretching horizontally (<c>ScaleX</c>) for the rest (Docs/PLAN.md §6.2). Ported from the legacy
/// <c>FontTypefaceConfiguration.ScaleFont</c> and <c>VerseTextStyler</c>.
/// </summary>
public static class TextFitter
{
    /// <summary>Axis values for a font with no fitting: Roboto's defaults.</summary>
    public const float DefaultWeight = 400;
    public const float DefaultWidth = 100;

    /// <param name="capStretch">Limit stretching to <see cref="LyricStyle.MaxScaleX"/>; used for a word's last syllable, which may end before its slot does.</param>
    public static FittedText Fit(FontFace face, string text, float slotWidth, float size, LyricStyle style, bool capStretch)
    {
        ShapedText shaped = face.Shape(text);
        int count = shaped.Glyphs.Length;
        slotWidth = Math.Max(1f, slotWidth);

        float weight = DefaultWeight;
        float width = DefaultWidth;
        SKTypeface typeface = face.Typeface;
        if (style.AxisFitting && count > 0)
        {
            float naturalWidth = shaped.Width * size;
            float naturalScale = naturalWidth > 0 ? slotWidth / naturalWidth : 1f;
            float curve = (float)Math.Max(0.01, style.FitCurve);
            float Transform(float proportion) => 1 - MathF.Pow(1 - Math.Clamp(proportion, 0, 1), curve);
            weight = Lerp(0.2f, 1.2f, 300, (float)style.Weight, naturalScale, Transform);
            width = Lerp(0.4f, 1f, 100, 75, naturalScale, Transform);
            typeface = face.GetTypeface(weight, width);
        }

        // HarfBuzz shapes at the default axes. Advances at the fitted axes come from Skia, with HarfBuzz's kerning
        // (its advance minus the plain glyph advance at the default axes) carried over.
        float[] advances = new float[count];
        float[] defaultAdvances = new float[count];
        using (var fitted = new SKFont(typeface, size))
            fitted.GetGlyphWidths(shaped.Glyphs, advances, Span<SKRect>.Empty);
        using (var plain = new SKFont(face.Typeface, size))
            plain.GetGlyphWidths(shaped.Glyphs, defaultAdvances, Span<SKRect>.Empty);

        float measured = 0;
        for (int i = 0; i < count; i++)
        {
            advances[i] += shaped.Advances[i] * size - defaultAdvances[i];
            measured += advances[i];
        }

        float scaleX = measured > 0 ? slotWidth / measured : 1f;
        if (capStretch && scaleX > style.MaxScaleX)
            scaleX = (float)style.MaxScaleX;

        var positions = new SKPoint[count];
        float x = 0;
        for (int i = 0; i < count; i++)
        {
            positions[i] = new SKPoint((x + shaped.OffsetsX[i] * size) * scaleX, shaped.OffsetsY[i] * size);
            x += advances[i];
        }

        using var font = new SKFont(typeface, size) { ScaleX = scaleX, Subpixel = true, Edging = SKFontEdging.Antialias };
        var glyphBounds = new SKRect[count];
        font.GetGlyphWidths(shaped.Glyphs, Span<float>.Empty, glyphBounds);
        SKRect ink = SKRect.Empty;
        for (int i = 0; i < count; i++)
        {
            SKRect b = glyphBounds[i];
            if (b.IsEmpty)
                continue;
            b.Offset(positions[i]);
            ink = ink.IsEmpty ? b : SKRect.Union(ink, b);
        }

        SKTextBlob? blob = null;
        if (count > 0)
        {
            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun(shaped.Glyphs, font, positions);
            blob = builder.Build();
        }

        return new FittedText(text, typeface, weight, width, size, scaleX, shaped.Glyphs, positions, shaped.Clusters, x * scaleX, ink, blob);
    }

    private static float Lerp(float sourceMin, float sourceMax, float targetMin, float targetMax, float value, Func<float, float> transform)
    {
        float proportion = transform((value - sourceMin) / (sourceMax - sourceMin));
        return targetMin + (targetMax - targetMin) * proportion;
    }
}
