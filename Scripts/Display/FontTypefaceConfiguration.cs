using SkiaSharp;

namespace rapdrumMAUI;

public sealed class FontTypefaceConfiguration(SKTypeface typeface) : IDisposable
{
    private readonly SKTypeface typeface = typeface;
    private SKTypeface? dynamicTypeface;

    public float LastWeightValue { get; private set; }
    public float LastWidthValue { get; private set; }

    public SKTypeface CreateCustomTypeface(float weightValue, float widthValue)
    {
        return typeface.Clone(
        [
            new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("wght"), Value = weightValue },
            new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("wdth"), Value = widthValue }
        ]);
    }

    public void SetTypeface(SKFont font, float weightValue, float widthValue, float size, float scaleX)
    {
        dynamicTypeface?.Dispose();
        dynamicTypeface = CreateCustomTypeface(weightValue, widthValue);
        font.Typeface = dynamicTypeface;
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

    public float ScaleFont(SKFont font, string text, float width, float height, bool stressed = false)
    {
        font.Typeface = typeface;
        font.Size = height;

        Span<ushort> glyphs = new ushort[text.Length];
        font.GetGlyphs(text, glyphs);
        font.ScaleX = 1f;
        float scaleX = GetRequiredScaleFactor(font, glyphs, width);

        static float scalingTransform(float val) => 1 - (float)Math.Pow(1 - Math.Clamp(val, 0, 1), VerseRenderInfo.Current.ScaleFactor);
        float weightValue;
        float widthValue;
        if (VerseRenderInfo.Current.TypefaceMode == "stress")
        {
            weightValue = VerseRenderInfo.Current.GetStressWeight(stressed);
            widthValue = VerseRenderInfo.Current.Width;
        }
        else
        {
            weightValue = Lerp(0.2f, 1.2f, 300, VerseRenderInfo.Current.Weight, scaleX, scalingTransform);
            widthValue = Lerp(0.4f, 1f, 100, 75, scaleX, scalingTransform);
        }
		LastWeightValue = weightValue;
		LastWidthValue = widthValue;

        dynamicTypeface?.Dispose();
        dynamicTypeface = CreateCustomTypeface(weightValue, widthValue);
        font.Typeface = dynamicTypeface;

        scaleX = GetRequiredScaleFactor(font, glyphs, width);
        font.ScaleX = scaleX;
        
        return scaleX;
    }

    public void Dispose()
    {
        dynamicTypeface?.Dispose();
    }
}
