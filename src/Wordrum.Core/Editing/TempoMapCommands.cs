using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>
/// Beat grid edits (see <see cref="TempoMap"/>). Every command checks the result with <see cref="TempoMap.FindProblem"/>
/// and changes nothing if it's invalid (for example, sections would overlap). Use <see cref="Check"/> first to tell the
/// user why.
/// </summary>
public static class TempoMapCommands
{
    public const int DefaultNewSectionBars = 8;

    /// <summary>Why applying <paramref name="change"/> to <paramref name="map"/> would be rejected, or null if it's fine.</summary>
    public static string? Check(TempoMap map, Func<TempoMap, TempoMap> change) => change(map).FindProblem();

    /// <summary>One beat section at <paramref name="bpm"/> from <paramref name="downbeatSeconds"/> to the end of the audio, keeping the time signature.</summary>
    public static IEditCommand Generate(double bpm, double downbeatSeconds, double durationSeconds) => Edit("Generate beat grid", map =>
    {
        BeatSection? first = map.HasGrid ? map.Sections[0] : null;
        int numerator = first?.Numerator ?? TempoMap.DefaultNumerator;
        bpm = Math.Clamp(bpm, TempoMap.MinimumBpm, TempoMap.MaximumBpm);
        int bars = TempoMap.BarsToCover(downbeatSeconds, bpm, numerator, durationSeconds);
        return new TempoMap { Sections = [BeatSection.FromBpm(downbeatSeconds, bpm, numerator, first?.Denominator ?? TempoMap.DefaultDenominator, bars)] };
    });

    /// <summary>Changes one beat section (tempo, downbeat, time signature, bars).</summary>
    public static IEditCommand UpdateSection(int index, Func<BeatSection, BeatSection> update, string name = "Edit beat section") =>
        Edit(name, map => index >= 0 && index < map.Sections.Length ? map.WithSection(index, update(map.Sections[index])) : map);

    /// <summary>Adds a section whose downbeat is where the last one ends, with the same tempo and time signature.</summary>
    public static IEditCommand AddSection(int bars = DefaultNewSectionBars) => Edit("Add beat section", map =>
    {
        if (!map.HasGrid)
            return TempoMap.Constant(TempoMap.DefaultBpm, 0, bars);
        BeatSection last = map.Sections[^1];
        return map with { Sections = map.Sections.Add(last with { DownbeatSeconds = last.EndSeconds, Bars = bars, Source = Source.Manual }) };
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

    private static IEditCommand Edit(string name, Func<TempoMap, TempoMap> change) => new EditCommand(name, ChangeScope.TempoMap, project =>
    {
        TempoMap before = project.Song.TempoMap;
        TempoMap after = change(before);
        if (ReferenceEquals(before, after) || after == before || after.FindProblem() is not null || SameSections(before, after))
            return project;
        return project with { Song = project.Song with { TempoMap = after } };
    });

    // Records with immutable arrays compare arrays by reference, so compare the sections themselves.
    private static bool SameSections(TempoMap a, TempoMap b) =>
        a.Sections.Length == b.Sections.Length && a.Sections.SequenceEqual(b.Sections);
}
