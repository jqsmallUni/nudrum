using SkiaSharp;

namespace rapdrumMAUI;

public static class VerseRhymePainter
{
    private readonly record struct RhymeRectBand(float Top, float Bottom);

    private static VerseRenderer? cachedRenderer;
    private static SKPoint cachedPosition;
    private static string? cachedText;
    private static bool cacheInvalidated = true;
    private static List<(SKColor Colour, List<(SKRect Bounds, int Row)> Copies)> cachedRhymedSyllables = [];
    private static RhymeRectBand[] cachedBands = [];

    public static void InvalidateCache() => cacheInvalidated = true;

    public static void PaintVerse(SKCanvas canvas, VerseStream verse, VerseRenderer renderer)
    {
        VerseRenderInfo state = VerseRenderInfo.Current;

        if (cacheInvalidated || cachedRenderer != renderer || cachedPosition != renderer.Position || cachedText != state.Text)
        {
            (int FirstSyllableIndex, float Baseline)[] rowBaselines = renderer.GetRowBaselines();
            int rowCount = rowBaselines.Length;
            float[] top = Enumerable.Repeat(float.MaxValue, rowCount).ToArray();
            bool[] hasRhyme = new bool[rowCount];

            var rhymedSyllables = new List<(SKColor Colour, List<(SKRect Bounds, int Row)> Copies)>();

            // Only the syllables the renderer can actually show need their bounds computed.
            for (int i = 0; i < renderer.VisibleSyllableCount; i++)
            {
                if (!TryGetColour(verse, verse.Syllables[i], out SKColor colour))
                    continue;

                List<(SKRect Bounds, int Row)> copies = GetCopies(i, renderer, rowBaselines).ToList();
                rhymedSyllables.Add((colour, copies));

                foreach ((SKRect bounds, int row) in copies)
                {
                    if ((uint)row >= (uint)rowCount)
                        continue;
                    top[row] = Math.Min(top[row], bounds.Top);
                    hasRhyme[row] = true;
                }
            }

            RhymeRectBand[] bands = new RhymeRectBand[rowCount];
            if (state.RhymeRectVerticalMode != "individual")
                for (int row = 0; row < rowCount; row++)
                {
                    float baseline = rowBaselines[row].Baseline;
                    bands[row] = hasRhyme[row]
                        ? new(top[row], baseline + (state.RhymeRectVerticalMode == "descenders" ? GetFontDescent(renderer) : 0f))
                        : new(0f, 0f);
                }

            cachedRenderer = renderer;
            cachedPosition = renderer.Position;
            cachedText = state.Text;
            cacheInvalidated = false;
            cachedRhymedSyllables = rhymedSyllables;
            cachedBands = bands;
        }

        using var paint = new SKPaint { IsAntialias = true };
        foreach ((SKColor colour, List<(SKRect Bounds, int Row)> copies) in cachedRhymedSyllables)
        {
            paint.Color = colour;
            foreach ((SKRect bounds, int row) in copies)
            {
                if (state.RhymeRectVerticalMode != "individual" && (uint)row >= (uint)cachedBands.Length)
                    continue;
                RhymeRectBand band = state.RhymeRectVerticalMode == "individual"
                    ? new(bounds.Top, bounds.Bottom)
                    : cachedBands[row];
                float padding = state.RhymeColourPadding;
                float offset = state.RhymeRectVerticalOffset;
                canvas.DrawRect(new(bounds.Left - padding, band.Top - padding + offset, bounds.Right + padding, band.Bottom + padding + offset), paint);
            }
        }
    }

    private static float GetFontDescent(VerseRenderer renderer)
    {
        if (renderer.SyllableCount == 0)
            return 0f;

        VerseTextStyler.SyllableRenderInfo info = renderer.GetSyllableRenderInfo(0);
        using var typeface = renderer.CreateTypeface(info);
        using var font = new SKFont(typeface) { Size = VerseRenderInfo.Current.FontSize, ScaleX = info.ScaleX };
        return font.Metrics.Descent;
    }

    private static IEnumerable<(SKRect Bounds, int Row)> GetCopies(int syllableIndex, VerseRenderer renderer, (int FirstSyllableIndex, float Baseline)[] rowBaselines)
    {
        foreach (SKRect bounds in renderer.GetSyllableBounds(syllableIndex))
            yield return (bounds, FindRow(bounds, rowBaselines));
    }

    private static int FindRow(SKRect bounds, (int FirstSyllableIndex, float Baseline)[] rowBaselines)
    {
        for (int row = 0; row < rowBaselines.Length; row++)
        {
            if (rowBaselines[row].Baseline >= bounds.Top && rowBaselines[row].Baseline <= bounds.Bottom)
                return row;
        }
        return -1;
    }

    private static bool TryGetColour(VerseStream verse, Syllable syllable, out SKColor colour)
    {
        colour = default;
        if (!syllable.TryGetTag("R", out float colourIndex))
            return false;
        int index = (int)colourIndex;
        return (uint)index < (uint)verse.RhymeColours.Count && SKColor.TryParse(verse.RhymeColours[index], out colour);
    }
}