using SkiaSharp;
using System.Globalization;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Scene;
using Wordrum.Layout.Text;

namespace Wordrum.Rendering;

/// <summary>
/// The evaluate stage (Docs/PLAN.md §6): a pure function of a compiled scene and a time. The preview, scrubbing and
/// export all call it, so they show the same frame for the same time.
/// </summary>
public static class FrameEvaluator
{
    public static FrameDescription Evaluate(CompiledScene scene, double seconds)
    {
        // Where the camera is: its rectangle of the grid, and the (fractional) active row.
        GridRect camera = scene.Camera.At(seconds);
        double scroll = scene.Camera.ActiveRowAt(seconds);
        var frame = new FrameDescription(scene.Width, scene.Height, scene.Background) { Scroll = scroll, Camera = camera, BeatWidth = scene.BeatWidth };
        DrumSymbols.Add(frame, scene, seconds); // the drum overlay shows even before there are lyrics
        if (scene.Rows.IsDefaultOrEmpty)
            return frame;

        int last = scene.Rows.Length - 1;
        int lower = Math.Clamp((int)Math.Floor(scroll), 0, last);
        int upper = Math.Clamp((int)Math.Ceiling(scroll), 0, last);

        // World space to the screen: shift by the camera's top-left corner (grid units × canvas units per grid unit).
        float spacing = scene.RowSpacing;
        float shiftX = -(float)(camera.X * scene.BeatWidth);
        float shiftY = -(float)(camera.Y * spacing);
        LyricDisplay display = scene.Display;
        int history = Math.Max(1, display.HistoryRows);

        // Beat lines: one at every beat of the active row that the camera shows, moving with the camera. (With
        // whole-beat row widths and shifts, every row's beats fall on the same lines.)
        // Both follow the ruler's row, which moves on only as the next row's first syllable starts entering.
        CompiledRow lineRow = scene.Rows[Math.Clamp(scene.RulerRowAt(seconds, (int)Math.Round(scroll)), 0, last)];
        // Each bar's downbeat (the 1) gets the bolder bar line, when there is one. Lines are drawn only within the
        // camera's own width, never in its padding.
        bool grid = scene.Ruler is { Look: RulerLook.Grid };
        if (!grid && scene.BeatLines is { Spacing: > 0 } lines && (lines.Thickness > 0 || lines.BarThickness > 0))
        {
            double coreStart = camera.X + scene.Camera.CoreLeft, coreEnd = coreStart + scene.Camera.CoreWidth;
            double firstBeat = Math.Ceiling(lineRow.BeatAt(coreStart) / lines.Spacing - 1e-9) * lines.Spacing;
            for (double beat = firstBeat; lineRow.XOf(beat) <= coreEnd + 1e-9; beat += lines.Spacing)
            {
                bool downbeat = lines.BarThickness > 0 && IsDownbeat(scene.TempoMap, beat);
                float thickness = downbeat ? lines.BarThickness : lines.Thickness;
                if (thickness > 0)
                    frame.Lines.Add(new LineItem((float)((lineRow.XOf(beat) - camera.X) * scene.BeatWidth), downbeat ? lines.BarColour : lines.Colour, thickness));
            }
        }

        if (scene.Ruler is { } rulerStyle)
        {
            if (grid)
                frame.Grid = BuildGrid(scene, rulerStyle, lineRow, seconds, shiftX, lineRow.BaselineY + shiftY);
            else
                frame.Ruler = BuildRuler(scene, rulerStyle, lineRow, seconds, shiftX);
        }
        bool rhymeText = display.RhymeLook == RhymeLook.Text;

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

            float baseline = row.BaselineY + shiftY;
            if (baseline < -spacing * 2 || baseline > scene.Height + spacing * 2)
                continue;
            Dictionary<int, SKColor>? rhymeColours = null;
            if (rhymeText)
            {
                rhymeColours = [];
                foreach (int b in row.Bands)
                    rhymeColours.TryAdd(scene.Bands[b].Run, scene.Bands[b].Colour);
            }

            foreach (int r in row.Runs)
            {
                GlyphRun run = scene.Runs[r];
                // Only what the camera captures is drawn.
                float x = run.X + shiftX;
                if (x + run.SlotWidth < -spacing || x > scene.Width + spacing)
                    continue;
                SyllableTiming timing = scene.Timing[run.Timing];
                RunLook look = run.LookAt(seconds, timing);
                FittedText text = look.Text;
                if (text.Blob is not { } blob)
                    continue;
                // A syllable's own transition, else the song's.
                if (Transitions.Evaluate(timing, run.Transition ?? display.Transition, display.TransitionSpan, seconds) is not { } visual)
                    continue;
                float alpha = visual.Alpha * rowAlpha;
                if (alpha <= 0.001f)
                    continue;

                SKRect ink = text.InkBounds;
                float right = x + Math.Max(text.AdvanceWidth, ink.Right);
                SKRect? clip = null;
                if (visual.Reveal < 1)
                {
                    float left = x + Math.Min(0, ink.Left);
                    right = left + (right - left) * visual.Reveal;
                    clip = new SKRect(left - 1, baseline - spacing * 2, right, baseline + spacing);
                }

                // Typewriter: reveal whole letters, with a cursor block over the one being typed.
                if (visual.Typed is { } typed && text.Positions.Length > 0)
                {
                    SKPoint[] positions = text.Positions;
                    int count = positions.Length;
                    float typedLetters = typed * count;
                    int shown = Math.Min(count, (int)Math.Floor(typedLetters));
                    float edge = shown < count ? x + positions[shown].X : right;
                    clip = new SKRect(x + Math.Min(0, ink.Left) - 1, baseline - spacing * 2, edge, baseline + spacing);
                    right = edge;
                    if (shown < count)
                    {
                        float next = shown + 1 < count ? x + positions[shown + 1].X : x + text.AdvanceWidth;
                        SKColor cursor = CursorColour(scene, row, r, look.Fill);
                        frame.Overlays.Add(new BandItem(new SKRect(edge, baseline + ink.Top, Math.Max(edge + 2, next), baseline + Math.Max(ink.Bottom, 2)), cursor, alpha * 0.85f));
                    }
                }

                var pivot = new SKPoint(x + text.AdvanceWidth / 2, baseline);
                frame.Slots.Add(new SlotItem(run.Syllable, x, baseline, scene.BeatWidth, run.IsPrimary));
                SKColor fill = rhymeColours is not null && rhymeColours.TryGetValue(r, out SKColor rhyme) ? rhyme : look.Fill;
                frame.Glyphs.Add(new GlyphItem(run.Syllable, blob, x, baseline, fill, alpha, visual.Scale, pivot, clip, visual.WidthScale));
                SKRect hit = new(x + ink.Left, baseline + ink.Top, x + ink.Left + (ink.Right - ink.Left) * visual.WidthScale, baseline + ink.Bottom);
                frame.Hits.Add(new HitRegion(run.Syllable, Scale(hit, visual.Scale, pivot)));
                if (visual.WidthScale < 1)
                    right = x + (right - x) * visual.WidthScale;
                runVisuals[r] = (alpha, visual.Reveal < 1 || visual.Typed is not null || visual.WidthScale < 1 ? right : float.PositiveInfinity);
            }

            foreach (int b in rhymeText ? [] : row.Bands)
            {
                RhymeBand band = scene.Bands[b];
                if (!runVisuals.TryGetValue(band.Run, out var shown))
                    continue;
                SKRect rect = band.Rect;
                rect.Offset(shiftX, baseline);
                rect.Right = Math.Min(rect.Right, shown.RevealRight);
                if (rect.Right > rect.Left)
                    frame.Bands.Add(new BandItem(rect, band.Colour, shown.Alpha));
            }
        }

        return frame;
    }

    /// <summary>
    /// The beat ruler for one frame, read through the active row: every half beat the camera shows gets a tick hanging
    /// from the top (bar lines the full height, beats to the middle, off-beats dimmer); each beat is numbered by its
    /// place in the bar, and each bar line "1" or, with bar numbers on, its bar's number. The row's syllables rise from the bottom, stressed ones to the
    /// middle. Sizes follow the strip's height (the design is 70 px tall).
    /// </summary>
    private static RulerFrame BuildRuler(CompiledScene scene, RulerStyle style, CompiledRow row, double seconds, float shiftX)
    {
        SKRect strip = style.Strip;
        float h = strip.Height, mid = h / 2, s = h / 70f, bw = scene.BeatWidth;
        var ruler = new RulerFrame(strip, 8 * s, style.Background, style.Border);
        if (bw <= 0)
            return ruler;

        // Screen x of a song beat on this row, and the half beats the strip covers.
        float XOf(double beat) => (float)(row.XOf(beat) * bw) + shiftX;
        double firstBeat = row.BeatAt((strip.Left - shiftX) / bw), lastBeat = row.BeatAt((strip.Right - shiftX) / bw);
        TempoMap tempo = scene.TempoMap;
        for (double half = Math.Ceiling(firstBeat * 2) / 2; half <= lastBeat + 1e-9; half += 0.5)
        {
            if (tempo.HasGrid && (half < 0 || half >= tempo.TotalBeats))
                continue;
            float x = XOf(half);
            bool onBeat = Math.Abs(half - Math.Round(half)) < 1e-9;
            if (!onBeat)
            {
                ruler.Ticks.Add(new RectItem(new SKRect(x, strip.Top, x + Math.Max(1, s), strip.Top + mid), style.OffbeatLine));
                continue;
            }
            BarPosition where = tempo.BarAt(Tick.FromBeats(Math.Round(half)));
            bool isBar = where.BeatInBar == 0;
            ruler.Ticks.Add(new RectItem(new SKRect(x, strip.Top, x + Math.Max(1, s), strip.Top + (isBar ? h : mid)), isBar ? style.BarLine : style.BeatLine));
            ruler.Labels.Add(isBar
                ? new LabelItem(style.BarNumbers ? where.Bar.ToString(CultureInfo.InvariantCulture) : "1", x + 6 * s, strip.Top + 16 * s, 13 * s, style.BarLabel, style.BarLabelFace)
                : new LabelItem((where.BeatInBar + 1).ToString(CultureInfo.InvariantCulture), x + 5 * s, strip.Top + 16 * s, 11 * s, style.BeatLabel, style.LabelFace));
        }

        // The row's syllables, at their slots' left edges: stressed ones tall and bright, the rest short and grey.
        foreach (int r in row.Runs)
        {
            GlyphRun run = scene.Runs[r];
            float x = run.X + shiftX;
            if (x < strip.Left || x > strip.Right)
                continue;
            float tall = run.Stressed ? mid : 16 * s, width = (run.Stressed ? 4 : 2.5f) * s;
            ruler.Ticks.Add(new RectItem(new SKRect(x - width / 2, strip.Bottom - tall, x + width / 2, strip.Bottom), run.Stressed ? style.Stressed : style.Unstressed));
        }

        // The playhead: where now falls on this row.
        if (tempo.HasGrid)
        {
            float x = XOf(tempo.BeatAtSeconds(seconds));
            if (x >= strip.Left && x <= strip.Right)
                ruler.Playhead = new PlayheadItem(x, strip.Top, strip.Bottom, 2 * s, 12 * s, 8 * s, style.Playhead);
        }
        return ruler;
    }

    /// <summary>One kind of grid line, in text sizes from the active row's baseline (negative is up), after the designs.</summary>
    private readonly record struct GridLevel(float Top, float Bottom, float Width, float Alpha, float Fade);

    // Brighter than the designs' values (0.57, 0.24, 0.14, 0.08), which were too faint to see in use.
    private static readonly GridLevel DownbeatLine = new(-1.47f, 1.11f, 0.028f, 0.8f, 0.237f);
    private static readonly GridLevel BeatLine = new(-1.17f, 0.81f, 0.016f, 0.5f, 0.155f);
    private static readonly GridLevel EighthLine = new(-1.0f, 0.64f, 0.014f, 0.32f, 0.085f);
    private static readonly GridLevel SixteenthLine = new(-0.94f, 0.58f, 0.014f, 0.2f, 0.055f);
    private static readonly SKColor GridColour = new(0xE5, 0xE8, 0xED);

    /// <summary>The narrowest gap between grid lines, in canvas units, below which a finer subdivision is left out.</summary>
    private const float MinimumGridGap = 6;

    /// <summary>
    /// The grid ruler for one frame, read through the active row, after the drum hit animation designs: a faded line at
    /// every beat, 8th and 16th the screen shows (finer ones left out when they'd crowd), stretched up behind the words
    /// and fading out at both ends, bars brightest and longest; each beat's number below the words (the downbeat in the
    /// accent colour); and below the words a mark for each syllable on the row that has been sung, stressed ones bright
    /// and tall. Marks spring up (squashed to 10% tall, past full, then settled) and slide in from the left as their
    /// syllable starts. Sizes are in text sizes.
    /// </summary>
    private static GridFrame BuildGrid(CompiledScene scene, RulerStyle style, CompiledRow row, double seconds, float shiftX, float baseline)
    {
        var grid = new GridFrame();
        float em = style.TextSize, bw = scene.BeatWidth;
        if (bw <= 0)
            return grid;
        TempoMap tempo = scene.TempoMap;
        float XOf(double beat) => (float)(row.XOf(beat) * bw) + shiftX;

        int split = bw / 4 >= MinimumGridGap ? 4 : bw / 2 >= MinimumGridGap ? 2 : 1;
        double first = Math.Ceiling(row.BeatAt(-shiftX / bw) * split) / split, last = row.BeatAt((scene.Width - shiftX) / bw);
        for (double beat = first; beat <= last + 1e-9; beat += 1.0 / split)
        {
            if (tempo.HasGrid && (beat < 0 || beat >= tempo.TotalBeats))
                continue;
            double whole = Math.Round(beat);
            bool onBeat = Math.Abs(beat - whole) < 1e-6, onEighth = Math.Abs(beat * 2 - Math.Round(beat * 2)) < 1e-6;
            BarPosition where = tempo.BarAt(Tick.FromBeats(whole));
            bool downbeat = onBeat && where.BeatInBar == 0;
            GridLevel level = downbeat ? DownbeatLine : onBeat ? BeatLine : onEighth ? EighthLine : SixteenthLine;
            float x = XOf(beat);
            grid.Lines.Add(new GridLineItem(x, baseline + level.Top * em, baseline + level.Bottom * em, Math.Max(1, level.Width * em),
                GridColour.WithAlpha((byte)(255 * level.Alpha)), level.Fade));
            if (!onBeat)
                continue;
            string text = downbeat
                ? (style.BarNumbers ? where.Bar.ToString(CultureInfo.InvariantCulture) : "1")
                : (where.BeatInBar + 1).ToString(CultureInfo.InvariantCulture);
            grid.Labels.Add(downbeat
                ? new LabelItem(text, x + 0.07f * em, baseline + 0.65f * em, 0.14f * em, style.Playhead, style.BarLabelFace)
                : new LabelItem(text, x + 0.07f * em, baseline + 0.65f * em, 0.125f * em, style.BeatLabel, style.LabelFace));
        }

        if (style.Marks == SyllableMark.None)
            return grid;
        foreach (int r in row.Runs)
        {
            GlyphRun run = scene.Runs[r];
            double age = seconds - scene.Timing[run.Timing].Onset;
            if (age < 0)
                continue;
            ReadOnlySpan<(double, double)> spring = [(0, 0.1), (0.05, 1.2), (0.12, 1)];
            ReadOnlySpan<(double, double)> slide = [(0, -0.083), (0.05, 0.014), (0.12, 0)];
            float tall = (float)DrumSymbols.Keyframes(spring, age);
            float x = run.X + shiftX + (float)DrumSymbols.Keyframes(slide, age) * em, y = baseline + 0.35f * em;
            SKColor colour = run.Stressed ? style.Stressed : style.Unstressed;
            grid.Marks.Add(style.Marks == SyllableMark.Diamond
                ? new MarkItem(SyllableMark.Diamond, x, y, (run.Stressed ? 0.11f : 0.08f) * em, (run.Stressed ? 0.11f : 0.08f) * em * tall,
                    run.Stressed ? SKColors.White : colour, 1, run.Stressed ? 0.35f : 0, 0.042f * em)
                : new MarkItem(SyllableMark.Tick, x, y, (run.Stressed ? 0.056f : 0.042f) * em, (run.Stressed ? 0.26f : 0.14f) * em * tall, colour, 1, 0, 0));
        }
        return grid;
    }

    /// <summary>Whether a song beat is the first beat of its bar (a whole beat only).</summary>
    private static bool IsDownbeat(TempoMap tempo, double beat)
    {
        double whole = Math.Round(beat);
        if (Math.Abs(beat - whole) > 1e-6 || (tempo.HasGrid && (whole < 0 || whole >= tempo.TotalBeats)))
            return false;
        return tempo.BarAt(Tick.FromBeats(whole)).BeatInBar == 0;
    }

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
