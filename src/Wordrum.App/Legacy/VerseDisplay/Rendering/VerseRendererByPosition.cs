using SkiaSharp;
using Wordrum.App.Legacy.State;

namespace Wordrum.App.Legacy;

public sealed class VerseRendererByPosition(SKTypeface typeface, VerseRenderState renderState, Func<float> getCanvasHeight, Action<float> setCanvasHeight)
    : VerseRenderer(typeface, renderState, getCanvasHeight, setCanvasHeight)
{
    private float rowWidth;
    private float lineHeight;
    private float barWidth;
    private float verseRightEdge;
    private (int FirstSyllableIndex, float Baseline)[] rowBaselines = [];

    private List<SKRect> syllableBoundsCache = [];
    private int[] syllableBoundsIndexes = [];

    protected override void VersePreStyling(SKCanvas canvas, SKRect rect)
    {
        var state = Settings;
        rowWidth = rect.Width;
        
        barWidth = beatWidth * beatsPerBar * state.BarLoopExtent;
        lineHeight = state.FontSize + state.LinePadding;
        verseRightEdge = rect.Right;

        syllableBoundsCache = [];
        syllableBoundsIndexes = new int[visibleSyllableCount];
        if (visibleSyllableCount == 0 || !float.IsFinite(barWidth) || barWidth <= 0f)
        {
            rowBaselines = [];
            return;
        }

        // Row baselines are discovered as a side effect of walking each syllable's own visible copies below.

        float firstX = refScreenPos.X - (refBeatPos - syllableRenderInfos[0].BeatX) * beatWidth;
        int maxUpShifts = Math.Max(0, (int)MathF.Ceiling((verseRightEdge - firstX) / barWidth));
        rowBaselines = [.. Enumerable.Repeat((int.MaxValue, 0f), maxUpShifts + 1)];

        for (int i = 0; i < visibleSyllableCount; i++)
        {
            syllableBoundsIndexes[i] = syllableBoundsCache.Count;
            syllableBoundsCache.AddRange(GetSyllableBounds(i));
        }

        using var outlinePaint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColor.Parse(state.TextColor).WithAlpha(72),
            StrokeWidth = 2f
        };

        using var beatPaint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColor.Parse(state.TextColor).WithAlpha(52),
            StrokeWidth = 1f,
            StrokeCap = SKStrokeCap.Round,
            PathEffect = SKPathEffect.CreateDash(new[] { 1f, 5f }, 0f)
        };

        // Shift the grid by the same phase as the syllables so bar/beat lines track the crosshair anchor.
        int leftBeatX = (int)Math.Floor(refBeatPos - (refScreenPos.X - rect.Left) / beatWidth);
        float x = refScreenPos.X - (refBeatPos - leftBeatX) * beatWidth + state.LineHorizontalOffset;
        while (x < verseRightEdge)
        {
            bool isBarLine = leftBeatX % beatsPerBar == 0;
            canvas.DrawLine(x, rect.Top, x, rect.Bottom, isBarLine ? outlinePaint : beatPaint);

            leftBeatX++;
            x += beatWidth;
        }
    }

    public override IEnumerable<SKRect> GetSyllableBounds(int syllableIndex)
    {
        if (syllableIndex < 0 || syllableIndex >= syllableRenderInfos.Length || syllableIndex >= visibleSyllableCount)
            yield break;

        if (syllableIndex < syllableBoundsIndexes.Length && syllableBoundsIndexes[syllableIndex] < syllableBoundsCache.Count)
        {
            int start = syllableBoundsIndexes[syllableIndex];
            int end = syllableIndex + 1 == syllableBoundsIndexes.Length
                ? syllableBoundsCache.Count
                : syllableBoundsIndexes[syllableIndex + 1];
            for (int j = start; j < end; j++) yield return syllableBoundsCache[j];
            yield break;
        }

        if (!float.IsFinite(rowWidth) || rowWidth <= 0f || !float.IsFinite(barWidth) || barWidth <= 0f)
            yield break;

        VerseTextStyler.SyllableRenderInfo info = syllableRenderInfos[syllableIndex];

        float x = refScreenPos.X - (refBeatPos - info.BeatX) * beatWidth;
        int numUpShifts = Math.Max(0, (int)MathF.Ceiling((verseLeftEdge - x - info.LengthInBeats * beatWidth) / barWidth));

        // Syllables that would need more upshifts than the canvas has rows are guaranteed off-screen above; skip them
        // so a long verse doesn't force rowBaselines/results to grow without bound.
        int maxVisibleUpShifts = lineHeight > 0f ? (int)MathF.Ceiling(verseHeight / lineHeight) + 2 : 0;
        if (numUpShifts > maxVisibleUpShifts)
            yield break;

        x += numUpShifts * barWidth;
        float y = refScreenPos.Y - numUpShifts * lineHeight;

        SKRect bounds = TranslateBounds(info.TextBounds, x, y);
        while (bounds.Left < verseRightEdge && bounds.Bottom > 0f) 
        {
            yield return bounds;

            x += barWidth;
            y -= lineHeight;
            numUpShifts++;
            bounds = TranslateBounds(info.TextBounds, x, y);
        }

        // Each upshift moves one row further back in time, so the lowest-index syllable at that upshift count starts that row.
        int rowIndex = rowBaselines.Length - 1 - (numUpShifts - 1);
        if ((uint)(numUpShifts - 1) < (uint)rowBaselines.Length
            && syllableIndex < rowBaselines[rowIndex].FirstSyllableIndex)
            rowBaselines[rowIndex] = (syllableIndex, y + lineHeight);
    }

    public override (int FirstSyllableIndex, float Baseline)[] GetRowBaselines() => rowBaselines;
}
