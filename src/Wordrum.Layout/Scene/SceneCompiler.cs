using System.Collections.Immutable;
using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Fonts;
using Wordrum.Layout.Ruler;
using Wordrum.Layout.Text;

namespace Wordrum.Layout.Scene;

/// <summary>
/// Turns a project snapshot into a <see cref="CompiledScene"/> (Docs/PLAN.md §6): timing, the row grid, row choice,
/// shaping and fitting, rhyme bands and the scroll curve. Fitted text is cached between compiles, so moving one
/// syllable only refits that syllable. Not thread-safe: run one compile at a time (the snapshot it reads is immutable,
/// so that can be on any thread).
/// </summary>
/// <remarks>
/// Row choice is the Phase 2 rule: a word goes on the row whose loop holds its first syllable, and the next word of
/// the same phrase stays on that row while it fits, unless punctuation after the previous word ends the line. The cost-based assigner and automatic placement replace it in
/// Phase 8 (§6.3–6.4); a pinned row (<see cref="WordRow.RowChoice"/>) already wins.
/// </remarks>
public sealed class SceneCompiler(FontLibrary fonts) : IDisposable
{
    private readonly record struct FitKey(string Face, string Text, int SlotQuarterPixels, float Size, LyricStyle Style, bool Cap);

    private static readonly System.Buffers.SearchValues<char> LineEndingPunctuation = System.Buffers.SearchValues.Create(",.;:!?—–");

    private Dictionary<FitKey, FittedText> fitCache = [];
    private Dictionary<FitKey, FittedText> previousFits = [];

    public SceneCompiler() : this(new FontLibrary())
    {
        ownsFonts = true;
    }

    private readonly bool ownsFonts;

    public CompiledScene Compile(Project project, CancellationToken cancellationToken = default)
    {
        // Keep only the fits the last compile used, so the cache can't grow without bound.
        (previousFits, fitCache) = (fitCache, previousFits);
        fitCache.Clear();

        Song song = project.Song;
        Visualisation vis = project.Visualisation;
        CanvasSettings canvas = vis.Layout.Canvas;
        float width = Math.Max(16, canvas.Width), height = Math.Max(16, canvas.Height);
        LyricDisplay display = vis.Look.LyricDisplay;
        LyricStyle style = vis.Look.Typography.Styles.IsDefaultOrEmpty ? new LyricStyle() : vis.Look.Typography.Styles[0];
        FontFace face = fonts.Resolve(style.Font);
        float fontSize = (float)Math.Max(1, style.Size * height);
        SKColor fill = ParseColour(style.Fill, SKColors.White);
        TempoMap tempo = song.TempoMap;
        var issues = ImmutableArray.CreateBuilder<LayoutIssue>();

        // ---------- 1. Timing ----------
        var words = new List<(Word Word, int Phrase)>();
        for (int p = 0; p < song.Lyrics.Phrases.Length; p++)
        {
            foreach (Word word in song.Lyrics.Phrases[p].Words)
            {
                // Syllables the rhythm has no note for yet aren't shown.
                ImmutableArray<Syllable> placed = word.Syllables.IsDefault ? [] : [.. word.Syllables.Where(s => s.IsPlaced)];
                if (!placed.IsEmpty)
                    words.Add((word with { Syllables = placed }, p));
            }
        }
        words.Sort((a, b) => a.Word.Syllables[0].Onset.CompareTo(b.Word.Syllables[0].Onset));

        var timing = ImmutableArray.CreateBuilder<SyllableTiming>();
        var timingIndex = new Dictionary<SyllableId, int>();
        Tick defaultLeadIn = Tick.FromBeats(Math.Max(0, display.DefaultLeadInBeats));
        foreach ((Word word, _) in words)
        {
            foreach (Syllable syllable in word.Syllables)
            {
                Tick leadIn = Tick.Max(Tick.Zero, syllable.LeadIn ?? defaultLeadIn);
                // Lit at the sung time (grid + slide); laid out on the grid.
                double onset = tempo.SecondsAt(syllable.SungOnset);
                timingIndex[syllable.Id] = timing.Count;
                timing.Add(new SyllableTiming(
                    syllable.Id,
                    Math.Min(onset, tempo.SecondsAt(syllable.SungOnset - leadIn)),
                    onset,
                    Math.Max(onset, tempo.SecondsAt(syllable.End + syllable.Slide))));
            }
        }

        // ---------- 2. Sections ----------
        List<Section> sections = song.Sections.IsDefaultOrEmpty
            ? ImplicitSection(words, tempo)
            : [.. song.Sections.OrderBy(s => s.Start)];

        var sectionWords = new List<(Word Word, int Phrase)>[sections.Count];
        for (int s = 0; s < sections.Count; s++)
            sectionWords[s] = [];
        int outside = 0;
        foreach ((Word word, int phrase) item in words)
        {
            Tick onset = item.word.Syllables[0].Onset;
            int s = sections.FindIndex(section => onset >= section.Start && onset < section.End);
            if (s >= 0)
                sectionWords[s].Add(item);
            else
                outside++;
        }
        if (outside > 0)
            issues.Add(new LayoutIssue(outside == 1 ? "1 word is outside every section, so it isn't shown." : $"{outside} words are outside every section, so they aren't shown."));

        // ---------- 3. Rows, row choice, fitting ----------
        var rhymeOf = new Dictionary<SyllableId, RhymeGroupId>();
        foreach (RhymeGroup group in song.Rhymes.IsDefault ? [] : song.Rhymes)
        {
            foreach (RhymeMember member in group.Members)
                rhymeOf.TryAdd(member.SyllableId, group.Id);
        }

        var rows = new List<RowBuilder>();
        var runs = ImmutableArray.CreateBuilder<GlyphRun>();
        float spacing = (float)(display.RowSpacing * height);
        double wordGap = Math.Max(0, display.WordGapBeats);

        for (int s = 0; s < sections.Count; s++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Section section = sections[s];
            List<(Word Word, int Phrase)> list = sectionWords[s];
            double lastEnd = list.Count == 0 ? 0 : list.Max(w => w.Word.Syllables[^1].End.Beats);
            ImmutableArray<RowFrame> frames = RulerGeometry.BuildRows(vis.Layout.Ruler, section.Start.Beats, Math.Max(section.End.Beats, lastEnd));

            int rowOffset = rows.Count;
            foreach (RowFrame frame in frames)
                rows.Add(new RowBuilder(rows.Count, section, frame, spacing, width, tempo));

            int previousRow = -1, previousPhrase = -1;
            bool previousEndsLine = false;
            foreach ((Word word, int phrase) in list)
            {
                double start = word.Syllables[0].Onset.Beats;
                double end = Math.Max(start, word.Syllables[^1].End.Beats - wordGap);
                // Rows the whole word fits on (preferred for the automatic choice), and rows it is at least partly on
                // (where a loop word is drawn, cut off at the edge, and where a pin may put it).
                (int First, int Last)? candidates = RulerGeometry.CandidateRows(frames, start, end);
                (int First, int Last)? visible = RulerGeometry.VisibleRows(frames, start, end);
                WordRow? setting = vis.Layout.WordRows.GetValueOrDefault(word.Id);

                int chosen;
                if (setting?.RowChoice is int pinned && pinned >= 0 && pinned < frames.Length)
                {
                    // A pin may put a word on any row of its verse, even one where it is off screen (to hide it, or to
                    // have it slide in when the downbeat moves).
                    chosen = pinned;
                }
                else if (candidates is not { } range)
                {
                    int at = Math.Max(RulerGeometry.RowAt(frames, start), Math.Max(previousRow, 0));
                    chosen = visible is { } partly ? Math.Clamp(at, partly.First, partly.Last) : at;
                    issues.Add(new LayoutIssue(visible is null
                        ? $"\"{word.Text}\" doesn't fit on any row; widen the screen or move the placement."
                        : $"\"{word.Text}\" is partly off screen on every row; widen the screen or move the placement.", word.Id, section.Id));
                }
                else
                {
                    bool continuesPhrase = phrase == previousPhrase && !previousEndsLine && previousRow >= range.First && previousRow <= range.Last;
                    chosen = continuesPhrase ? previousRow : Math.Clamp(RulerGeometry.RowAt(frames, start), range.First, range.Last);
                    chosen = Math.Clamp(Math.Max(chosen, previousRow), range.First, range.Last);
                }
                previousRow = chosen;
                previousPhrase = phrase;
                previousEndsLine = word.Punctuation.AsSpan().IndexOfAny(LineEndingPunctuation) >= 0;

                IEnumerable<int> copies = (setting?.Mode ?? display.RowMode) == RowMode.Loop && visible is { } loop
                    ? Enumerable.Range(loop.First, loop.Last - loop.First + 1)
                    : [chosen];
                foreach (int k in copies)
                {
                    RowBuilder row = rows[rowOffset + k];
                    for (int i = 0; i < word.Syllables.Length; i++)
                    {
                        Syllable syllable = word.Syllables[i];
                        bool last = i == word.Syllables.Length - 1;
                        double slotBeats = Math.Max(0, syllable.Duration.Beats - (last ? wordGap : 0));
                        float slot = (float)(slotBeats * row.BeatWidth);
                        FittedText text = Fit(face, syllable.Text, slot, fontSize, style, last);
                        var run = new GlyphRun(
                            runs.Count, syllable.Id, word.Id, timingIndex[syllable.Id], row.Index, k == chosen,
                            (float)row.Frame.OffsetX(syllable.Onset.Beats, width), slot, text, fill);
                        row.Runs.Add(run.Index);
                        // A word pinned where it's off screen doesn't make its row the active one.
                        if (run.IsPrimary && row.Frame.Shows(start, end))
                            row.ActiveFrom = Math.Min(row.ActiveFrom, timing[run.Timing].LeadInStart);
                        runs.Add(run);
                    }
                }
            }
        }

        // ---------- 4. Rhyme bands ----------
        var bands = ImmutableArray.CreateBuilder<RhymeBand>();
        var rhymeStyles = new Dictionary<RhymeGroupId, RhymeStyle>();
        foreach (RhymeStyle rhymeStyle in vis.Look.Typography.RhymeStyles.IsDefault ? [] : vis.Look.Typography.RhymeStyles)
            rhymeStyles.TryAdd(rhymeStyle.Group, rhymeStyle);
        float descent;
        using (var metricsFont = new SKFont(face.Typeface, fontSize))
            descent = metricsFont.Metrics.Descent;

        foreach (RowBuilder row in rows)
        {
            var rhymed = new List<(GlyphRun Run, RhymeGroupId Group, RhymeStyle Style)>();
            foreach (int r in row.Runs)
            {
                GlyphRun run = runs[r];
                if (run.Text.InkBounds.IsEmpty || !rhymeOf.TryGetValue(run.Syllable, out RhymeGroupId group))
                    continue;
                if (rhymeStyles.TryGetValue(group, out RhymeStyle? rhymeStyle) && rhymeStyle.Visible)
                    rhymed.Add((run, group, rhymeStyle));
            }
            if (rhymed.Count == 0)
                continue;

            // Text and Descenders bands share one top per row, so neighbouring highlights line up.
            float rowTop = rhymed.Min(item => item.Run.Text.InkBounds.Top);
            foreach ((GlyphRun run, RhymeGroupId group, RhymeStyle rhymeStyle) in rhymed)
            {
                float pad = (float)(rhymeStyle.Padding * height);
                SKRect ink = run.Text.InkBounds;
                (float top, float bottom) = rhymeStyle.Mode switch
                {
                    HighlightMode.Individual => (ink.Top, ink.Bottom),
                    HighlightMode.Descenders => (rowTop, descent),
                    _ => (rowTop, 0f)
                };
                var rect = new SKRect(run.OffsetX + ink.Left - pad, top - pad, run.OffsetX + ink.Right + pad, bottom + pad);
                row.Bands.Add(bands.Count);
                bands.Add(new RhymeBand(run.Index, group, rect, ParseColour(rhymeStyle.Colour, SKColors.White)));
            }
        }

        // ---------- 5. Scroll and clearing ----------
        var steps = ImmutableArray.CreateBuilder<ScrollCurve.Step>();
        double previousTime = double.NegativeInfinity;
        foreach (RowBuilder row in rows)
        {
            if (double.IsPositiveInfinity(row.ActiveFrom))
                continue;
            double time = Math.Max(row.ActiveFrom, previousTime);
            double ease = Math.Max(0, display.ScrollEaseBeats) * 60 / tempo.BpmAt(tempo.TickAt(time));
            steps.Add(new ScrollCurve.Step(time, Math.Max(previousTime, time - ease), row.Index));
            previousTime = time;
        }

        for (int s = 1; s < sections.Count; s++)
        {
            if (sections[s].DisplayBreak != DisplayBreak.Clear)
                continue;
            double clearAt = rows.Where(r => r.Section.Id == sections[s].Id && !double.IsPositiveInfinity(r.ActiveFrom))
                .Select(r => r.ActiveFrom).DefaultIfEmpty(double.PositiveInfinity).Min();
            foreach (RowBuilder row in rows)
            {
                if (row.Section.Start < sections[s].Start)
                    row.HiddenFrom = Math.Min(row.HiddenFrom, clearAt);
            }
        }

        previousFits.Clear();
        return new CompiledScene(
            width, height, ParseColour(canvas.Background, SKColors.Black),
            timing.ToImmutable(),
            [.. rows.Select(row => row.Build())],
            runs.ToImmutable(),
            bands.ToImmutable(),
            new ScrollCurve(steps.ToImmutable()),
            issues.ToImmutable(),
            display,
            vis.Layout.Ruler,
            tempo);
    }

    private FittedText Fit(FontFace face, string text, float slot, float size, LyricStyle style, bool cap)
    {
        var key = new FitKey(face.Key, text, (int)MathF.Round(slot * 4), size, style, cap);
        if (fitCache.TryGetValue(key, out FittedText? fitted))
            return fitted;
        if (!previousFits.TryGetValue(key, out fitted))
            fitted = TextFitter.Fit(face, text, slot, size, style, cap);
        fitCache[key] = fitted;
        return fitted;
    }

    /// <summary>With no sections, the whole verse is one: from the bar holding the first word to the end of the last.</summary>
    private static List<Section> ImplicitSection(List<(Word Word, int Phrase)> words, TempoMap tempo)
    {
        if (words.Count == 0)
            return [new Section { Name = "Song", Start = Tick.Zero, End = Tick.FromBeats(4) }];
        Tick first = words[0].Word.Syllables[0].Onset;
        Tick last = words.Max(w => w.Word.Syllables[^1].End);
        Tick start = Tick.FromBeats(tempo.FirstBeatOfBar(tempo.BarAt(first).Bar));
        return [new Section { Name = "Song", Start = start, End = Tick.Max(last, start + new Tick(1)) }];
    }

    private static SKColor ParseColour(string? text, SKColor fallback) =>
        text is not null && SKColor.TryParse(text, out SKColor colour) ? colour : fallback;

    public void Dispose()
    {
        fitCache.Clear();
        previousFits.Clear();
        if (ownsFonts)
            fonts.Dispose();
    }

    private sealed class RowBuilder(int index, Section section, RowFrame frame, float spacing, float canvasWidth, TempoMap tempo)
    {
        public int Index { get; } = index;
        public Section Section { get; } = section;
        public RowFrame Frame { get; } = frame;
        public float BeatWidth { get; } = (float)frame.BeatWidth(canvasWidth);
        public List<int> Runs { get; } = [];
        public List<int> Bands { get; } = [];
        public double ActiveFrom { get; set; } = double.PositiveInfinity;
        public double HiddenFrom { get; set; } = double.PositiveInfinity;

        public CompiledRow Build()
        {
            var marks = ImmutableArray.CreateBuilder<RulerMark>();
            int firstBeat = (int)Math.Ceiling(Frame.VisibleStart - RowFrame.Epsilon);
            for (int beat = firstBeat; beat < Frame.VisibleEnd - RowFrame.Epsilon; beat++)
            {
                if (tempo.HasGrid && (beat < 0 || beat >= tempo.TotalBeats))
                    continue;
                bool isBar = tempo.BarAt(new Tick((long)beat * Tick.PerBeat)).BeatInBar == 0;
                marks.Add(new RulerMark((float)Frame.OffsetX(beat, canvasWidth), isBar));
            }

            return new CompiledRow(
                Index, Section.Id, Frame, BeatWidth, Index * spacing,
                double.IsPositiveInfinity(ActiveFrom) ? double.NaN : ActiveFrom,
                HiddenFrom, marks.ToImmutable(), [.. Runs], [.. Bands]);
        }
    }
}
