using SkiaSharp;
using rapdrumMAUI.Models;
using rapdrumMAUI.State;

namespace rapdrumMAUI;

public abstract class VerseRenderer
{
    private readonly VerseTextStyler textStyler;
    private readonly VerseRenderState renderState;
    private readonly Func<float> getCanvasHeight;
    private readonly Action<float> setCanvasHeight;
    protected VerseStream verse = new();
    protected VerseTextStyler.SyllableRenderInfo[] syllableRenderInfos = [];
    protected float beatWidth;
    protected int beatsPerBar;
    protected float beatsPerRow;
    protected float verseLeftEdge;
    protected float verseTopEdge;
    protected float verseHeight;
    protected SKPoint refScreenPos;
    protected float refBeatPos;
    protected int visibleSyllableCount;

    protected VerseRenderer(SKTypeface typeface, VerseRenderState renderState, Func<float> getCanvasHeight, Action<float> setCanvasHeight)
    {
        textStyler = new VerseTextStyler(typeface);
        this.renderState = renderState;
        this.getCanvasHeight = getCanvasHeight;
        this.setCanvasHeight = setCanvasHeight;
    }

    public int SyllableCount => verse.Syllables.Count;
    public VerseStream Verse => verse;
    public SKPoint Position => refScreenPos;
    public int VisibleSyllableCount => visibleSyllableCount;
    public VerseRenderSettings Settings => renderState.Settings;
    public string SourceText => renderState.Document.SourceText;

    protected abstract void VersePreStyling(SKCanvas canvas, SKRect rect);
    public abstract IEnumerable<SKRect> GetSyllableBounds(int syllableIndex);
    public abstract (int FirstSyllableIndex, float Baseline)[] GetRowBaselines();
    protected virtual float GetContentHeight() => getCanvasHeight();

    public void PaintVerse(VerseStream verse, SKCanvas canvas, SKRect rect, SKPoint refScreenPos = default, float refBeatPos = 0)
    {
        this.verse = verse;

        VerseRenderSettings settings = Settings;
        canvas.Clear(SKColor.Parse(settings.BackgroundColor));

        verseLeftEdge = rect.Left;
        verseTopEdge = rect.Top;
        verseHeight = rect.Height;
        this.refScreenPos = refScreenPos;
        this.refBeatPos = refBeatPos;

        beatsPerBar = verse.beatsPerBar;
        beatsPerRow = beatsPerBar * settings.BarsPerRow;
        if (!float.IsFinite(beatsPerRow) || beatsPerRow <= 0f || !float.IsFinite(rect.Width) || rect.Width <= 0f)
            return;
        beatWidth = rect.Width / beatsPerRow;

        syllableRenderInfos = textStyler.StyleVerse(verse, settings, beatWidth);

        visibleSyllableCount = settings.SyllableLimit == 0
            ? verse.Syllables.Count
            : (int)Math.Min(settings.SyllableLimit, (uint)verse.Syllables.Count);
        VersePreStyling(canvas, rect);

        float contentHeight = GetContentHeight();
        if (Math.Abs(getCanvasHeight() - contentHeight) > 0.5f)
            setCanvasHeight(contentHeight);

        int saveCount = canvas.Save();
        try
        {
            VerseRhymePainter.PaintVerse(canvas, verse, this);

            SKColor textColor = SKColor.Parse(settings.TextColor);
            for (int i = 0; i < visibleSyllableCount; i++)
                PaintSyllable(canvas, i, textColor);
        }
        finally
        {
            canvas.RestoreToCount(saveCount);
        }
    }

    public void PaintSyllable(SKCanvas canvas, int syllableIndex, SKColor color)
    {
        if ((uint)syllableIndex >= (uint)verse.Syllables.Count)
            return;

        VerseTextStyler.SyllableRenderInfo info = syllableRenderInfos[syllableIndex];

        // Defer creating the (expensive) typeface/font/paint until we know there's actually something to draw.
        SKTypeface? typeface = null;
        SKFont? font = null;
        SKPaint? paint = null;
        try
        {
            foreach (SKRect bounds in GetSyllableBounds(syllableIndex))
            {
                if (font == null)
                {
                    typeface = textStyler.CreateTypeface(info);
                    font = new SKFont(typeface) { Size = Settings.FontSize, ScaleX = info.ScaleX };
                    paint = new SKPaint { IsAntialias = true, Color = color };
                }

                float x = bounds.Left - info.TextBounds.Left;
                float y = bounds.Top - info.TextBounds.Top;
                canvas.DrawText(info.Text, x, y, SKTextAlign.Left, font, paint!);
            }
        }
        finally
        {
            paint?.Dispose();
            font?.Dispose();
            typeface?.Dispose();
        }
    }

    public int FindSyllable(float x, float y)
    {
        for (int i = 0; i < visibleSyllableCount; i++)
            if (GetSyllableBounds(i).Any(bounds => bounds.Contains(x, y)))
                return i;
        return -1;
    }

    public VerseTextStyler.SyllableRenderInfo GetSyllableRenderInfo(int syllableIndex) => syllableRenderInfos[syllableIndex];

    public SKTypeface CreateTypeface(VerseTextStyler.SyllableRenderInfo info) => textStyler.CreateTypeface(info);

    protected static SKRect TranslateBounds(SKRect bounds, float x, float y) =>
        new(x + bounds.Left, y + bounds.Top, x + bounds.Right, y + bounds.Bottom);

    public void ToggleStress(int syllableIndex)
    {
        if ((uint)syllableIndex < (uint)verse.Syllables.Count)
        {
            verse.Syllables[syllableIndex].ToggleStress();
        }
    }

    public bool TryToggleRhymeColour(int syllableIndex, int colourIndex)
    {
        if ((uint)syllableIndex >= (uint)verse.Syllables.Count || (uint)colourIndex >= (uint)verse.RhymeColours.Count)
            return false;

        verse.Syllables[syllableIndex].ToggleRhymeColour(colourIndex);
        return true;
    }

    public bool TryGetRhymeColour(int syllableIndex, out SKColor colour)
    {
        colour = default;
        if ((uint)syllableIndex >= (uint)verse.Syllables.Count ||
            !verse.Syllables[syllableIndex].TryGetTag("R", out float colourIndex))
            return false;

        int index = (int)colourIndex;
        return (uint)index < (uint)verse.RhymeColours.Count &&
            SKColor.TryParse(verse.RhymeColours[index], out colour);
    }
}
