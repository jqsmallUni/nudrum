using System.Collections.Immutable;
using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Fonts;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Text;

namespace Wordrum.Layout.Scene;

/// <summary>
/// Turns a project snapshot into a <see cref="CompiledScene"/> (Docs/PLAN.md §6). Where things go on screen is the
/// placement regime's decision (Docs/placement algorithm.txt): the compiler gathers the words and their timing, asks
/// the regime to place them, then does what the regime doesn't: fitting each syllable in its styles, and rhyme bands.
/// Fitted text is cached between compiles, so moving one syllable only refits that syllable. Not thread-safe: run one
/// compile at a time (the snapshot it reads is immutable, so that can be on any thread).
/// </summary>
/// <remarks>
/// Everything here is worked out once per edit, not per frame: the renderer (FrameEvaluator) only has to ask where the
/// camera is and which look each run has at the current time.
/// </remarks>
public sealed class SceneCompiler(FontLibrary fonts) : IDisposable
{
    private readonly record struct FitKey(string Face, string Text, int SlotQuarterPixels, float Size, LyricStyle Style, bool Cap);

    private Dictionary<FitKey, FittedText> fitCache = [];
    private Dictionary<FitKey, FittedText> previousFits = [];

    public SceneCompiler() : this(new FontLibrary())
    {
        ownsFonts = true;
    }

    private readonly bool ownsFonts;

    /// <summary>
    /// Reads which syllables are stressed, for the stressed style. Pronunciation lives outside the layout, so the app
    /// provides it; without it no syllable counts as stressed.
    /// </summary>
    public Func<Project, IReadOnlySet<SyllableId>>? StressedSyllables { get; set; }

    /// <summary>The open project package's folder, so font files stored inside it can be read (see <see cref="FontLibrary.PackageFolder"/>).</summary>
    public string? PackageFolder
    {
        get => fonts.PackageFolder;
        set => fonts.PackageFolder = value;
    }

    // ======================================================================================================
    //  Compile: the overview. Each numbered step is a method below, in the same order.
    // ======================================================================================================

    /// <summary>
    /// Builds the scene for one project snapshot: words and timing → sections → placement (by the regime) → glyph
    /// runs (fitted text) → rhyme bands.
    /// </summary>
    public CompiledScene Compile(Project project, CancellationToken cancellationToken = default)
    {
        BeginFitGeneration();
        var c = new CompileContext(project, fonts, StressedSyllables);

        // 1. Which words can be shown (their syllables have notes), and when each syllable lights up, in seconds.
        List<PlacedWord> words = CollectPlacedWords(c.Song);
        BuildTiming(c, words);

        // 2. Which section each word belongs to. With no sections, the whole verse is one.
        List<Section> sections = c.Song.Sections.IsDefaultOrEmpty
            ? ImplicitSection(words, c.Tempo)
            : [.. c.Song.Sections.OrderBy(s => s.Start)];
        List<PlacedWord>[] sectionWords = AssignToSections(c, words, sections);
        cancellationToken.ThrowIfCancellationRequested();

        // 3. The placement regime decides the rows, where every syllable copy sits (in grid units) and how the camera moves.
        IPlacementRegime regime = PlacementRegimes.For(c.Vis.Layout.Placement);
        PlacementPlan plan = regime.Place(new PlacementInput(
            [.. sections.Select((section, s) => new PlacementSection(section, sectionWords[s]))],
            c.TimingById,
            c.Vis.Layout.WordRows,
            c.Display,
            c.Tempo,
            CameraRows: c.Height / c.RowSpacing));
        c.Issues.AddRange(plan.Issues);
        cancellationToken.ThrowIfCancellationRequested();

        // 4. Grid units to canvas units: the camera's width fills the canvas width, and a grid row is one row spacing.
        float beatWidth = (float)(c.Width / plan.Camera.Width);
        BuildRows(c, plan);
        BuildRuns(c, plan, words, beatWidth);

        // 5. Highlight rectangles behind rhymed syllables.
        BuildRhymeBands(c);

        // Fits from the last compile that this one didn't reuse are dropped now.
        previousFits.Clear();
        return new CompiledScene(
            c.Width, c.Height, ParseColour(c.Vis.Layout.Canvas.Background, SKColors.Black),
            c.Timing.ToImmutable(),
            [.. c.Rows.Select(row => row.Build())],
            c.Runs.ToImmutable(),
            c.Bands.ToImmutable(),
            plan.Camera,
            beatWidth,
            c.Issues.ToImmutable(),
            c.Display,
            c.Tempo,
            plan.BeatLines is { Spacing: > 0 } lines
                ? new BeatLineStyle(lines.Spacing, ParseColour(lines.Colour, new SKColor(0xF0, 0xEE, 0xE7, 0x2E)), (float)lines.Thickness,
                    ParseColour(lines.BarColour, new SKColor(0xF0, 0xEE, 0xE7, 0x66)), (float)lines.BarThickness)
                : null,
            plan.Ruler is { } ruler ? RulerStyleOf(c, ruler) : null,
            RowEntries(c),
            BuildDrums(c));
    }

    /// <summary>
    /// 6. The drum overlay: the hits whose voices are drawn, in time order, each with its voice's symbol (its own or its
    /// default) and colour (the symbol's own or the voice's), and when it's gone (its lifetime is in beats).
    /// </summary>
    private static DrumTrack? BuildDrums(CompileContext c)
    {
        Drums drums = c.Song.Drums;
        DrumOverlay overlay = c.Vis.Look.DrumOverlay;
        if (!overlay.Visible || drums.Hits.IsDefaultOrEmpty || drums.Kit.IsDefaultOrEmpty || !c.Tempo.HasGrid)
            return null;

        var voices = new Dictionary<DrumVoiceId, (DrumSymbol Symbol, SKColor Colour)>();
        foreach (DrumVoice voice in drums.Kit)
        {
            DrumSymbol symbol = overlay.SymbolFor(voice, drums.Kit);
            if (symbol.Shape == DrumSymbolShape.None || symbol.Size <= 0)
                continue;
            voices[voice.Id] = (symbol, ParseColour(symbol.Colour ?? voice.Colour, SKColors.White));
        }

        var events = ImmutableArray.CreateBuilder<DrumEvent>();
        var moved = c.Vis.Layout.DrumRows ?? ImmutableDictionary<DrumHitId, int>.Empty;
        Func<double, SKColor?> wordColour = WordColours(c);
        double longest = 0;
        foreach (DrumHit hit in drums.Hits)
        {
            if (!voices.TryGetValue(hit.VoiceId, out var look) || hit.Velocity <= 0)
                continue;
            // A lifetime of 0 lives for good: it never ends, so every frame after the hit looks at it.
            double start = c.Tempo.SecondsAt(hit.At);
            double end = look.Symbol.LivesForever ? double.PositiveInfinity : c.Tempo.SecondsAtBeat(hit.At.Beats + look.Symbol.LifetimeBeats);
            events.Add(new DrumEvent(start, end, hit.At.Beats, hit.Id, hit.VoiceId, hit.Velocity, look.Symbol, look.Colour, moved.GetValueOrDefault(hit.Id),
                look.Symbol.WordColour ? wordColour(start) : null));
            longest = Math.Max(longest, end - start);
        }
        if (events.Count == 0)
            return null;
        events.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        float textSize = (float)Math.Max(1, StyleResolver.Style(c.Vis.Look.Typography, null).Size * c.Height);
        return new DrumTrack(events.ToImmutable(), longest, textSize, overlay.Loop);
    }

    /// <summary>
    /// The colour of the word being sung at a moment: the syllable that started most recently (on its chosen row), if
    /// it's still sounding or ended less than half a beat ago. Its rhyme colour when it's in a shown rhyme, else its
    /// text colour; null with no word.
    /// </summary>
    private static Func<double, SKColor?> WordColours(CompileContext c)
    {
        var rhyme = new Dictionary<int, SKColor>();
        foreach (RhymeBand band in c.Bands)
            rhyme.TryAdd(band.Run, band.Colour);
        var sung = c.Runs.Where(run => run.IsPrimary)
            .Select(run => (Timing: c.Timing[run.Timing], Colour: rhyme.TryGetValue(run.Index, out SKColor colour) ? colour : run.Fill))
            .OrderBy(s => s.Timing.Onset)
            .ToArray();
        return seconds =>
        {
            int lo = 0, hi = sung.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (sung[mid].Timing.Onset <= seconds + 0.02)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            if (found < 0)
                return null;
            SyllableTiming t = sung[found].Timing;
            double halfBeat = 30 / Math.Max(1, c.Tempo.BpmAt(c.Tempo.TickAt(t.Onset)));
            return seconds <= t.End + halfBeat ? sung[found].Colour : null;
        };
    }

    /// <summary>
    /// When each syllable (its copy on its chosen row) begins entering, in time order: what the beat ruler follows, so
    /// it moves to a row only as that row's first syllable comes in.
    /// </summary>
    private static ImmutableArray<RowEntry> RowEntries(CompileContext c) =>
        [.. c.Runs.Where(run => run.IsPrimary)
            .Select(run => new RowEntry(c.Timing[run.Timing].LeadInStart, run.Row))
            .OrderBy(entry => entry.Time).ThenBy(entry => entry.Row)];

    /// <summary>The beat ruler's strip on the canvas (along the bottom, inside its margins), its colours and typefaces.</summary>
    private RulerStyle RulerStyleOf(CompileContext c, BeatRulerSettings ruler)
    {
        float height = (float)Math.Max(4, ruler.Height * c.Height);
        float bottom = c.Height - (float)Math.Max(0, ruler.BottomMargin * c.Height);
        float side = (float)Math.Max(0, ruler.SideMargin * c.Height);
        var strip = new SKRect(side, bottom - height, Math.Max(side + 1, c.Width - side), bottom);
        FontFace face = fonts.Default;
        return new RulerStyle(
            strip,
            ParseColour(ruler.Background, new SKColor(0x0C, 0x0D, 0x10)),
            ParseColour(ruler.Border, new SKColor(0x22, 0x25, 0x2C)),
            ParseColour(ruler.BarLine, new SKColor(0x8A, 0x93, 0xA3)),
            ParseColour(ruler.BeatLine, new SKColor(0x7A, 0x82, 0x91)),
            ParseColour(ruler.OffbeatLine, new SKColor(0x4F, 0x56, 0x64)),
            ParseColour(ruler.BarLabel, new SKColor(0xE6, 0xE8, 0xEC)),
            ParseColour(ruler.BeatLabel, new SKColor(0x9A, 0xA3, 0xB2)),
            ParseColour(ruler.Stressed, new SKColor(0xE6, 0xE8, 0xEC)),
            ParseColour(ruler.Unstressed, new SKColor(0x6B, 0x72, 0x80)),
            ParseColour(ruler.Playhead, new SKColor(0xF5, 0x9E, 0x0B)),
            face.GetTypeface(500, 100),
            face.GetTypeface(650, 100),
            ruler.BarNumbers,
            ruler.Look,
            ruler.SyllableMarks,
            (float)Math.Max(1, StyleResolver.Style(c.Vis.Look.Typography, null).Size * c.Height));
    }

    /// <summary>
    /// Starts a new generation of the fit cache: the last compile's fits become <see cref="previousFits"/> (which
    /// <see cref="Fit"/> can still reuse), and only the fits this compile asks for are kept. So the cache holds what
    /// one scene needs and never grows without bound, yet moving one syllable only refits that syllable.
    /// </summary>
    private void BeginFitGeneration()
    {
        (previousFits, fitCache) = (fitCache, previousFits);
        fitCache.Clear();
    }

    // ------------------------------------------------------------------------------------------------------
    //  Step 1: words and timing
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every word that has at least one syllable with a note, keeping only those syllables, with the index of the
    /// phrase it came from (row choice keeps a phrase together). Sorted by where each word starts on the beat grid.
    /// </summary>
    private static List<PlacedWord> CollectPlacedWords(Song song)
    {
        var words = new List<PlacedWord>();
        for (int p = 0; p < song.Lyrics.Phrases.Length; p++)
        {
            foreach (Word word in song.Lyrics.Phrases[p].Words)
            {
                // Syllables the rhythm has no note for yet aren't shown.
                ImmutableArray<Syllable> placed = word.Syllables.IsDefault ? [] : [.. word.Syllables.Where(s => s.IsPlaced)];
                if (!placed.IsEmpty)
                    words.Add(new PlacedWord(word with { Syllables = placed }, p));
            }
        }
        words.Sort((a, b) => a.Word.Syllables[0].Onset.CompareTo(b.Word.Syllables[0].Onset));
        return words;
    }

    /// <summary>
    /// One <see cref="SyllableTiming"/> per syllable, in seconds: when its lead-in (its entrance) starts, when it's
    /// sung, and when it ends. Timing uses the sung time (the grid beat plus the slide), so text lights up with the
    /// voice; placement uses the grid beat, unless Show slide is on.
    /// </summary>
    private static void BuildTiming(CompileContext c, List<PlacedWord> words)
    {
        Tick defaultLeadIn = Tick.FromBeats(Math.Max(0, c.Display.DefaultLeadInBeats));
        foreach ((Word word, _) in words)
        {
            foreach (Syllable syllable in word.Syllables)
            {
                Tick leadIn = Tick.Max(Tick.Zero, syllable.LeadIn ?? defaultLeadIn);
                double onset = c.Tempo.SecondsAt(syllable.SungOnset);
                var timing = new SyllableTiming(
                    syllable.Id,
                    Math.Min(onset, c.Tempo.SecondsAt(syllable.SungOnset - leadIn)),
                    onset,
                    Math.Max(onset, c.Tempo.SecondsAt(syllable.End + syllable.Slide)));
                c.TimingIndex[syllable.Id] = c.Timing.Count;
                c.TimingById[syllable.Id] = timing;
                c.Timing.Add(timing);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------
    //  Step 2: sections
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts each word in the section that holds its first syllable. Words outside every section aren't shown, and
    /// are reported as a layout issue so they don't vanish silently.
    /// </summary>
    private static List<PlacedWord>[] AssignToSections(CompileContext c, List<PlacedWord> words, List<Section> sections)
    {
        var sectionWords = new List<PlacedWord>[sections.Count];
        for (int s = 0; s < sections.Count; s++)
            sectionWords[s] = [];

        int outside = 0;
        foreach (PlacedWord item in words)
        {
            Tick onset = item.Word.Syllables[0].Onset;
            int s = sections.FindIndex(section => onset >= section.Start && onset < section.End);
            if (s >= 0)
                sectionWords[s].Add(item);
            else
                outside++;
        }
        if (outside > 0)
            c.Issues.Add(new LayoutIssue(outside == 1 ? "1 word is outside every section, so it isn't shown." : $"{outside} words are outside every section, so they aren't shown."));
        return sectionWords;
    }

    // ------------------------------------------------------------------------------------------------------
    //  Step 4: rows and glyph runs from the placement
    // ------------------------------------------------------------------------------------------------------

    /// <summary>One display row per grid row, its baseline at the row's grid y × the row spacing.</summary>
    private static void BuildRows(CompileContext c, PlacementPlan plan)
    {
        foreach (GridRow row in plan.Rows)
            c.Rows.Add(new RowBuilder(row, (float)(row.Y * c.RowSpacing)));
    }

    /// <summary>
    /// One glyph run per placed syllable copy: at its grid x × the beat width, sized to its note's length (its
    /// "slot"), and fitted once per phase (entering, sung, resting) in whichever style that phase uses, so the renderer
    /// only has to pick a look each frame.
    /// </summary>
    private void BuildRuns(CompileContext c, PlacementPlan plan, List<PlacedWord> words, float beatWidth)
    {
        // Each syllable, and whether it ends its word (the last syllable gives up the gap between words).
        var syllables = new Dictionary<SyllableId, (Syllable Syllable, bool LastOfWord)>();
        foreach ((Word word, _) in words)
        {
            for (int i = 0; i < word.Syllables.Length; i++)
                syllables[word.Syllables[i].Id] = (word.Syllables[i], i == word.Syllables.Length - 1);
        }

        foreach (SyllablePlacement placement in plan.Syllables)
        {
            if (!syllables.TryGetValue(placement.Syllable, out var entry))
                continue;
            (Syllable syllable, bool lastOfWord) = entry;

            double slotBeats = Math.Max(0, syllable.Duration.Beats - (lastOfWord ? c.WordGap : 0));
            float slot = (float)(slotBeats * beatWidth);

            // One fitted look per phase. A look equal to the resting one is stored as null (nothing changes then).
            bool stressed = c.Stressed.Contains(syllable.Id);
            RunLook resting = FitLook(c, syllable, slot, stressed, lastOfWord, SyllablePhase.Post);
            RunLook entering = FitLook(c, syllable, slot, stressed, lastOfWord, SyllablePhase.Pre);
            RunLook sung = FitLook(c, syllable, slot, stressed, lastOfWord, SyllablePhase.Active);

            var run = new GlyphRun(
                c.Runs.Count, syllable.Id, placement.Word, c.TimingIndex[syllable.Id], placement.Row, placement.IsPrimary,
                (float)(placement.X * beatWidth), slot, resting.Text, resting.Fill,
                entering == resting ? null : entering, sung == resting ? null : sung, stressed,
                c.Display.SyllableOverrides.GetValueOrDefault(syllable.Id)?.Transition);
            c.Rows[placement.Row].Runs.Add(run.Index);
            c.Runs.Add(run);
        }
    }

    /// <summary>A syllable fitted to its slot in the style <see cref="StyleResolver"/> picks for it in one phase.</summary>
    private RunLook FitLook(CompileContext c, Syllable syllable, float slot, bool stressed, bool lastOfWord, SyllablePhase phase)
    {
        StyleLook look = c.LookOf(StyleResolver.Resolve(c.Display, syllable.Id, stressed, phase));
        return new RunLook(Fit(look.Face, syllable.Text, slot, look.Size, look.Style, lastOfWord), look.Fill);
    }

    // ------------------------------------------------------------------------------------------------------
    //  Step 5: rhyme bands
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A highlight rectangle behind every rhymed syllable whose rhyme group is visible, padded by the song-wide rhyme
    /// padding. Rectangles are in world x, and relative to the row's baseline (y = 0) in y, like the runs.
    /// </summary>
    private static void BuildRhymeBands(CompileContext c)
    {
        // Which rhyme group each syllable is in (the first one, if it's in several), and each group's style.
        var rhymeOf = new Dictionary<SyllableId, RhymeGroupId>();
        foreach (RhymeGroup group in c.Song.Rhymes.IsDefault ? [] : c.Song.Rhymes)
        {
            foreach (RhymeMember member in group.Members)
                rhymeOf.TryAdd(member.SyllableId, group.Id);
        }
        var rhymeStyles = new Dictionary<RhymeGroupId, RhymeStyle>();
        foreach (RhymeStyle rhymeStyle in c.Typography.RhymeStyles.IsDefault ? [] : c.Typography.RhymeStyles)
            rhymeStyles.TryAdd(rhymeStyle.Group, rhymeStyle);

        // The base style's descent: how far below the baseline "Descenders" bands reach.
        StyleLook baseLook = c.LookOf(null);
        float descent;
        using (var metricsFont = new SKFont(baseLook.Face.Typeface, baseLook.Size))
            descent = metricsFont.Metrics.Descent;
        float pad = (float)(Math.Max(0, c.Display.RhymePadding) * c.Height);

        foreach (RowBuilder row in c.Rows)
        {
            // The row's runs that have ink, are in a rhyme group, and whose group is shown.
            var rhymed = new List<(GlyphRun Run, RhymeGroupId Group, RhymeStyle Style)>();
            foreach (int r in row.Runs)
            {
                GlyphRun run = c.Runs[r];
                if (run.Text.InkBounds.IsEmpty || !rhymeOf.TryGetValue(run.Syllable, out RhymeGroupId group))
                    continue;
                if (rhymeStyles.TryGetValue(group, out RhymeStyle? rhymeStyle) && rhymeStyle.Visible)
                    rhymed.Add((run, group, rhymeStyle));
            }
            if (rhymed.Count == 0)
                continue;

            // Text and Descenders bands share one top per row (the tallest ink), so neighbouring highlights line up.
            float rowTop = rhymed.Min(item => item.Run.Text.InkBounds.Top);
            foreach ((GlyphRun run, RhymeGroupId group, RhymeStyle rhymeStyle) in rhymed)
            {
                SKRect ink = run.Text.InkBounds;
                (float top, float bottom) = rhymeStyle.Mode switch
                {
                    HighlightMode.Individual => (ink.Top, ink.Bottom), // hugs this syllable's own ink
                    HighlightMode.Descenders => (rowTop, descent),     // row top down to below the baseline
                    _ => (rowTop, 0f)                                  // Text: row top down to the baseline
                };
                var rect = new SKRect(run.X + ink.Left - pad, top - pad, run.X + ink.Right + pad, bottom + pad);
                row.Bands.Add(c.Bands.Count);
                c.Bands.Add(new RhymeBand(run.Index, group, rect, ParseColour(rhymeStyle.Colour, SKColors.White)));
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------
    //  Helpers
    // ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Fitted text for a syllable in a slot: from this compile's cache, else the last compile's, else fitted now. The
    /// slot width is rounded to a quarter pixel in the key, so tiny width changes reuse a fit.
    /// </summary>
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
    private static List<Section> ImplicitSection(List<PlacedWord> words, TempoMap tempo)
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

    // ------------------------------------------------------------------------------------------------------
    //  Working types
    // ------------------------------------------------------------------------------------------------------

    /// <summary>A style's resolved font, size in pixels and fill colour.</summary>
    private readonly record struct StyleLook(LyricStyle Style, FontFace Face, float Size, SKColor Fill);

    /// <summary>
    /// What one compile works with: the settings read from the project, and the scene being built (timing, rows, runs,
    /// bands, issues), which each step adds to.
    /// </summary>
    private sealed class CompileContext
    {
        private readonly FontLibrary fonts;
        private readonly Dictionary<StyleId, StyleLook> styleLooks = [];

        public CompileContext(Project project, FontLibrary fonts, Func<Project, IReadOnlySet<SyllableId>>? readStress)
        {
            this.fonts = fonts;
            Song = project.Song;
            Vis = project.Visualisation;
            Width = Math.Max(16, Vis.Layout.Canvas.Width);
            Height = Math.Max(16, Vis.Layout.Canvas.Height);
            Display = Vis.Look.LyricDisplay;
            Typography = Vis.Look.Typography;
            FontRefs = Typography.Fonts.IsDefault ? [] : Typography.Fonts;
            Tempo = Song.TempoMap;
            RowSpacing = (float)Math.Max(1, Display.RowSpacing * Height);
            WordGap = Math.Max(0, Display.WordGapBeats);
            // Stress is only needed for a stressed style, or for the beat ruler's tall syllable ticks.
            bool rulerShown = Vis.Layout.Placement.Standard.Ruler is { Visible: true, Height: > 0 };
            Stressed = (Display.StressedStyle is not null || rulerShown) && readStress is not null ? readStress(project) : new HashSet<SyllableId>();
        }

        // ----- Read from the project -----
        public Song Song { get; }
        public Visualisation Vis { get; }
        public float Width { get; }
        public float Height { get; }
        public LyricDisplay Display { get; }
        public Typography Typography { get; }
        public IReadOnlyList<FontRef> FontRefs { get; }
        public TempoMap Tempo { get; }
        /// <summary>The distance between rows' baselines, in pixels: one grid row.</summary>
        public float RowSpacing { get; }
        /// <summary>The gap left after each word, in beats.</summary>
        public double WordGap { get; }
        public IReadOnlySet<SyllableId> Stressed { get; }

        // ----- The scene being built -----
        public ImmutableArray<SyllableTiming>.Builder Timing { get; } = ImmutableArray.CreateBuilder<SyllableTiming>();
        /// <summary>Where each syllable's timing is in <see cref="Timing"/>.</summary>
        public Dictionary<SyllableId, int> TimingIndex { get; } = [];
        /// <summary>Each syllable's timing, for the placement regime.</summary>
        public Dictionary<SyllableId, SyllableTiming> TimingById { get; } = [];
        public List<RowBuilder> Rows { get; } = [];
        public ImmutableArray<GlyphRun>.Builder Runs { get; } = ImmutableArray.CreateBuilder<GlyphRun>();
        public ImmutableArray<RhymeBand>.Builder Bands { get; } = ImmutableArray.CreateBuilder<RhymeBand>();
        public ImmutableArray<LayoutIssue>.Builder Issues { get; } = ImmutableArray.CreateBuilder<LayoutIssue>();

        /// <summary>A style's font, size and colour (null: the base style), worked out once per style per compile.</summary>
        public StyleLook LookOf(StyleId? id)
        {
            LyricStyle chosen = StyleResolver.Style(Typography, id);
            if (!styleLooks.TryGetValue(chosen.Id, out StyleLook look))
            {
                look = new StyleLook(chosen, fonts.Resolve(chosen.Font, FontRefs), (float)Math.Max(1, chosen.Size * Height), ParseColour(chosen.Fill, SKColors.White));
                styleLooks[chosen.Id] = look;
            }
            return look;
        }
    }

    /// <summary>A row while it's being built: the grid row it shows, and the runs and bands on it.</summary>
    private sealed class RowBuilder(GridRow row, float baselineY)
    {
        public List<int> Runs { get; } = [];
        public List<int> Bands { get; } = [];

        public CompiledRow Build() => new(
            row.Index, row.Section, row.IndexInSection, baselineY, row.ActiveFrom, row.HiddenFrom, [.. Runs], [.. Bands], row.StartBeat, row.StartX, row.Width);
    }
}
