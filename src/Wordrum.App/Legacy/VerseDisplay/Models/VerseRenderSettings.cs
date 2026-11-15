namespace Wordrum.App.Legacy.Models;

public sealed class VerseRenderSettings
{
    public int Weight { get; init; }
    public float Width { get; init; }
    public float PaddingLeft { get; init; }
    public float PaddingRight { get; init; }
    public float BarsPerRow { get; init; }
    public float WordSpacing { get; init; }
    public float ScaleFactor { get; init; }
    public string TypefaceMode { get; init; } = "scaling";
    public int UnstressedWeight { get; init; }
    public int StressedWeight { get; init; }
    public float PushExtent { get; init; }
    public float RhymeColourPadding { get; init; }
    public float RhymeRectVerticalOffset { get; init; }
    public string RhymeRectVerticalMode { get; init; } = "text";
    public string BackgroundColor { get; init; } = "#172320";
    public string TextColor { get; init; } = "#F0EEE7";
    public string HoverTextColor { get; init; } = "#D05D3F";
    public float FontSize { get; init; }
    public float LinePadding { get; init; }
    public float LineHorizontalOffset { get; init; }
    public float BarLoopExtent { get; init; }
    public uint SyllableLimit { get; init; }
    public string RendererType { get; init; } = "byRows";

    public int GetStressWeight(bool stressed) => stressed ? StressedWeight : UnstressedWeight;

    /// <summary>
    /// The settings that affect syllable styling (VerseTextStyler / FontTypefaceConfiguration). Colour, padding,
    /// rhyme and grid settings are deliberately excluded so changing them doesn't force a restyle.
    /// </summary>
    public StylingKey GetStylingKey() => new(TypefaceMode, Weight, Width, ScaleFactor, UnstressedWeight, StressedWeight,
        WordSpacing, PushExtent, FontSize);

    public readonly record struct StylingKey(string TypefaceMode, int Weight, float Width, float ScaleFactor,
        int UnstressedWeight, int StressedWeight, float WordSpacing, float PushExtent, float FontSize);
}
