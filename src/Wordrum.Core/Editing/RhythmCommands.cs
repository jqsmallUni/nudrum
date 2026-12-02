using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>
/// The Transcriber-style rhythm editor's edits. Notes are addressed by their index in <see cref="Song.Rhythm"/>
/// (time order). Every edit ends by pouring the syllables into the sung notes, so the lyrics always follow the rhythm.
/// </summary>
public static class RhythmCommands
{
    public const ChangeScope Scope = ChangeScope.Lyrics;

    /// <summary>
    /// Fills the lyrics' syllables, in order, into the sung notes, in order: each takes its note's start, length and
    /// slide. Syllables past the last sung note are left unplaced (zero length) until the rhythm has room for them.
    /// With no rhythm, the syllables keep their own timing.
    /// </summary>
    public static Project Pour(Project project)
    {
        ImmutableArray<RhythmNote> rhythm = Effective(project);
        if (rhythm.IsDefaultOrEmpty)
            return project;
        // Keep what the lyrics were poured into, so poured syllables are never mistaken for timing without a rhythm.
        if (project.Song.Rhythm.IsDefaultOrEmpty)
            project = project with { Song = project.Song with { Rhythm = rhythm } };

        RhythmNote[] sung = [.. rhythm.Where(n => !n.IsRest)];
        Tick after = rhythm[^1].End;
        int k = 0;
        Lyrics lyrics = project.Song.Lyrics;
        var phrases = lyrics.Phrases.Select(phrase => phrase with
        {
            Words = [.. phrase.Words.Select(word => word with
            {
                Syllables = [.. word.Syllables.Select(syllable =>
                {
                    RhythmNote? note = k < sung.Length ? sung[k] : null;
                    k++;
                    return note is null
                        ? syllable with { Onset = after, Duration = Tick.Zero, Slide = Tick.Zero }
                        : syllable with { Onset = note.Start, Duration = note.Length, Slide = note.Slide };
                })]
            })]
        }).ToImmutableArray();
        return project with { Song = project.Song with { Lyrics = lyrics with { Phrases = phrases } } };
    }

    /// <summary>
    /// The rhythm as the editor and the lyrics see it: the stored notes, plus by default one note per bar for every bar of
    /// a verse (or, with no verses, of the beat grid) that has no notes yet. The defaults are sung notes, so lyrics pour
    /// straight into new verses; for lyrics timed without a rhythm (older imports) they are rests, so that timing stays.
    /// The defaults are stored once lyrics are poured into them.
    /// </summary>
    public static ImmutableArray<RhythmNote> Effective(Project project)
    {
        Song song = project.Song;
        ImmutableArray<RhythmNote> stored = song.Rhythm.IsDefault ? [] : song.Rhythm;
        bool fromTiming = stored.IsEmpty && song.Lyrics.AllSyllables().Any(s => s.IsPlaced);
        List<RhythmNote> notes = [.. fromTiming ? FromSyllables(song.Lyrics) : stored];

        TempoMap map = song.TempoMap;
        if (!map.HasGrid)
            return [.. notes];
        IEnumerable<(Tick Start, Tick End)> ranges = song.Sections.IsDefaultOrEmpty
            ? [(Tick.Zero, Tick.FromBeats(map.TotalBeats))]
            : song.Sections.Select(s => (s.Start, s.End));

        bool added = false;
        foreach ((Tick from, Tick to) in ranges)
        {
            if (to <= from)
                continue;
            int firstBar = map.BarAt(from).Bar, lastBar = map.BarAt(to - new Tick(1)).Bar;
            for (int bar = firstBar; bar <= lastBar; bar++)
            {
                Tick start = Tick.Max(Tick.FromBeats(map.FirstBeatOfBar(bar)), from);
                Tick end = Tick.Min(Tick.FromBeats(map.FirstBeatOfBar(bar + 1)), to);
                if (end <= start || notes.Any(n => n.Start < end && n.End > start))
                    continue;
                notes.Add(new RhythmNote(start, end - start, IsRest: fromTiming));
                added = true;
            }
        }
        return added ? [.. notes.OrderBy(n => n.Start)] : [.. notes];
    }

    /// <summary>A rhythm matching the syllables' current timing: one sung note per syllable, rests in the gaps.</summary>
    public static ImmutableArray<RhythmNote> FromSyllables(Lyrics lyrics)
    {
        var notes = ImmutableArray.CreateBuilder<RhythmNote>();
        Tick end = Tick.Zero;
        bool first = true;
        foreach (Syllable s in lyrics.AllSyllables().Where(s => s.IsPlaced).OrderBy(s => s.Onset))
        {
            if (!first && s.Onset > end)
                notes.Add(new RhythmNote(end, s.Onset - end, IsRest: true));
            Tick start = first ? s.Onset : Tick.Max(s.Onset, end);
            notes.Add(new RhythmNote(start, Tick.Max(new Tick(1), s.End - start), Slide: s.Slide));
            end = start + Tick.Max(new Tick(1), s.End - start);
            first = false;
        }
        return notes.ToImmutable();
    }

    /// <summary>
    /// Replaces notes <paramref name="first"/>..<paramref name="last"/> with <paramref name="parts"/> equal sung
    /// notes spanning the same time: 2–9 subdivides (triplets and quintuplets included), 1 merges. The first new note
    /// keeps the first old note's slide.
    /// </summary>
    public static IEditCommand Subdivide(int first, int last, int parts) => Edit(
        parts == 1 ? "Merge notes" : $"Split into {parts}",
        rhythm =>
        {
            if (parts < 1 || !Valid(rhythm, first, last))
                return rhythm;
            Tick start = rhythm[first].Start, end = rhythm[last].End;
            long span = (end - start).Value;
            if (span < parts)
                return rhythm;
            var replacement = new List<RhythmNote>(parts);
            for (int i = 0; i < parts; i++)
            {
                Tick from = start + new Tick(span * i / parts), to = start + new Tick(span * (i + 1) / parts);
                replacement.Add(new RhythmNote(from, to - from, Slide: i == 0 ? rhythm[first].Slide : Tick.Zero, IsFixed: i == 0 && rhythm[first].IsFixed, IsDoubtful: i == 0 && rhythm[first].IsDoubtful));
            }
            return rhythm.RemoveRange(first, last - first + 1).InsertRange(first, replacement);
        });

    /// <summary>Turns the notes into rests, or back into sung notes when they all are rests already.</summary>
    public static IEditCommand ToggleRest(int first, int last) => Edit("Toggle rest", rhythm =>
    {
        if (!Valid(rhythm, first, last))
            return rhythm;
        bool makeRest = !Enumerable.Range(first, last - first + 1).All(i => rhythm[i].IsRest);
        return Update(rhythm, first, last, (_, n) => n with { IsRest = makeRest, Slide = makeRest ? Tick.Zero : n.Slide, IsFixed = !makeRest && n.IsFixed, IsDoubtful = !makeRest && n.IsDoubtful });
    });

    // Edits that set when a note is sung mark it fixed (RhythmNote.IsFixed), so aligning again keeps it.

    /// <summary>Moves the notes' slide by <paramref name="delta"/> ticks.</summary>
    public static IEditCommand NudgeSlide(int first, int last, Tick delta) => Edit("Nudge timing", rhythm =>
        Valid(rhythm, first, last) ? Update(rhythm, first, last, (_, n) => n.IsRest ? n : n with { Slide = n.Slide + delta, IsFixed = true, IsDoubtful = false }) : rhythm);

    public static IEditCommand SetSlide(int first, int last, Tick slide) => Edit(slide == Tick.Zero ? "Reset timing" : "Set timing", rhythm =>
        Valid(rhythm, first, last) ? Update(rhythm, first, last, (_, n) => n.IsRest ? n : n with { Slide = slide, IsFixed = true, IsDoubtful = false }) : rhythm);

    /// <summary>
    /// Fixes the sung notes (aligning again keeps them, Docs/PLAN.md §7), or unfixes them when they all are fixed already.
    /// </summary>
    public static IEditCommand ToggleFixed(int first, int last) => Edit("Toggle fixed timing", rhythm =>
    {
        if (!Valid(rhythm, first, last))
            return rhythm;
        var sung = Enumerable.Range(first, last - first + 1).Where(i => !rhythm[i].IsRest).ToList();
        bool fix = !sung.All(i => rhythm[i].IsFixed);
        return Update(rhythm, first, last, (_, n) => n.IsRest ? n : n with { IsFixed = fix, IsDoubtful = n.IsDoubtful && !fix });
    });

    /// <summary>Slides in between change linearly (by position) from the first selected note's slide to the last's.</summary>
    public static IEditCommand InterpolateSlide(int first, int last) => Edit("Interpolate timing", rhythm =>
    {
        if (!Valid(rhythm, first, last) || last - first < 2)
            return rhythm;
        RhythmNote a = rhythm[first], b = rhythm[last];
        double span = (b.Start - a.Start).Value;
        return Update(rhythm, first, last, (_, n) =>
        {
            if (n.IsRest || span <= 0)
                return n;
            double t = (n.Start - a.Start).Value / span;
            return n with { Slide = new Tick((long)Math.Round(a.Slide.Value + (b.Slide - a.Slide).Value * t)), IsFixed = true, IsDoubtful = false };
        });
    });

    /// <summary>Each selected note takes the slide of the sung note before the selection.</summary>
    public static IEditCommand CopySlideFromPrevious(int first, int last) => Edit("Copy timing", rhythm =>
    {
        if (!Valid(rhythm, first, last))
            return rhythm;
        int source = first - 1;
        while (source >= 0 && rhythm[source].IsRest)
            source--;
        return source < 0 ? rhythm : Update(rhythm, first, last, (_, n) => n.IsRest ? n : n with { Slide = rhythm[source].Slide, IsFixed = true, IsDoubtful = false });
    });

    /// <summary>The shortest a note can be made by dragging its edge: a 32nd of a beat.</summary>
    public static readonly Tick MinimumLength = new(Tick.PerBeat / 32);

    /// <summary>
    /// Moves the start (or end) of note <paramref name="note"/> to <paramref name="to"/>. The neighbouring note that
    /// touches that edge moves with it, so nothing overlaps and no gap opens; neither note gets shorter than
    /// <see cref="MinimumLength"/>.
    /// </summary>
    public static IEditCommand MoveNoteEdge(int note, bool start, Tick to) => Edit(start ? "Move note start" : "Move note end", rhythm =>
    {
        if (!Valid(rhythm, note, note))
            return rhythm;
        RhythmNote self = rhythm[note];
        var builder = rhythm.ToBuilder();
        if (start)
        {
            int before = note - 1;
            bool touching = before >= 0 && rhythm[before].End == self.Start;
            Tick lowest = touching ? rhythm[before].Start + MinimumLength : before >= 0 ? rhythm[before].End : Tick.Zero;
            to = Tick.Max(lowest, Tick.Min(to, self.End - MinimumLength));
            builder[note] = self with { Start = to, Length = self.End - to, IsFixed = !self.IsRest, IsDoubtful = false };
            if (touching)
                builder[before] = rhythm[before] with { Length = to - rhythm[before].Start };
        }
        else
        {
            int after = note + 1;
            bool touching = after < rhythm.Length && rhythm[after].Start == self.End;
            Tick highest = touching ? rhythm[after].End - MinimumLength : after < rhythm.Length ? rhythm[after].Start : new Tick(long.MaxValue / 4);
            to = Tick.Min(highest, Tick.Max(to, self.Start + MinimumLength));
            builder[note] = self with { Length = to - self.Start };
            if (touching)
                builder[after] = rhythm[after] with { Start = to, Length = rhythm[after].End - to, IsFixed = !rhythm[after].IsRest, IsDoubtful = false };
        }
        return builder.ToImmutable();
    });

    /// <summary>
    /// The note a syllable is poured into: syllables fill the sung notes in order, so the k-th syllable (of all of them,
    /// in lyric order) is in the k-th sung note. Null for a syllable with no note yet.
    /// </summary>
    public static int? NoteOf(Project project, SyllableId syllable)
    {
        int k = 0;
        bool found = false;
        foreach (Syllable s in project.Song.Lyrics.AllSyllables())
        {
            if (s.Id == syllable)
            {
                found = true;
                break;
            }
            k++;
        }
        if (!found)
            return null;
        ImmutableArray<RhythmNote> rhythm = Effective(project);
        for (int i = 0; i < rhythm.Length; i++)
        {
            if (rhythm[i].IsRest)
                continue;
            if (k-- == 0)
                return i;
        }
        return null;
    }

    /// <summary>
    /// The syllables poured into the sung notes that start in [<paramref name="from"/>, <paramref name="to"/>), in sung
    /// order: the ones a verse holds now.
    /// </summary>
    public static IReadOnlyList<Syllable> SyllablesIn(Project project, Tick from, Tick to)
    {
        ImmutableArray<RhythmNote> rhythm = Effective(project);
        int before = rhythm.Count(n => !n.IsRest && n.Start < from);
        int inside = rhythm.Count(n => !n.IsRest && n.Start >= from && n.Start < to);
        return [.. project.Song.Lyrics.AllSyllables().Skip(before).Take(inside)];
    }

    /// <summary>The grids alignment writes onto: sixteenths and sixteenth triplets.</summary>
    private static readonly long[] AlignmentGrids = [Tick.PerBeat / 4, Tick.PerBeat / 6];

    /// <summary>
    /// Rewrites the notes of [<paramref name="from"/>, <paramref name="to"/>) from the times the syllables there are
    /// sung (Docs/PLAN.md §7: syllable alignment), one time per syllable from the verse's first, null where none
    /// was found (spread evenly between its neighbours). Each syllable's note starts on the nearest sixteenth or
    /// sixteenth triplet and its slide holds the rest, so it's sung exactly at the found time. A note lasts until the
    /// next one starts, at most a beat; longer gaps become rests. The verse gets one sung note per time: with as many
    /// times as it has syllables now, later verses' syllables stay where they are; with more or fewer, the verse takes
    /// that many syllables and the ones after it move along (for verses whose rhythm isn't written yet).
    /// <paramref name="keep"/> (one per time, or null) gives the notes the user fixed: those come back exactly as they
    /// were (start, timing, and length when there's room), still fixed. <paramref name="doubtful"/> (one per time, or
    /// null) marks the notes the aligner wasn't sure of.
    /// </summary>
    public static IEditCommand AlignVerse(Tick from, Tick to, IReadOnlyList<double?> sungSeconds, string name = "Align to vocal",
        IReadOnlyList<RhythmNote?>? keep = null, IReadOnlyList<bool>? doubtful = null) => Edit(name, (rhythm, project) =>
    {
        int count = sungSeconds.Count;
        if (count == 0 || to <= from || (to - from).Value < count * MinimumLength.Value)
            return rhythm;
        TempoMap map = project.Song.TempoMap;
        RhythmNote? Kept(int i) => keep is not null && i < keep.Count ? keep[i] : null;
        double?[] given = [.. sungSeconds.Select((t, i) => Kept(i) is { } k ? map.SecondsAt(k.Start + k.Slide) : t)];
        double[] seconds = FillGaps(given, map.SecondsAt(from), map.SecondsAt(to));

        var starts = new long[count];
        var slides = new long[count];
        long previous = long.MinValue;
        long minimum = MinimumLength.Value;
        for (int i = 0; i < count; i++)
        {
            long exact = map.TickAt(seconds[i]).Value;
            long latest = to.Value - (count - i) * minimum; // room for the notes still to come
            if (Kept(i) is { } k && k.Start.Value >= from.Value && k.Start.Value <= latest && k.Start.Value >= previous + minimum)
            {
                starts[i] = k.Start.Value;
                slides[i] = k.Slide.Value;
                previous = starts[i];
                continue;
            }
            long grid = Math.Clamp(NearestGridTick(exact), from.Value, latest);
            if (grid < previous + minimum)
                grid = Math.Min(previous + minimum, latest);
            starts[i] = grid;
            slides[i] = exact - grid;
            previous = grid;
        }

        var notes = new List<RhythmNote>();
        if (starts[0] > from.Value)
            notes.Add(new RhythmNote(from, new Tick(starts[0] - from.Value), IsRest: true));
        for (int i = 0; i < count; i++)
        {
            long next = i + 1 < count ? starts[i + 1] : to.Value;
            RhythmNote? kept = Kept(i);
            long length = Math.Min(next - starts[i], kept is { } k ? k.Length.Value : Tick.PerBeat);
            bool unsure = kept is null && doubtful is not null && i < doubtful.Count && doubtful[i];
            notes.Add(new RhythmNote(new Tick(starts[i]), new Tick(length), Slide: new Tick(slides[i]), IsFixed: kept is not null, IsDoubtful: unsure));
            if (next - starts[i] > length)
                notes.Add(new RhythmNote(new Tick(starts[i] + length), new Tick(next - starts[i] - length), IsRest: true));
        }

        var result = ImmutableArray.CreateBuilder<RhythmNote>();
        foreach (RhythmNote n in rhythm.Where(n => n.Start < from))
            result.Add(n.End > from ? n with { Length = from - n.Start } : n);
        result.AddRange(notes);
        result.AddRange(rhythm.Where(n => n.Start >= to));
        return result.ToImmutable();
    });

    private static long NearestGridTick(long tick)
    {
        long best = tick;
        long bestDistance = long.MaxValue;
        foreach (long step in AlignmentGrids)
        {
            long down = tick - ((tick % step) + step) % step;
            foreach (long candidate in new[] { down, down + step })
            {
                long distance = Math.Abs(candidate - tick);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }
        return best;
    }

    /// <summary>Missing times spread evenly between their neighbours (or the range's ends).</summary>
    private static double[] FillGaps(IReadOnlyList<double?> times, double from, double to)
    {
        var result = new double[times.Count];
        for (int i = 0; i < times.Count; i++)
        {
            if (times[i] is { } t)
            {
                result[i] = t;
                continue;
            }
            int a = i - 1, b = i + 1;
            while (b < times.Count && times[b] is null)
                b++;
            double left = a >= 0 ? result[a] : from, right = b < times.Count ? times[b]!.Value : to;
            result[i] = left + (right - left) * (i - a) / (b - a);
        }
        return result;
    }

    // ---------- Reset, copy and paste ----------

    /// <summary>
    /// Clears notes <paramref name="first"/>..<paramref name="last"/>: every bar they cover becomes one rest filling
    /// it, and a bar they only partly cover gets one rest over just the covered part, so no syllables are sung there
    /// (the syllables move on to the next sung notes). Gaps between the notes (between verses) stay empty.
    /// </summary>
    public static IEditCommand ResetNotes(int first, int last) => Edit("Clear notes", (rhythm, project) =>
    {
        if (!Valid(rhythm, first, last))
            return rhythm;
        TempoMap map = project.Song.TempoMap;
        var replacement = new List<RhythmNote>();
        foreach ((Tick from, Tick to) in Runs(rhythm, first, last))
        {
            Tick at = from;
            while (at < to)
            {
                Tick barEnd = map.HasGrid ? Tick.FromBeats(map.FirstBeatOfBar(map.BarAt(at).Bar + 1)) : to;
                Tick end = barEnd > at ? Tick.Min(barEnd, to) : to;
                replacement.Add(new RhythmNote(at, end - at, IsRest: true));
                at = end;
            }
        }
        return rhythm.RemoveRange(first, last - first + 1).InsertRange(first, replacement);
    });

    /// <summary>The selected notes' spans, joining notes that touch, so gaps between verses aren't filled.</summary>
    private static List<(Tick From, Tick To)> Runs(ImmutableArray<RhythmNote> rhythm, int first, int last)
    {
        var runs = new List<(Tick From, Tick To)>();
        for (int i = first; i <= last; i++)
        {
            if (runs.Count > 0 && runs[^1].To == rhythm[i].Start)
                runs[^1] = (runs[^1].From, rhythm[i].End);
            else
                runs.Add((rhythm[i].Start, rhythm[i].End));
        }
        return runs;
    }

    /// <summary>
    /// Copied notes: their lengths, rests and timing (slides), with starts relative to the first one, and how long the
    /// copied stretch is.
    /// </summary>
    public sealed record RhythmPattern(ImmutableArray<RhythmNote> Notes, Tick Length);

    /// <summary>Notes <paramref name="first"/>..<paramref name="last"/> of <paramref name="rhythm"/> as a pattern, or null if the range isn't valid.</summary>
    public static RhythmPattern? Copy(IReadOnlyList<RhythmNote> rhythm, int first, int last)
    {
        if (first < 0 || last < first || last >= rhythm.Count)
            return null;
        Tick origin = rhythm[first].Start;
        return new RhythmPattern([.. rhythm.Skip(first).Take(last - first + 1).Select(n => n with { Start = n.Start - origin })], rhythm[last].End - origin);
    }

    /// <summary>
    /// Writes <paramref name="pattern"/> starting where note <paramref name="at"/> starts, replacing the notes it
    /// covers (a note it ends partway through keeps its remainder). It stops at the end of the run of notes it lands in,
    /// so it never spills into a gap between verses; the last pasted note is cut there if needed.
    /// </summary>
    public static IEditCommand Paste(int at, RhythmPattern pattern) => Edit("Paste notes", rhythm =>
    {
        if (at < 0 || at >= rhythm.Length || pattern.Notes.IsDefaultOrEmpty)
            return rhythm;
        Tick start = rhythm[at].Start;
        int runEnd = at;
        while (runEnd + 1 < rhythm.Length && rhythm[runEnd + 1].Start == rhythm[runEnd].End)
            runEnd++;
        Tick end = start + Tick.Min(pattern.Length, rhythm[runEnd].End - start);

        var pasted = new List<RhythmNote>();
        foreach (RhythmNote n in pattern.Notes)
        {
            Tick from = start + n.Start;
            if (from >= end)
                break;
            pasted.Add(n with { Start = from, Length = Tick.Min(n.Length, end - from), IsFixed = false, IsDoubtful = false }); // fixed timing belongs to where it was set
        }

        var result = ImmutableArray.CreateBuilder<RhythmNote>();
        result.AddRange(rhythm.Take(at));
        result.AddRange(pasted);
        foreach (RhythmNote n in rhythm.Skip(at))
        {
            if (n.End <= end)
                continue; // covered by the paste
            result.Add(n.Start < end ? n with { Start = end, Length = n.End - end } : n);
        }
        return result.ToImmutable();
    });

    /// <summary>Replaces the whole rhythm (used when importing).</summary>
    public static IEditCommand SetRhythm(ImmutableArray<RhythmNote> rhythm, string name = "Set rhythm") => Edit(name, _ => rhythm);

    private static bool Valid(ImmutableArray<RhythmNote> rhythm, int first, int last) =>
        first >= 0 && last >= first && last < rhythm.Length;

    private static ImmutableArray<RhythmNote> Update(ImmutableArray<RhythmNote> rhythm, int first, int last, Func<int, RhythmNote, RhythmNote> change)
    {
        var builder = rhythm.ToBuilder();
        for (int i = first; i <= last; i++)
            builder[i] = change(i, rhythm[i]);
        return builder.ToImmutable();
    }

    private static IEditCommand Edit(string name, Func<ImmutableArray<RhythmNote>, ImmutableArray<RhythmNote>> change) =>
        Edit(name, (rhythm, _) => change(rhythm));

    /// <summary>
    /// Applies a rhythm change to the <see cref="Effective"/> rhythm (so the default bar notes, or a rhythm built from
    /// older timing, are where editing starts), stores the result and pours the lyrics into it.
    /// </summary>
    private static IEditCommand Edit(string name, Func<ImmutableArray<RhythmNote>, Project, ImmutableArray<RhythmNote>> change) => new EditCommand(name, Scope, project =>
    {
        ImmutableArray<RhythmNote> before = Effective(project);
        ImmutableArray<RhythmNote> after = change(before, project);
        if (after.SequenceEqual(before))
            return project;
        return Pour(project with { Song = project.Song with { Rhythm = after } });
    });
}
