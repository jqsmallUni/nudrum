using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Layout.Scene;

namespace Wordrum.Layout.Placement;

/// <summary>
/// The standard placement regime (Docs/placement algorithm.txt). Its grid has x in beats and y in rows, with (0, 0)
/// at the first row's downbeat (each section's rows start again from its own start beat).
/// <para>
/// <b>Rows.</b> Row k holds <c>w_k</c> beats starting at beat <c>B_k</c>, and starts at grid x <c>x_k</c>:
/// <c>B_0</c> = the section's start, <c>x_0 = 0</c>, <c>B_(k+1) = B_k + w_k</c>, <c>x_(k+1) = x_k + w_k − shift_(k+1)</c>.
/// A beat b on row k sits at <c>x_k + (b − B_k)</c>, so a row down shows the same beat <c>shift</c> beats further left.
/// The widths and shifts come from <see cref="StandardRegimeSettings.Rows"/>, each layout used for its repeat count,
/// and the last one repeating once the list runs out.
/// </para>
/// <para>
/// <b>Row choice.</b> A word may go on a row whose reach (its beats, plus the camera's left padding before them and right padding after) holds it.
/// A pin wins; otherwise a word stays on the previous word's row while it's the same phrase, no line-ending
/// punctuation came before it, and it fits there; otherwise it goes on the row holding its first beat. Automatic
/// choices never go back past the last automatic choice (a pinned word doesn't move that floor). In loop mode a word
/// is also drawn on every other row of its section where the camera shows it while that row is on screen, including
/// after the camera shifts sideways.
/// </para>
/// <para>
/// <b>Camera.</b> The camera is <see cref="StandardRegimeSettings.CameraWidth"/> beats plus the left and right padding
/// wide, and as many rows high as fit the screen. It follows the rows alone (their widths and shifts, and the beat
/// grid's timing), never the lyrics, so moving a word to another row can't move it. Vertically it scrolls to each row
/// as the row's first beat comes. Horizontally it keeps the current beat of the current row within its width: while
/// that holds it stays put, and when a row starts or ends outside it, it moves just far enough, left or right. Each
/// move eases in to finish a lead-in before the beat it's for.
/// </para>
/// </summary>
public sealed class StandardRegime(StandardRegimeSettings settings) : IPlacementRegime
{
    private const double Epsilon = 1e-6;
    private const double MinimumCameraWidth = 0.25;

    /// <summary>Punctuation after a word that ends the line: the next word starts a new row.</summary>
    private static readonly System.Buffers.SearchValues<char> LineEndingPunctuation = System.Buffers.SearchValues.Create(",.;:!?—–");

    private double PaddingLeft => Math.Max(0, settings.CameraPaddingLeft);
    private double PaddingRight => Math.Max(0, settings.CameraPaddingRight);
    private double CameraWidth => Math.Max(MinimumCameraWidth, settings.CameraWidth);

    public PlacementPlan Place(PlacementInput input)
    {
        var state = new PlaceState(input);
        double viewWidth = PaddingLeft + CameraWidth + PaddingRight;

        // 1. Each section's rows.
        var sections = input.Sections.Select(section => AddSectionRows(state, section)).ToList();

        // 2. How the camera moves, from the rows alone: down to each row as its beats come, and sideways to keep the
        //    current beat in view. Sections that start on a clear screen hide the rows before them.
        EasedTrack activeRow = BuildActiveRowTrack(state);
        EasedTrack left = BuildLeftTrack(state);
        ApplyClears(state, input.Sections);

        // 3. Where each word goes. In loop mode a word is also drawn on every row whose view (what the camera shows
        //    while that row is on screen, shifts included) reaches it.
        IReadOnlyList<(double From, double To)> views = RowViews(state, activeRow, left, viewWidth);
        foreach (SectionRows section in sections)
            PlaceSectionWords(state, section, views);

        var camera = new CameraPath(left, activeRow, viewWidth, Math.Max(1, input.CameraRows), Math.Clamp(settings.ActiveRowPosition, 0, 1), PaddingLeft, CameraWidth);
        // 4. A line at every beat of the active row, bolder on each bar's downbeat.
        GridLines? lines = settings.BeatLineThickness > 0 || settings.BarLineThickness > 0
            ? new GridLines(1, settings.BeatLineColour, settings.BeatLineThickness, settings.BarLineColour, settings.BarLineThickness)
            : null;
        return new PlacementPlan(
            [.. state.Rows.Select(r => r.Build())],
            state.Placements.ToImmutable(),
            camera,
            state.Issues.ToImmutable(),
            lines,
            settings.Ruler is { Visible: true, Height: > 0 } ruler ? ruler : null);
    }

    // ------------------------------------------------------------------------------------------------------
    //  Rows
    // ------------------------------------------------------------------------------------------------------

    /// <summary>The row layouts in order, each repeated its count, then the last one forever.</summary>
    private IEnumerable<RowPattern> Patterns()
    {
        ImmutableArray<RowPattern> list = settings.Rows.IsDefaultOrEmpty ? [new RowPattern()] : settings.Rows;
        foreach (RowPattern pattern in list)
        {
            for (int i = 0; i < Math.Max(1, pattern.Repeat); i++)
                yield return pattern;
        }
        while (true)
            yield return list[^1];
    }

    /// <summary>
    /// A section's rows from <paramref name="startBeat"/> until one starts at or after <paramref name="endBeat"/>
    /// (always at least one).
    /// </summary>
    private List<RowSpan> BuildRows(double startBeat, double endBeat)
    {
        var rows = new List<RowSpan>();
        double beat = startBeat, x = 0, previousEndX = 0;
        using IEnumerator<RowPattern> patterns = Patterns().GetEnumerator();
        do
        {
            patterns.MoveNext();
            RowPattern pattern = patterns.Current;
            double width = Math.Max(RowPattern.MinimumWidth, pattern.Width);
            if (rows.Count > 0)
                x = previousEndX - pattern.Shift; // this row starts `shift` beats left of where the last one ended
            rows.Add(new RowSpan(rows.Count, beat, x, width, PaddingLeft, PaddingRight));
            previousEndX = x + width;
            beat += width;
        }
        while (beat < endBeat - Epsilon);
        return rows;
    }

    /// <summary>The consecutive rows (first..last) for which <paramref name="test"/> holds, or null when none does.</summary>
    private static (int First, int Last)? RangeWhere(List<RowSpan> rows, Func<RowSpan, bool> test)
    {
        int first = -1, last = -1;
        for (int k = 0; k < rows.Count; k++)
        {
            if (!test(rows[k]))
                continue;
            if (first < 0)
                first = k;
            last = k;
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>The row whose beats hold <paramref name="beat"/> (the first row for beats before the section).</summary>
    private static int RowAt(List<RowSpan> rows, double beat)
    {
        int at = 0;
        for (int k = 0; k < rows.Count; k++)
        {
            if (rows[k].StartBeat <= beat + Epsilon)
                at = k;
        }
        return at;
    }

    // ------------------------------------------------------------------------------------------------------
    //  Row choice and syllable placement
    // ------------------------------------------------------------------------------------------------------

    /// <summary>A section's rows: row k of the section is <c>state.Rows[RowOffset + k]</c>.</summary>
    private sealed record SectionRows(PlacementSection Section, int RowOffset, List<RowSpan> Spans);

    /// <summary>Adds a section's rows. Each row is active from a lead-in before its first beat.</summary>
    private SectionRows AddSectionRows(PlaceState state, PlacementSection section)
    {
        // Rows run to the section's end, or further if a word that starts in it ends after it.
        double lastEnd = section.Words.Count == 0 ? 0 : section.Words.Max(w => w.Word.Syllables[^1].End.Beats);
        List<RowSpan> spans = BuildRows(section.Section.Start.Beats, Math.Max(section.Section.End.Beats, lastEnd));
        int rowOffset = state.Rows.Count;
        foreach (RowSpan span in spans)
            state.Rows.Add(new RowBuilder(state.Rows.Count, section.Section, span) { ActiveFrom = BeatTime(state, span.StartBeat) });
        return new SectionRows(section, rowOffset, spans);
    }

    /// <summary>
    /// What each row can show: the grid x range the camera covers while the row is on screen, from when the camera
    /// starts scrolling to it until it has faded out of the history (or a clear hides it).
    /// </summary>
    private static List<(double From, double To)> RowViews(PlaceState state, EasedTrack activeRow, EasedTrack left, double viewWidth)
    {
        var views = new List<(double From, double To)>(state.Rows.Count);
        int history = Math.Max(1, state.Input.Display.HistoryRows);
        ImmutableArray<EasedTrack.Step> rowSteps = activeRow.Steps;
        for (int i = 0; i < state.Rows.Count; i++)
        {
            double shown = i < rowSteps.Length ? rowSteps[i].EaseStart : state.Rows[i].ActiveFrom;
            double gone = i + history + 1 < rowSteps.Length ? rowSteps[i + history + 1].Time : double.PositiveInfinity;
            gone = Math.Min(gone, state.Rows[i].HiddenFrom);

            // The camera's left edge only rests at its steps' values, so its extremes in the window are among them.
            double min = left.ValueAt(shown), max = min;
            foreach (EasedTrack.Step step in left.Steps)
            {
                if (step.EaseStart >= gone)
                    break;
                if (step.Time > shown)
                {
                    min = Math.Min(min, step.Value);
                    max = Math.Max(max, step.Value);
                }
            }
            views.Add((min, max + viewWidth));
        }
        return views;
    }

    private void PlaceSectionWords(PlaceState state, SectionRows rowsOf, IReadOnlyList<(double From, double To)> views)
    {
        IReadOnlyList<PlacedWord> words = rowsOf.Section.Words;
        List<RowSpan> spans = rowsOf.Spans;
        int rowOffset = rowsOf.RowOffset;
        double wordGap = Math.Max(0, state.Input.Display.WordGapBeats);
        var flow = new PhraseFlow();
        foreach ((Word word, int phrase) in words)
        {
            // The word's span in beats; the gap after it doesn't need to fit.
            double start = word.Syllables[0].Onset.Beats;
            double end = Math.Max(start, word.Syllables[^1].End.Beats - wordGap);
            (int First, int Last)? fits = RangeWhere(spans, r => r.Fits(start, end));
            (int First, int Last)? partly = RangeWhere(spans, r => r.Overlaps(start, end));
            int? pin = state.Input.Pins.GetValueOrDefault(word.Id)?.RowChoice;

            int chosen = ChooseRow(state, rowsOf.Section.Section, spans, word, phrase, start, pin, fits, partly, flow);

            // Loop mode: also on every other row of the section where the camera shows the word while that row is on
            // screen, however far the camera has shifted.
            IEnumerable<int> copies = settings.RowMode == RowMode.Loop
                ? Enumerable.Range(0, spans.Count).Where(k => k == chosen || Visible(views[rowOffset + k], spans[k], start, end)).ToList()
                : [chosen];
            foreach (int k in copies)
                PlaceWord(state, state.Rows[rowOffset + k], word, isPrimary: k == chosen);
        }
    }

    /// <summary>Whether a word (beats <paramref name="start"/>–<paramref name="end"/>) on a row falls in that row's view.</summary>
    private static bool Visible((double From, double To) view, RowSpan row, double start, double end) =>
        row.X(end) > view.From + Epsilon && row.X(start) < view.To - Epsilon;

    /// <summary>The row (within the section) a word goes on; see the class summary for the rule.</summary>
    private static int ChooseRow(
        PlaceState state, Section section, List<RowSpan> rows, Word word, int phrase, double start, int? pin,
        (int First, int Last)? fits, (int First, int Last)? partly, PhraseFlow flow)
    {
        int chosen;
        bool isPinned = false;
        if (pin is int pinned && pinned >= 0 && pinned < rows.Count)
        {
            // A pin may put a word on any row of its section, even one where it's out of the row's reach.
            chosen = pinned;
            isPinned = true;
        }
        else if (fits is not { } range)
        {
            // Too long for any row: the row holding its start (not before the previous word's), kept to the rows it's
            // at least partly on.
            int at = Math.Max(RowAt(rows, start), Math.Max(flow.FloorRow, 0));
            chosen = partly is { } visible ? Math.Clamp(at, visible.First, visible.Last) : at;
            state.Issues.Add(new LayoutIssue(
                $"\"{word.Text}\" is longer than its row; widen the rows or the camera padding.", word.Id, section.Id));
        }
        else
        {
            bool continuesPhrase = phrase == flow.PreviousPhrase && !flow.PreviousEndsLine
                                   && flow.PreviousRow >= range.First && flow.PreviousRow <= range.Last;
            chosen = continuesPhrase ? flow.PreviousRow : Math.Clamp(RowAt(rows, start), range.First, range.Last);
            chosen = Math.Clamp(Math.Max(chosen, flow.FloorRow), range.First, range.Last);
        }

        // The next word of the phrase may follow this one, pinned or not; but only automatic choices raise the floor
        // that later rows can't go below, so a word pinned far away doesn't drag the words after it there.
        flow.PreviousRow = chosen;
        if (!isPinned)
            flow.FloorRow = chosen;
        flow.PreviousPhrase = phrase;
        flow.PreviousEndsLine = word.Punctuation.AsSpan().IndexOfAny(LineEndingPunctuation) >= 0;
        return chosen;
    }

    /// <summary>Places each syllable of a word on a row at its beat's x there.</summary>
    private static void PlaceWord(PlaceState state, RowBuilder row, Word word, bool isPrimary)
    {
        bool showSlide = state.Input.Display.ShowSlide;
        foreach (Syllable syllable in word.Syllables)
        {
            double drawnAt = (showSlide ? syllable.SungOnset : syllable.Onset).Beats;
            state.Placements.Add(new SyllablePlacement(syllable.Id, word.Id, row.Index, row.Span.X(drawnAt), isPrimary));
        }
    }

    // ------------------------------------------------------------------------------------------------------
    //  Camera
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The camera's active row: one step per row, arriving a lead-in before the row's first beat and easing over the
    /// scroll ease (beats, turned into seconds at the tempo there).
    /// </summary>
    private static EasedTrack BuildActiveRowTrack(PlaceState state)
    {
        var steps = ImmutableArray.CreateBuilder<EasedTrack.Step>();
        double previousTime = double.NegativeInfinity;
        foreach (RowBuilder row in state.Rows)
        {
            double time = Math.Max(row.ActiveFrom, previousTime);
            steps.Add(new EasedTrack.Step(time, Math.Max(previousTime, time - Ease(state, time)), row.Index));
            previousTime = time;
        }
        return new EasedTrack(steps.ToImmutable());
    }

    /// <summary>
    /// The camera's left edge over time, from the rows alone. The camera keeps <see cref="CameraWidth"/> beats in view
    /// (the padding shows beyond them). It starts with the first row's downbeat at the left of that width. Going
    /// through every beat of every row in order: if the beat (x to x + 1 on its row) is within the width nothing moves;
    /// if it's left of it, the camera moves left until the beat is at the left edge; if it's right of it, the camera
    /// moves right until the beat is at the right edge. Each move eases in to finish a lead-in before that beat.
    /// So a row that ends further right than the camera shows moves it right on its last beat, and a row that starts
    /// further left moves it left just before its first beat. When every row's width equals its shift and the camera
    /// is at least as wide as the rows, every row covers the same x, so the camera never moves sideways. Widths and
    /// shifts may be fractions: a row's last step is then the part of a beat that's left.
    /// </summary>
    private EasedTrack BuildLeftTrack(PlaceState state)
    {
        double width = CameraWidth;
        double core = 0; // the left edge of the camera's width; the padding shows beyond it
        var steps = ImmutableArray.CreateBuilder<EasedTrack.Step>();
        double previousTime = double.NegativeInfinity;
        foreach (RowBuilder row in state.Rows)
        {
            RowSpan span = row.Span;
            for (int beat = 0; beat < (int)Math.Ceiling(span.Width - Epsilon); beat++)
            {
                double left = span.StartX + beat, right = Math.Min(left + 1, span.StartX + span.Width);
                double target = core;
                if (left < core - Epsilon || right - left > width + Epsilon)
                    target = left;
                else if (right > core + width + Epsilon)
                    target = right - width;

                double time = Math.Max(BeatTime(state, span.StartBeat + beat), previousTime);
                if (steps.Count == 0)
                {
                    steps.Add(new EasedTrack.Step(time, time, target - PaddingLeft)); // where the camera starts
                    previousTime = time;
                }
                else if (Math.Abs(target - core) > Epsilon)
                {
                    steps.Add(new EasedTrack.Step(time, Math.Max(previousTime, time - Ease(state, time)), target - PaddingLeft));
                    previousTime = time;
                }
                core = target;
            }
        }
        return new EasedTrack(steps.ToImmutable());
    }

    /// <summary>When the camera should be in place for a beat: the default lead-in before it, so entering text is seen.</summary>
    private static double BeatTime(PlaceState state, double beat)
    {
        double leadIn = Math.Max(0, state.Input.Display.DefaultLeadInBeats);
        return state.Input.Tempo.SecondsAt(Wordrum.Core.Time.Tick.FromBeats(beat - leadIn));
    }

    /// <summary>The scroll ease in seconds at a moment (it's set in beats).</summary>
    private static double Ease(PlaceState state, double seconds)
    {
        double beats = Math.Max(0, state.Input.Display.ScrollEaseBeats);
        return beats * 60 / state.Input.Tempo.BpmAt(state.Input.Tempo.TickAt(seconds));
    }

    /// <summary>A section that clears the screen hides every earlier section's rows once its own first row is active.</summary>
    private static void ApplyClears(PlaceState state, IReadOnlyList<PlacementSection> sections)
    {
        for (int s = 1; s < sections.Count; s++)
        {
            Section section = sections[s].Section;
            if (section.DisplayBreak != DisplayBreak.Clear)
                continue;
            double clearAt = state.Rows.Where(r => r.Section.Id == section.Id).Select(r => r.ActiveFrom).DefaultIfEmpty(double.PositiveInfinity).Min();
            foreach (RowBuilder row in state.Rows)
            {
                if (row.Section.Start < section.Start)
                    row.HiddenFrom = Math.Min(row.HiddenFrom, clearAt);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------
    //  Working types
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One row's beats: it holds <see cref="Width"/> beats from <see cref="StartBeat"/>, the first at grid x
    /// <see cref="StartX"/>. Its reach adds the camera's left padding before and right padding after.
    /// </summary>
    private readonly record struct RowSpan(int K, double StartBeat, double StartX, double Width, double PaddingLeft, double PaddingRight)
    {
        public double X(double beat) => StartX + (beat - StartBeat);
        private double ReachStart => StartBeat - PaddingLeft;
        private double ReachEnd => StartBeat + Width + PaddingRight;

        /// <summary>The span lies wholly within the row's reach.</summary>
        public bool Fits(double start, double end) => start >= ReachStart - Epsilon && end <= ReachEnd + Epsilon;

        /// <summary>The span is at least partly within the row's reach.</summary>
        public bool Overlaps(double start, double end) => start < ReachEnd - Epsilon && end > ReachStart + Epsilon;
    }

    /// <summary>
    /// The previous word's row, which the next word of the same phrase follows, and the floor: the last automatically
    /// chosen row, which later automatic choices don't go below.
    /// </summary>
    private sealed class PhraseFlow
    {
        public int PreviousRow = -1;
        public int FloorRow = -1;
        public int PreviousPhrase = -1;
        public bool PreviousEndsLine;
    }

    private sealed class RowBuilder(int index, Section section, RowSpan span)
    {
        public int Index { get; } = index;
        public Section Section { get; } = section;
        public RowSpan Span { get; } = span;
        public double ActiveFrom { get; init; }
        public double HiddenFrom { get; set; } = double.PositiveInfinity;

        public GridRow Build() => new(Index, Section.Id, Span.K, Index, Span.StartBeat, Span.StartX, Span.Width, ActiveFrom, HiddenFrom);
    }

    private sealed class PlaceState(PlacementInput input)
    {
        public PlacementInput Input { get; } = input;
        public List<RowBuilder> Rows { get; } = [];
        public ImmutableArray<SyllablePlacement>.Builder Placements { get; } = ImmutableArray.CreateBuilder<SyllablePlacement>();
        public ImmutableArray<LayoutIssue>.Builder Issues { get; } = ImmutableArray.CreateBuilder<LayoutIssue>();
    }
}
