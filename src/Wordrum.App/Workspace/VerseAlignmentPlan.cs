using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Workspace;

/// <summary>
/// What to ask the vocal aligner for one verse (Docs/PLAN.md §7, syllable alignment): the lyrics lines around it, which
/// of them may be the verse's first and last line, and which syllable each spelling is.
/// <para>
/// The verse always starts at the syllable after the ones earlier verses hold (as the rhythm pours them), so its own
/// first line is fixed; up to <see cref="ContextLines"/> lines before it are offered too, so vocals just before the
/// verse can be put on them instead of pulling its first syllables early (their syllables aren't timed). A verse whose
/// rhythm is still the starting one-note-per-bar is <see cref="IsFresh"/>: which line it ends on is searched, so it can
/// take as many syllables as it sings, and later (equally fresh) verses move along. A verse with a written rhythm keeps
/// its syllables, so nothing after it moves.
/// </para>
/// </summary>
public sealed class VerseAlignmentPlan
{
    public const int ContextLines = 2;

    /// <summary>A fresh verse may end up to this many lines per bar (plus <see cref="ExtraLines"/>) after it starts.</summary>
    public const int LinesPerBar = 2;

    public const int ExtraLines = 4;

    private VerseAlignmentPlan(List<List<List<string>>> lines, List<List<SyllableId>> syllables, int verseFirstLine,
        IReadOnlyList<int> firstLines, IReadOnlyList<int> lastLines, bool isFresh, IReadOnlyList<RhythmNote?> fixedNotes)
    {
        FixedNotes = fixedNotes;
        Lines = lines;
        LineSyllables = syllables;
        VerseFirstLine = verseFirstLine;
        FirstLines = firstLines;
        LastLines = lastLines;
        IsFresh = isFresh;
    }

    /// <summary>Lines in order, each its words, each word its syllables' spellings.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> Lines { get; }

    /// <summary>For each line, its syllables in order (matching the spellings in <see cref="Lines"/>).</summary>
    public IReadOnlyList<IReadOnlyList<SyllableId>> LineSyllables { get; }

    /// <summary>Index in <see cref="Lines"/> of the verse's first line.</summary>
    public int VerseFirstLine { get; }

    public IReadOnlyList<int> FirstLines { get; }

    public IReadOnlyList<int> LastLines { get; }

    public bool IsFresh { get; }

    /// <summary>
    /// For each of the verse's syllables in order, the note the user fixed it with (null where they didn't). Empty for a
    /// fresh verse, whose syllables aren't settled yet.
    /// </summary>
    public IReadOnlyList<RhythmNote?> FixedNotes { get; }

    /// <summary>
    /// The fixed syllables as the aligner takes them: line (in <see cref="Lines"/>), syllable within the line, and when
    /// it's sung (seconds in the mix's time).
    /// </summary>
    public IReadOnlyList<(int Line, int Syllable, double Seconds)> Anchors(TempoMap map)
    {
        var anchors = new List<(int, int, double)>();
        int k = 0;
        for (int line = VerseFirstLine; line < LineSyllables.Count; line++)
        {
            for (int s = 0; s < LineSyllables[line].Count; s++, k++)
            {
                if (k < FixedNotes.Count && FixedNotes[k] is { } note)
                    anchors.Add((line, s, map.SecondsAt(note.Start + note.Slide)));
            }
        }
        return anchors;
    }

    /// <summary>The plan for <paramref name="verse"/>, or null when every syllable is already in earlier verses.</summary>
    public static VerseAlignmentPlan? Build(Project project, Section verse)
    {
        ImmutableArray<RhythmNote> rhythm = RhythmCommands.Effective(project);
        int before = rhythm.Count(n => !n.IsRest && n.Start < verse.Start);
        RhythmNote[] inVerse = [.. rhythm.Where(n => !n.IsRest && n.Start >= verse.Start && n.Start < verse.End)];

        // Every syllable with the line it's in.
        var phrases = project.Song.Lyrics.Phrases;
        var all = new List<(SyllableId Id, string Text, int Phrase, int Word)>();
        for (int p = 0; p < phrases.Length; p++)
            for (int w = 0; w < phrases[p].Words.Length; w++)
                foreach (Syllable s in phrases[p].Words[w].Syllables)
                    all.Add((s.Id, s.Text, p, w));
        if (before >= all.Count)
            return null;

        bool fresh = inVerse.Length > 0 && inVerse.All(n => IsDefaultBar(project.Song.TempoMap, n, verse));
        int keepCount = Math.Min(inVerse.Length, all.Count - before);

        // Lines as groups of syllable indexes; the line the verse starts in is cut at its first syllable.
        var groups = new List<List<int>>();
        for (int i = 0; i < all.Count; i++)
        {
            bool newLine = i == 0 || all[i].Phrase != all[i - 1].Phrase || i == before;
            if (newLine)
                groups.Add([]);
            groups[^1].Add(i);
        }
        int verseFirst = groups.FindIndex(g => g[0] == before);

        int lastAllowed;
        List<int> lastLines;
        if (fresh)
        {
            int bars = project.Song.TempoMap.BarAt(verse.End - new Tick(1)).Bar - project.Song.TempoMap.BarAt(verse.Start).Bar + 1;
            lastAllowed = Math.Min(groups.Count - 1, verseFirst + LinesPerBar * bars + ExtraLines);
            lastLines = [.. Enumerable.Range(verseFirst, lastAllowed - verseFirst + 1)];
        }
        else
        {
            // Keep the syllables it holds: its last line ends at its last syllable (cut there if mid-line).
            int lastSyllable = before + Math.Max(1, keepCount) - 1;
            int g = groups.FindIndex(x => x.Contains(lastSyllable));
            if (groups[g][^1] != lastSyllable)
            {
                int cut = groups[g].IndexOf(lastSyllable) + 1;
                groups.Insert(g + 1, groups[g].GetRange(cut, groups[g].Count - cut));
                groups[g] = groups[g].GetRange(0, cut);
            }
            lastAllowed = g;
            lastLines = [g];
        }

        int firstOffered = Math.Max(0, verseFirst - ContextLines);
        var lines = new List<List<List<string>>>();
        var syllables = new List<List<SyllableId>>();
        for (int g = firstOffered; g <= lastAllowed; g++)
        {
            var words = new List<List<string>>();
            int? word = null, phrase = null;
            foreach (int i in groups[g])
            {
                if (all[i].Word != word || all[i].Phrase != phrase)
                    words.Add([]);
                words[^1].Add(all[i].Text);
                (word, phrase) = (all[i].Word, all[i].Phrase);
            }
            lines.Add(words);
            syllables.Add([.. groups[g].Select(i => all[i].Id)]);
        }

        int shift = firstOffered;
        RhythmNote?[] fixedNotes = fresh ? [] : [.. inVerse.Take(keepCount).Select(n => n.IsFixed ? n : null)];
        return new VerseAlignmentPlan(lines, syllables, verseFirst - shift,
            [.. Enumerable.Range(firstOffered, verseFirst - firstOffered + 1).Select(i => i - shift)],
            [.. lastLines.Select(i => i - shift)], fresh, fixedNotes);
    }

    /// <summary>
    /// The verse's syllables and their times from the aligner's answer: the syllables of the verse's lines among the
    /// chosen ones (lines before the verse were only context).
    /// </summary>
    public (IReadOnlyList<SyllableId> Syllables, IReadOnlyList<double?> Starts, IReadOnlyList<bool> Doubtful) VerseTimes(int firstLine, int lastLine,
        IReadOnlyList<double?> starts, IReadOnlyList<bool>? doubtful = null)
    {
        var ids = new List<SyllableId>();
        var times = new List<double?>();
        var unsure = new List<bool>();
        int k = 0;
        for (int line = firstLine; line <= lastLine; line++)
        {
            foreach (SyllableId id in LineSyllables[line])
            {
                if (line >= VerseFirstLine)
                {
                    ids.Add(id);
                    times.Add(k < starts.Count ? starts[k] : null);
                    unsure.Add(doubtful is not null && k < doubtful.Count && doubtful[k]);
                }
                k++;
            }
        }
        return (ids, times, unsure);
    }

    // The starting rhythm: one sung note per bar, a whole bar long (cut at the verse's ends), on the grid.
    private static bool IsDefaultBar(TempoMap map, RhythmNote note, Section verse)
    {
        int bar = map.BarAt(note.Start).Bar;
        Tick start = Tick.Max(Tick.FromBeats(map.FirstBeatOfBar(bar)), verse.Start);
        Tick end = Tick.Min(Tick.FromBeats(map.FirstBeatOfBar(bar + 1)), verse.End);
        return note.Start == start && note.End == end && note.Slide == Tick.Zero;
    }
}
