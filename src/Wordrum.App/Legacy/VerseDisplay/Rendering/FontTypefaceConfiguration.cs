using SkiaSharp;
using Wordrum.App.Legacy.Models;

namespace Wordrum.App.Legacy;

public sealed class FontTypefaceConfiguration(SKTypeface typeface) : IDisposable
{
    // Axis values are rounded before lookup so near-identical requests share one typeface (and its warm glyph cache).
    // Steps of 1 wght and 0.5 wdth are below what is visible at display sizes.
    private const float WeightStep = 1f;
    private const float WidthStep = 0.5f;
    private const int MaximumCachedTypefaces = 1024;

    private static readonly SKFourByteTag WeightAxis = SKFourByteTag.Parse("wght");
    private static readonly SKFourByteTag WidthAxis = SKFourByteTag.Parse("wdth");

    private readonly SKTypeface typeface = typeface;
    private readonly object sync = new();
    private readonly Dictionary<(int Weight, int Width), SKTypeface> typefaceCache = [];

    public float LastWeightValue { get; private set; }
    public float LastWidthValue { get; private set; }

    /// <summary>Returns a shared typeface for the given axis values. It is owned by this cache: callers must not dispose it.</summary>
    public SKTypeface GetTypeface(float weightValue, float widthValue)
    {
        var key = ((int)MathF.Round(weightValue / WeightStep), (int)MathF.Round(widthValue / WidthStep));
        lock (sync)
        {
            if (typefaceCache.TryGetValue(key, out SKTypeface? cached))
                return cached;

            // Guard against unbounded growth from long slider sessions. Fonts already using an evicted typeface
            // hold their own native reference, so disposing our handle here is safe.
            if (typefaceCache.Count >= MaximumCachedTypefaces)
                ClearCache();

            SKTypeface created = typeface.Clone(
            [
                new SKFontVariationPositionCoordinate { Axis = WeightAxis, Value = key.Item1 * WeightStep },
                new SKFontVariationPositionCoordinate { Axis = WidthAxis, Value = key.Item2 * WidthStep }
            ]);
            typefaceCache[key] = created;
            return created;
        }
    }

    public void SetTypeface(SKFont font, float weightValue, float widthValue, float size, float scaleX)
    {
        font.Typeface = GetTypeface(weightValue, widthValue);
        font.Size = size;
        font.ScaleX = scaleX;
    }

    private static float Lerp(float sourceMin, float sourceMax, float targetMin, float targetMax, float value, Func<float, float>? transform = null)
    {
        float valueProportion = (value - sourceMin) / (sourceMax - sourceMin);
        if (transform != null) valueProportion = transform(valueProportion);
        return targetMin + (targetMax - targetMin) * valueProportion;
    }

    private static float GetRequiredScaleFactor(SKFont font, Span<ushort> glyphs, float width)
    {
        float measuredWidth = font.MeasureText(glyphs, out _);
        return measuredWidth > 0f ? width / measuredWidth : 1f;
    }

    public static float MeasureFont(SKFont font, string text, out SKRect bounds)
    {
        Span<ushort> glyphs = new ushort[text.Length];
        font.GetGlyphs(text, glyphs);
        return font.MeasureText(glyphs, out bounds);
    }

    public float ScaleFont(SKFont font, string text, float width, float height, bool stressed, VerseRenderSettings settings)
    {
        font.Typeface = typeface;
        font.Size = height;

        Span<ushort> glyphs = new ushort[text.Length];
        font.GetGlyphs(text, glyphs);
        font.ScaleX = 1f;
        float scaleX = GetRequiredScaleFactor(font, glyphs, width);

        float scalingTransform(float val) => 1 - (float)Math.Pow(1 - Math.Clamp(val, 0, 1), settings.ScaleFactor);
        float weightValue;
        float widthValue;
        if (settings.TypefaceMode == "stress")
        {
            weightValue = settings.GetStressWeight(stressed);
            widthValue = settings.Width;
        }
        else
        {
            weightValue = Lerp(0.2f, 1.2f, 300, settings.Weight, scaleX, scalingTransform);
            widthValue = Lerp(0.4f, 1f, 100, 75, scaleX, scalingTransform);
        }
		LastWeightValue = weightValue;
		LastWidthValue = widthValue;

        font.Typeface = GetTypeface(weightValue, widthValue);

        scaleX = GetRequiredScaleFactor(font, glyphs, width);
        font.ScaleX = scaleX;
        
        return scaleX;
    }

    private void ClearCache()
    {
        foreach (SKTypeface cached in typefaceCache.Values)
            cached.Dispose();
        typefaceCache.Clear();
    }

    public void Dispose()
    {
        lock (sync)
            ClearCache();
    }
}
