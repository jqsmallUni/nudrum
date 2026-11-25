using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>
/// Keeps everything placed in ticks (verses, syllables, drum hits, keyframes) pointing at the right music when the
/// beat grid changes. Beats are numbered straight through the beat sections, so inserting, resizing or deleting one
/// renumbers every beat after it; this moves the ticks to match.
/// <list type="bullet">
/// <item>Inside a beat section that is unchanged by the edit, a position keeps its audio time: it stays on the same
/// beat of that section, wherever the section's beat numbers now start.</item>
/// <item>Inside the section that was edited (same index, same number of sections), it keeps its beat within the
/// section, so it follows the grid as it is re-timed.</item>
/// <item>Anywhere else (before the first section, after the last, or in sections that were merged, split or deleted),
/// it keeps its audio time.</item>
/// </list>
/// </summary>
public static class TempoRemap
{
    public const ChangeScope Scope = ChangeScope.TempoMap | ChangeScope.Sections | ChangeScope.Lyrics | ChangeScope.Drums | ChangeScope.Layout;

    /// <summary>The project with <paramref name="after"/> as its grid and every tick moved to match.</summary>
    public static Project Apply(Project project, TempoMap after)
    {
        TempoMap before = project.Song.TempoMap;
        Func<Tick, Tick> map = Mapper(before, after);
        Song song = project.Song;

        ImmutableArray<Section> sections = song.Sections.IsDefault ? [] : song.Sections.Select(s =>
        {
            Tick start = map(s.Start), end = map(s.End);
            return s with { Start = start, End = Tick.Max(end, start + new Tick(1)) };
        }).OrderBy(s => s.Start).ToImmutableArray();

        Lyrics lyrics = song.Lyrics with
        {
            Phrases = [.. song.Lyrics.Phrases.Select(phrase => phrase with
            {
                Words = [.. phrase.Words.Select(word => word with
                {
                    Syllables = [.. word.Syllables.Select(syllable =>
                    {
                        Tick onset = map(syllable.Onset), end = map(syllable.End);
                        return syllable with { Onset = onset, Duration = Tick.Max(Tick.Zero, end - onset) };
                    })]
                })]
            })]
        };

        Drums drums = song.Drums with { Hits = [.. song.Drums.Hits.Select(hit => hit with { At = map(hit.At) })] };

        ImmutableArray<RhythmNote> rhythm = song.Rhythm.IsDefault ? [] : [.. song.Rhythm.Select(note =>
        {
            Tick start = map(note.Start), end = map(note.End);
            return note with { Start = start, Length = Tick.Max(new Tick(1), end - start) };
        })];

        RulerSettings ruler = project.Visualisation.Layout.Ruler;
        ruler = ruler with
        {
            ScreenWidth = Remap(ruler.ScreenWidth, map),
            LoopWidth = Remap(ruler.LoopWidth, map),
            Placement = Remap(ruler.Placement, map),
            VerticalPosition = Remap(ruler.VerticalPosition, map)
        };

        return project with
        {
            Song = song with { TempoMap = after, Sections = sections, Lyrics = lyrics, Drums = drums, Rhythm = rhythm },
            Visualisation = project.Visualisation with { Layout = project.Visualisation.Layout with { Ruler = ruler } }
        };
    }

    /// <summary>Where a tick on the <paramref name="before"/> grid belongs on the <paramref name="after"/> grid.</summary>
    public static Func<Tick, Tick> Mapper(TempoMap before, TempoMap after)
    {
        if (!before.HasGrid || !after.HasGrid)
            return tick => KeepSeconds(before, after, tick);

        long[] beforeStarts = StartTicks(before), afterStarts = StartTicks(after);
        bool sameShape = before.Sections.Length == after.Sections.Length;

        return tick =>
        {
            int i = before.SectionIndexAtBeat(tick.Beats);
            long offset = tick.Value - beforeStarts[i];
            if (offset < 0 || offset > (long)before.Sections[i].Beats * Tick.PerBeat)
                return KeepSeconds(before, after, tick);

            int j = i < after.Sections.Length && after.Sections[i] == before.Sections[i]
                ? i
                : after.Sections.IndexOf(before.Sections[i]);
            if (j < 0 && sameShape)
                j = i; // the edited section: follow its grid
            return j >= 0 ? new Tick(afterStarts[j] + offset) : KeepSeconds(before, after, tick);
        };
    }

    private static Tick KeepSeconds(TempoMap before, TempoMap after, Tick tick) => after.TickAt(before.SecondsAt(tick));

    private static long[] StartTicks(TempoMap map)
    {
        var starts = new long[map.Sections.Length];
        long beat = 0;
        for (int i = 0; i < starts.Length; i++)
        {
            starts[i] = beat * Tick.PerBeat;
            beat += map.Sections[i].Beats;
        }
        return starts;
    }

    private static ParamTrack<T> Remap<T>(ParamTrack<T> track, Func<Tick, Tick> map) =>
        track.Keys.IsDefaultOrEmpty
            ? track
            : track with { Keys = [.. track.Keys.Select(key => key with { At = key.At == Tick.Zero ? Tick.Zero : map(key.At) }).OrderBy(key => key.At)] };
}
