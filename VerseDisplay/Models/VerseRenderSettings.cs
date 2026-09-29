namespace rapdrumMAUI.Models;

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
    public float ScaleX { get; init; }
    public float LinePadding { get; init; }
    public float LineHorizontalOffset { get; init; }
    public uint SyllableLimit { get; init; }
    public string RendererType { get; init; } = "byRows";

    public int GetStressWeight(bool stressed) => stressed ? StressedWeight : UnstressedWeight;
}
