using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering;

/// <summary>
/// The evaluate stage (Docs/PLAN.md §6): a pure function of a compiled scene and a time. The preview, scrubbing and
/// export all call it, so they show the same frame for the same time.
/// </summary>
public static class FrameEvaluator
{
    public static FrameDescription Evaluate(CompiledScene scene, double seconds)
    {
        double scroll = scene.Scroll.ValueAt(seconds);
        var frame = new FrameDescription(scene.Width, scene.Height, scene.Background) { Scroll = scroll };
        if (scene.Rows.IsDefaultOrEmpty)
            return frame;

        int last = scene.Rows.Length - 1;
        int lower = Math.Clamp((int)Math.Floor(scroll), 0, last);
        int upper = Math.Clamp((int)Math.Ceiling(scroll), 0, last);
        float between = (float)(scroll - Math.Floor(scroll));

        // Every row is drawn at the active row's placement, so beats line up across rows; it slides while scrolling.
        float placementX = scene.Width * Lerp((float)scene.Rows[lower].Frame.Placement, (float)scene.Rows[upper].Frame.Placement, between);
        float rulerY = (float)(scene.Ruler.VerticalPosition.ValueAt(scene.TempoMap.TickAt(seconds), RulerSettings.DefaultVerticalPosition) * scene.Height);
        float spacing = scene.RowSpacing;
        LyricDisplay display = scene.Display;
        int history = Math.Max(1, display.HistoryRows);

        // The ruler: the active row's beat lines.
        CompiledRow active = scene.Rows[between < 0.5f ? lower : upper];
        foreach (RulerMark mark in active.Marks)
            frame.RulerLines.Add(new RulerLine(placementX + mark.OffsetX, mark.IsBar, 1));

        var runVisuals = new Dictionary<int, (float Alpha, float RevealRight)>();
        int oldest = Math.Max(0, lower - history);
        for (int g = oldest; g <= upper; g++)
        {
            CompiledRow row = scene.Rows[g];
            if (seconds >= row.HiddenFrom)
                continue;

            // Rows older than the history fade out over one row of scrolling.
            double age = scroll - g;
            float rowAlpha = age <= history - 1 ? 1 : (float)Math.Clamp(history - age, 0, 1);
            if (rowAlpha <= 0)
                continue;

            float baseline = rulerY + (float)(g - scroll) * spacing;
            if (baseline < -spacing * 2 || baseline > scene.Height + spacing * 2)
                continue;

            foreach (int r in row.Runs)
            {
                GlyphRun run = scene.Runs[r];
                if (run.Text.Blob is not { } blob)
                    continue;
                if (Transitions.Evaluate(scene.Timing[run.Timing], display.Transition, display.TransitionSpan, seconds) is not { } visual)
                    continue;
                float alpha = visual.Alpha * rowAlpha;
                if (alpha <= 0.001f)
                    continue;

                float x = placementX + run.OffsetX;
                SKRect ink = run.Text.InkBounds;
                float right = x + Math.Max(run.Text.AdvanceWidth, ink.Right);
                SKRect? clip = null;
                if (visual.Reveal < 1)
                {
                    float left = x + Math.Min(0, ink.Left);
                    right = left + (right - left) * visual.Reveal;
                    clip = new SKRect(left - 1, baseline - spacing * 2, right, baseline + spacing);
                }

                // Typewriter: reveal whole letters, with a cursor block over the one being typed.
                if (visual.Typed is { } typed && run.Text.Positions.Length > 0)
                {
                    SKPoint[] positions = run.Text.Positions;
                    int count = positions.Length;
                    float typedLetters = typed * count;
                    int shown = Math.Min(count, (int)Math.Floor(typedLetters));
                    float edge = shown < count ? x + positions[shown].X : right;
                    clip = new SKRect(x + Math.Min(0, ink.Left) - 1, baseline - spacing * 2, edge, baseline + spacing);
                    right = edge;
                    if (shown < count)
                    {
                        float next = shown + 1 < count ? x + positions[shown + 1].X : x + run.Text.AdvanceWidth;
                        SKColor cursor = CursorColour(scene, row, r, run.Fill);
                        frame.Overlays.Add(new BandItem(new SKRect(edge, baseline + ink.Top, Math.Max(edge + 2, next), baseline + Math.Max(ink.Bottom, 2)), cursor, alpha * 0.85f));
                    }
                }

                var pivot = new SKPoint(x + run.Text.AdvanceWidth / 2, baseline);
                frame.Glyphs.Add(new GlyphItem(run.Syllable, blob, x, baseline, run.Fill, alpha, visual.Scale, pivot, clip, visual.WidthScale));
                SKRect hit = new(x + ink.Left, baseline + ink.Top, x + ink.Left + (ink.Right - ink.Left) * visual.WidthScale, baseline + ink.Bottom);
                frame.Hits.Add(new HitRegion(run.Syllable, Scale(hit, visual.Scale, pivot)));
                if (visual.WidthScale < 1)
                    right = x + (right - x) * visual.WidthScale;
                runVisuals[r] = (alpha, visual.Reveal < 1 || visual.Typed is not null || visual.WidthScale < 1 ? right : float.PositiveInfinity);
            }

            foreach (int b in row.Bands)
            {
                RhymeBand band = scene.Bands[b];
                if (!runVisuals.TryGetValue(band.Run, out var shown))
                    continue;
                SKRect rect = band.Rect;
                rect.Offset(placementX, baseline);
                rect.Right = Math.Min(rect.Right, shown.RevealRight);
                if (rect.Right > rect.Left)
                    frame.Bands.Add(new BandItem(rect, band.Colour, shown.Alpha));
            }
        }

        return frame;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>The typewriter cursor takes the syllable's rhyme colour, or its text colour.</summary>
    private static SKColor CursorColour(CompiledScene scene, CompiledRow row, int run, SKColor fill)
    {
        foreach (int b in row.Bands)
        {
            if (scene.Bands[b].Run == run)
                return scene.Bands[b].Colour;
        }
        return fill;
    }

    private static SKRect Scale(SKRect rect, float scale, SKPoint pivot) => scale == 1
        ? rect
        : new SKRect(
            pivot.X + (rect.Left - pivot.X) * scale, pivot.Y + (rect.Top - pivot.Y) * scale,
            pivot.X + (rect.Right - pivot.X) * scale, pivot.Y + (rect.Bottom - pivot.Y) * scale);
}
