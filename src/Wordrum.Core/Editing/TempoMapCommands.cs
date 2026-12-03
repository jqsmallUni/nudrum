using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>
/// Beat grid edits (see <see cref="TempoMap"/>). Every command checks the result with <see cref="TempoMap.FindProblem"/>
/// and changes nothing if it's invalid (for example, sections would overlap). Use <see cref="Check"/> first to tell the
/// user why. Every edit also moves the project's ticks with <see cref="TempoRemap"/>, so verses and lyrics in other
/// beat sections keep their audio times when the bars are renumbered.
/// </summary>
public static class TempoMapCommands
{
    public const int DefaultNewSectionBars = 8;

    /// <summary>Why applying <paramref name="change"/> to <paramref name="map"/> would be rejected, or null if it's fine.</summary>
    public static string? Check(TempoMap map, Func<TempoMap, TempoMap> change) => change(map).FindProblem();

    /// <summary>
    /// One beat section at <paramref name="bpm"/> from <paramref name="downbeatSeconds"/> to the end of the audio, keeping
    /// the time signature. A placeholder grid is <see cref="Source.Auto"/>, so beat detection may replace it.
    /// </summary>
    public static IEditCommand Generate(double bpm, double downbeatSeconds, double durationSeconds, Source source = Source.Manual) => Edit("Generate beat grid", map =>
    {
        BeatSection? first = map.HasGrid ? map.Sections[0] : null;
        int numerator = first?.Numerator ?? TempoMap.DefaultNumerator;
        bpm = Math.Clamp(bpm, TempoMap.MinimumBpm, TempoMap.MaximumBpm);
        int bars = TempoMap.BarsToCover(downbeatSeconds, bpm, numerator, durationSeconds);
        return new TempoMap { Sections = [BeatSection.FromBpm(downbeatSeconds, bpm, numerator, first?.Denominator ?? TempoMap.DefaultDenominator, bars) with { Source = source }] };
    });

    /// <summary>
    /// Applies a detected grid (Docs/PLAN.md §7): every automatic section is replaced by <paramref name="detected"/>, and
    /// manual sections stay as they are, with detected sections cut back in whole bars so they don't overlap them. With
    /// <paramref name="keepManual"/> false the detected grid replaces everything.
    /// </summary>
    public static IEditCommand ApplyDetected(IReadOnlyList<BeatSection> detected, bool keepManual = true, string name = "Detect beats") => Edit(name, map =>
    {
        if (detected.Count == 0)
            return map;
        List<BeatSection> manual = keepManual ? map.Sections.Where(s => s.Source == Source.Manual).ToList() : [];
        var sections = new List<BeatSection>(manual);
        foreach (BeatSection section in detected)
            sections.AddRange(OutsideOf(section with { Source = Source.Auto }, manual));
        sections.Sort((a, b) => a.DownbeatSeconds.CompareTo(b.DownbeatSeconds));
        return sections.Count == 0 ? map : new TempoMap { Sections = [.. sections] };
    });

    /// <summary>The whole bars of <paramref name="section"/> that don't overlap any of <paramref name="others"/>.</summary>
    internal static List<BeatSection> OutsideOf(BeatSection section, IReadOnlyList<BeatSection> others)
    {
        const double epsilon = 1e-6;
        var pieces = new List<BeatSection> { section };
        foreach (BeatSection other in others)
        {
            var next = new List<BeatSection>();
            foreach (BeatSection piece in pieces)
            {
                if (piece.EndSeconds <= other.DownbeatSeconds + epsilon || piece.DownbeatSeconds >= other.EndSeconds - epsilon)
                {
                    next.Add(piece);
                    continue;
                }
                double bar = piece.Numerator * piece.BeatSeconds;
                int barsBefore = (int)Math.Floor((other.DownbeatSeconds - piece.DownbeatSeconds) / bar + epsilon);
                if (barsBefore >= 1)
                    next.Add(piece with { Bars = barsBefore });
                int firstBarAfter = (int)Math.Ceiling((other.EndSeconds - piece.DownbeatSeconds) / bar - epsilon);
                if (firstBarAfter < piece.Bars)
                    next.Add(piece with { DownbeatSeconds = piece.DownbeatSeconds + firstBarAfter * bar, Bars = piece.Bars - firstBarAfter });
            }
            pieces = next;
        }
        return pieces;
    }

    /// <summary>Changes one beat section (tempo, downbeat, time signature, bars). An edited section becomes manual, so detection keeps it.</summary>
    public static IEditCommand UpdateSection(int index, Func<BeatSection, BeatSection> update, string name = "Edit beat section") =>
        Edit(name, map =>
        {
            if (index < 0 || index >= map.Sections.Length)
                return map;
            BeatSection before = map.Sections[index], after = update(before);
            return after == before ? map : map.WithSection(index, after with { Source = Source.Manual });
        });

    /// <summary>Adds a section whose downbeat is where the last one ends, with the same tempo and time signature.</summary>
    public static IEditCommand AddSection(int bars = DefaultNewSectionBars) => Edit("Add beat section", map =>
    {
        if (!map.HasGrid)
            return TempoMap.Constant(TempoMap.DefaultBpm, 0, bars);
        BeatSection last = map.Sections[^1];
        return map with { Sections = map.Sections.Add(last with { DownbeatSeconds = last.EndSeconds, Bars = bars, Source = Source.Manual }) };
    });

    /// <summary>
    /// Inserts a section ending at section <paramref name="index"/>'s downbeat, with its tempo and time signature.
    /// It gets <paramref name="bars"/> bars, or fewer when the previous section (or 0 s) leaves less room; nothing
    /// happens when not even one bar fits.
    /// </summary>
    public static IEditCommand InsertSectionBefore(int index, int bars = DefaultNewSectionBars) => Edit("Insert beat section", map =>
    {
        if (index < 0 || index >= map.Sections.Length)
            return map;
        BeatSection next = map.Sections[index];
        double barSeconds = next.Numerator * next.BeatSeconds;
        double earliest = index > 0 ? map.Sections[index - 1].EndSeconds : 0;
        int fit = Math.Min(bars, (int)Math.Floor((next.DownbeatSeconds - earliest) / barSeconds + 1e-6));
        if (fit < 1)
            return map;
        var inserted = next with { DownbeatSeconds = next.DownbeatSeconds - fit * barSeconds, Bars = fit, Source = Source.Manual };
        return map with { Sections = map.Sections.Insert(index, inserted) };
    });

    /// <summary>
    /// Adds a section whose downbeat is at <paramref name="seconds"/>, which must be outside every section: before the
    /// first, in a gap, or after the last. It copies the tempo and time signature of the next section (or the last one)
    /// and gets <paramref name="bars"/> bars, or as many as fit before the next section.
    /// </summary>
    public static IEditCommand AddSectionAt(double seconds, int bars = DefaultNewSectionBars) => Edit("Add beat section", map =>
    {
        if (!map.HasGrid)
            return TempoMap.Constant(TempoMap.DefaultBpm, Math.Max(0, seconds), bars);
        if (map.SectionIndexAtSeconds(seconds) >= 0)
            return map;

        int index = 0;
        while (index < map.Sections.Length && map.Sections[index].DownbeatSeconds <= seconds)
            index++;
        BeatSection template = index < map.Sections.Length ? map.Sections[index] : map.Sections[^1];
        double barSeconds = template.Numerator * template.BeatSeconds;
        int fit = index < map.Sections.Length
            ? Math.Min(bars, (int)Math.Floor((map.Sections[index].DownbeatSeconds - seconds) / barSeconds + 1e-6))
            : bars;
        if (fit < 1)
            return map;
        var added = template with { DownbeatSeconds = seconds, Bars = fit, Source = Source.Manual };
        return map with { Sections = map.Sections.Insert(index, added) };
    });

    /// <summary>Removes a beat section. The last remaining one can't be removed.</summary>
    public static IEditCommand RemoveSection(int index) => Edit("Delete beat section", map =>
        map.Sections.Length > 1 && index >= 0 && index < map.Sections.Length ? map with { Sections = map.Sections.RemoveAt(index) } : map);

    /// <summary>
    /// Splits the section holding <paramref name="beat"/> into two at that beat, which must start a bar. Nothing moves:
    /// the new section starts exactly where its bars already were, so it can then be given its own tempo or time signature.
    /// </summary>
    public static IEditCommand SplitSectionAt(int beat) => Edit("Start a new beat section", map =>
    {
        if (!map.HasGrid || beat <= 0 || beat >= map.TotalBeats)
            return map;
        int i = map.SectionIndexAtBeat(beat);
        BeatSection s = map.Sections[i];
        int offset = beat - map.StartBeat(i);
        if (offset == 0 || offset % s.Numerator != 0)
            return map;

        int barsBefore = offset / s.Numerator;
        BeatSection before = s with { Bars = barsBefore };
        BeatSection after = s with { DownbeatSeconds = s.DownbeatSeconds + offset * s.BeatSeconds, Bars = s.Bars - barsBefore };
        return map with { Sections = map.Sections.SetItem(i, before).Insert(i + 1, after) };
    });

    /// <summary>Merges section <paramref name="index"/> into the one before it, which takes over its bars at its own tempo.</summary>
    public static IEditCommand MergeWithPrevious(int index) => Edit("Merge beat sections", map =>
    {
        if (index <= 0 || index >= map.Sections.Length)
            return map;
        BeatSection previous = map.Sections[index - 1], current = map.Sections[index];
        int extraBars = Math.Max(1, (int)Math.Round(current.Beats / (double)previous.Numerator));
        return map with { Sections = map.Sections.SetItem(index - 1, previous with { Bars = previous.Bars + extraBars }).RemoveAt(index) };
    });

    /// <summary>Moves one beat; see <see cref="TempoMap.WithBeatAt"/>.</summary>
    public static IEditCommand MoveBeat(int beat, double seconds) => Edit("Move beat", map => map.WithBeatAt(beat, seconds));

    private static IEditCommand Edit(string name, Func<TempoMap, TempoMap> change) => new EditCommand(name, TempoRemap.Scope, project =>
    {
        TempoMap before = project.Song.TempoMap;
        TempoMap after = change(before);
        if (ReferenceEquals(before, after) || after == before || after.FindProblem() is not null || SameSections(before, after))
            return project;
        return TempoRemap.Apply(project, after);
    });

    // Records with immutable arrays compare arrays by reference, so compare the sections themselves.
    private static bool SameSections(TempoMap a, TempoMap b) =>
        a.Sections.Length == b.Sections.Length && a.Sections.SequenceEqual(b.Sections);
}
