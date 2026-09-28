namespace rapdrumMAUI;

public sealed class VerseRenderInfo
{
    public static VerseRenderInfo Current { get; } = new();

    public event EventHandler? Changed;

    public string Text { get; private set; } = "13*_ you know the pun will diss you if your whole 2*steez is un-of-fic-ial,  I'll come and get you and let the des-ert 2*eez 2*tongue kiss you, with 2*one pis-tol and 2*two 2*clips _ i'll make your crew 2*do 2*flips like (ac-ro-bat-ics) I'm (cha-ris-mat-ic,) my (gat is ma-gic!) _ it 2*makes rap-pers (di-sa-pp-ear) (whis-per) (in your) 2*ear (cry-stal) 2*clear come 2*here _ let me kiss you 2*tears (eve-ry-thing) you 2*fear is 2*here _ you ain't got-ta 2*search furt-her, the 2*first mur-der's the 2*worst (now i) 2*thirst fur-ther for re-2*verse 2*birth eve-ry 2*verse 2*hurts ev-ery 2*curse wor-d's al-rea-dy more off-end-ing than ed-die 2*murph's 2*worst i 2*thirist for 2*blood like a 2*vam-pi-re an-y man clai-ming his 2*game's tig-hter _ _ is a 2*god 2*damn li-ar i set him on fi-re re-ti-re your train of 2*thought drain a quart of";
    public VerseStream? LoadedVerse { get; private set; }
    public int Weight { get; private set; } = 1000;
    public float Width { get; private set; } = 100f;
    public float PaddingLeft { get; private set; } = 0.05f;
    public float PaddingRight { get; private set; } = 0.05f;
    public float BarsPerRow { get; private set; } = 1f;
    public float WordSpacing { get; private set; } = 0.02f;
    public float ScaleFactor { get; private set; } = 1.65f;
    public string TypefaceMode { get; private set; } = "scaling";
    public int UnstressedWeight { get; private set; } = 700;
    public int StressedWeight { get; private set; } = 1000;
    public float PushExtent { get; private set; } = 0.05f;
    public string BackgroundColor { get; private set; } = "#172320";
    public string TextColor { get; private set; } = "#F0EEE7";
    public string HoverTextColor { get; private set; } = "#D05D3F";
    public float RhymeColourPadding { get; private set; } = 3f;
    public float RhymeRectVerticalOffset { get; private set; }
    public string RhymeRectVerticalMode { get; private set; } = "text";
    public List<string> RhymeColours { get; } = ["#F06A6A", "#65B7E8", "#F2C14E"];
    public int SelectedRhymeColourIndex { get; private set; }
    public float FontSize { get; private set; } = 60f;
    public float ScaleX { get; private set; } = 1f;
    public float LinePadding { get; private set; } = 6f;
    public float LineHorizontalOffset { get; private set; }
    public uint SyllableLimit { get; private set; }
    public string RendererType { get; private set; } = "byRows";
    public bool IsVisible { get; private set; }
    public bool HasSettings { get; private set; }

    public int GetStressWeight(bool stressed)
    {
        return stressed ? StressedWeight : UnstressedWeight;
    }

    public void Update(string text, int weight, float width, float paddingLeft, float paddingRight, float barsPerRow, float wordSpacing, float scaleFactor, float pushExtent, float rhymeColourPadding, float rhymeRectVerticalOffset, string rhymeRectVerticalMode, float fontSize, float scaleX, float linePadding, float lineHorizontalOffset, uint syllableLimit, string rendererType, string backgroundColor, string textColor, string hoverTextColor, string typefaceMode, int unstressedWeight, int stressedWeight, IEnumerable<string> rhymeColours, int selectedRhymeColourIndex)
    {
        Text = text;
        Weight = weight;
        Width = width;
        PaddingLeft = paddingLeft;
        PaddingRight = paddingRight;
        BarsPerRow = barsPerRow;
        WordSpacing = wordSpacing;
        ScaleFactor = scaleFactor;
        TypefaceMode = typefaceMode;
        UnstressedWeight = unstressedWeight;
        StressedWeight = stressedWeight;
        PushExtent = pushExtent;
        RhymeColourPadding = rhymeColourPadding;
        RhymeRectVerticalOffset = rhymeRectVerticalOffset;
        RhymeRectVerticalMode = rhymeRectVerticalMode == "font" ? "descenders" : rhymeRectVerticalMode;
        BackgroundColor = backgroundColor;
        TextColor = textColor;
        HoverTextColor = hoverTextColor;
        RhymeColours.Clear();
        RhymeColours.AddRange(rhymeColours);
        SelectedRhymeColourIndex = selectedRhymeColourIndex;
        FontSize = fontSize;
        ScaleX = scaleX;
        LinePadding = linePadding;
        LineHorizontalOffset = lineHorizontalOffset;
        SyllableLimit = syllableLimit;
        RendererType = rendererType;
        IsVisible = true;
        HasSettings = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetLoadedVerse(VerseStream verse)
    {
        LoadedVerse = verse;
        IsVisible = true;
        HasSettings = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Hide()
    {
        IsVisible = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}