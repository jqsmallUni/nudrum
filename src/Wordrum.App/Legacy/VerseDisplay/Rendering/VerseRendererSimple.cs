using SkiaSharp;
using Wordrum.App.Legacy.State;

namespace Wordrum.App.Legacy;

public sealed class VerseRendererSimple(SKTypeface typeface, VerseRenderState renderState, Func<float> getCanvasHeight, Action<float> setCanvasHeight)
    : VerseRenderer(typeface, renderState, getCanvasHeight, setCanvasHeight)
{
    private float rowWidth;
    private float lineHeight;
    private (int FirstSyllableIndex, float Baseline)[] rowBaselines = [];
    private int crosshairRow;

    protected override void VersePreStyling(SKCanvas canvas, SKRect rect)
    {
        var state = Settings;
        rowWidth = rect.Width;
        lineHeight = state.FontSize + state.LinePadding;
        rowBaselines = ComputeRowBaselines();
        crosshairRow = ComputeCrosshairRow();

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

        float lineOffset = state.LineHorizontalOffset;
        float leftLineX = rect.Left + lineOffset;
        float rightLineX = rect.Right + lineOffset;
        canvas.DrawLine(leftLineX, rect.Top, leftLineX, rect.Bottom, outlinePaint);
        canvas.DrawLine(rightLineX, rect.Top, rightLineX, rect.Bottom, outlinePaint);
        int beatCount = (int)MathF.Floor(beatsPerRow);
        for (int beat = 1; beat <= beatCount && beat < beatsPerRow; beat++)
        {
            float x = rect.Left + lineOffset + beat * rowWidth / beatsPerRow;
            bool isBarLine = beat % beatsPerBar == 0;
            canvas.DrawLine(x, rect.Top, x, rect.Bottom, isBarLine ? outlinePaint : beatPaint);
        }
    }

    public override IEnumerable<SKRect> GetSyllableBounds(int syllableIndex)
    {
        if (syllableIndex < 0 || syllableIndex >= syllableRenderInfos.Length || syllableIndex >= visibleSyllableCount)
            yield break;

        VerseTextStyler.SyllableRenderInfo info = syllableRenderInfos[syllableIndex];
        int row = GetRowOfPosition(info.BeatX);
        if (row > crosshairRow)
            yield break;

        (float x, float y) = BeatPositionToXY(info.BeatX);
        if (row == crosshairRow && x >= refScreenPos.X)
            yield break;

        yield return TranslateBounds(info.TextBounds, x, y);

        Syllable syllable = verse.Syllables[syllableIndex];
        int chainStart = syllableIndex;
        while (chainStart > 0 && verse.Syllables[chainStart - 1].ConnectToNext)
            chainStart--;

        int chainRow = GetRowOfPosition(verse.Syllables[chainStart].BeatPosition);
        bool loops = SyllableIntersectsRow(chainStart);
        for (int i = chainStart; !loops && i < verse.Syllables.Count; i++)
        {
            if (i > chainStart && !verse.Syllables[i - 1].ConnectToNext)
                break;
            loops = GetRowOfPosition(verse.Syllables[i].BeatPosition) != chainRow || SyllableIntersectsRow(i);
        }

        sbyte looping = loops ? (GetRowOfPosition(syllable.BeatPosition) == chainRow ? (sbyte)1 : (sbyte)-1) : (sbyte)0;
        if (looping > 0)
            yield return TranslateBounds(info.TextBounds, x - rowWidth, y + lineHeight);
        else if (looping < 0)
            yield return TranslateBounds(info.TextBounds, x + rowWidth, y - lineHeight);
    }

    public override (int FirstSyllableIndex, float Baseline)[] GetRowBaselines() => rowBaselines;

    protected override float GetContentHeight()
    {
        if (syllableRenderInfos.Length == 0)
            return 260f;
        float lastBaseline = rowBaselines[^1].Baseline;
        return Math.Max(260f, lastBaseline + 28f + 48f);
    }

    private (int FirstSyllableIndex, float Baseline)[] ComputeRowBaselines()
    {
        float GetBaseline(int row) =>
            verseTopEdge + 48f + Settings.FontSize + lineHeight * row;

        if (verse.Syllables.Count == 0)
            return [(0, GetBaseline(0))];

        int maxRow = 0;
        foreach (Syllable syllable in verse.Syllables)
            maxRow = Math.Max(maxRow, GetRowOfPosition(syllable.BeatPosition));

        var result = new (int FirstSyllableIndex, float Baseline)[maxRow + 2];
        int syllableIndex = 0;
        for (int row = 0; row < result.Length; row++)
        {
            while (syllableIndex < verse.Syllables.Count && GetRowOfPosition(verse.Syllables[syllableIndex].BeatPosition) < row)
                syllableIndex++;
            result[row] = (syllableIndex, GetBaseline(row));
        }
        return result;
    }

    private int GetRowOfPosition(float beatPosition) =>
        (int)float.Floor(beatPosition / beatsPerRow);

    private int ComputeCrosshairRow()
    {
        if (refScreenPos.Y <= 0f)
            return rowBaselines.Length;

        int row = 0;
        for (int i = 0; i < rowBaselines.Length; i++)
        {
            if (rowBaselines[i].Baseline > refScreenPos.Y)
                break;
            row = i;
        }
        return Math.Min(row + 1, rowBaselines.Length);
    }

    private bool SyllableIntersectsRow(int syllableIndex)
    {
        Syllable syllable = verse.Syllables[syllableIndex];
        int row = GetRowOfPosition(syllable.BeatPosition);
        float beatPositionInRow = syllable.BeatPosition - row * beatsPerRow;
        return beatPositionInRow + syllable.LengthInBeats > beatsPerRow;
    }

    private (float X, float Y) BeatPositionToXY(float beatX)
    {
        int row = GetRowOfPosition(beatX);
        return (verseLeftEdge + (beatX - row * beatsPerRow) * beatWidth, rowBaselines[row].Baseline);
    }
}
