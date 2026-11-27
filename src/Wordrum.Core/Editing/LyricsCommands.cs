using System.Collections.Immutable;
using System.Text;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>A word as typed: its syllables (one piece when not hyphenated), whether the user hyphenated it, and trailing punctuation.</summary>
public sealed record LyricsToken(ImmutableArray<string> Pieces, bool Hyphenated, string Punctuation)
{
    public string Text => string.Concat(Pieces);
}

/// <summary>
/// The lyrics as editable text (Docs/PLAN.md §8, Lyrics stage): one line per phrase, words separated by spaces,
/// syllables joined by '-' ("When op-por-tu-ni-ty meets pre-pa-ra-tion,"). The model is the source of truth; the text
/// is generated from it and parsed back.
/// </summary>
public static class LyricsText
{
    private const string TrailingPunctuation = ",.!?;:\"";

    public static string Format(Lyrics lyrics)
    {
        var text = new StringBuilder();
        foreach (Phrase phrase in lyrics.Phrases)
        {
            text.AppendJoin(' ', phrase.Words.Select(w => string.Join('-', w.Syllables.Select(s => s.Text)) + w.Punctuation));
            text.Append('\n');
        }
        return text.ToString().TrimEnd('\n');
    }

    public static ImmutableArray<ImmutableArray<LyricsToken>> Parse(string text) =>
    [
        .. text.Replace("\r", "").Split('\n')
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ParseToken).OfType<LyricsToken>().ToImmutableArray())
            .Where(line => !line.IsEmpty)
    ];

    private static LyricsToken? ParseToken(string token)
    {
        string body = token.TrimEnd(TrailingPunctuation.ToCharArray());
        string punctuation = token[body.Length..];
        if (body.Length == 0)
            return null;
        string[] pieces = body.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return pieces.Length == 0 ? null : new LyricsToken([.. pieces], pieces.Length > 1, punctuation);
    }

    /// <summary>The word-list key for a word: lower case, apostrophes kept.</summary>
    public static string Key(string word) => word.Trim().ToLowerInvariant().Trim(TrailingPunctuation.ToCharArray());
}

/// <summary>Edits to the lyrics' words.</summary>
public static class LyricsCommands
{
    /// <summary>
    /// Replaces the lyrics with <paramref name="text"/> (see <see cref="LyricsText"/>), keeping the IDs of words that
    /// are still there so rhyme groups and row pins survive. An existing word's typed hyphens are taken literally;
    /// a new word without hyphens is split by <paramref name="autoSplit"/> (word, the song's word list → pieces).
    /// Changing an existing word's split records it in the song's word list and re-splits that word everywhere.
    /// The syllables are then poured into the rhythm.
    /// </summary>
    public static IEditCommand SetText(string text, Func<string, IReadOnlyDictionary<string, WordListEntry>, IReadOnlyList<string>> autoSplit) => new EditCommand(
        "Edit lyrics",
        ChangeScope.Lyrics | ChangeScope.Rhymes | ChangeScope.Meta,
        project =>
        {
            ImmutableArray<ImmutableArray<LyricsToken>> lines = LyricsText.Parse(text);
            Song song = project.Song;
            List<(Word Word, Phrase Phrase)> old = [.. song.Lyrics.Phrases.SelectMany(p => p.Words.Select(w => (w, p)))];
            List<(LyricsToken Token, int Line)> typed = [.. lines.SelectMany((line, i) => line.Select(t => (t, i)))];

            // Which typed words are old words: longest common subsequence on the letters.
            int[] match = Match(old.Select(o => Letters(o.Word.Text)).ToArray(), typed.Select(t => Letters(t.Token.Text)).ToArray());

            // Splits the user changed become word-list entries, applied to every occurrence.
            ImmutableDictionary<string, WordListEntry> wordList = song.WordList;
            var changedSplits = new Dictionary<string, string>();
            for (int i = 0; i < typed.Count; i++)
            {
                if (match[i] < 0)
                    continue;
                Word oldWord = old[match[i]].Word;
                string oldSplit = string.Join('-', oldWord.Syllables.Select(s => s.Text)).ToLowerInvariant();
                string newSplit = string.Join('-', typed[i].Token.Pieces).ToLowerInvariant();
                if (oldSplit != newSplit)
                    changedSplits[LyricsText.Key(typed[i].Token.Text)] = newSplit;
            }
            foreach ((string key, string split) in changedSplits)
                wordList = wordList.SetItem(key, new WordListEntry(split, wordList.GetValueOrDefault(key)?.Pronunciation));

            int nextId = project.Meta.NextId;
            int TakeId() => nextId++;
            var phrases = ImmutableArray.CreateBuilder<Phrase>();
            for (int line = 0; line < lines.Length; line++)
            {
                var words = ImmutableArray.CreateBuilder<Word>();
                PhraseId? phraseId = null;
                for (int i = 0; i < typed.Count; i++)
                {
                    if (typed[i].Line != line)
                        continue;
                    LyricsToken token = typed[i].Token;
                    Word? oldWord = match[i] >= 0 ? old[match[i]].Word : null;
                    phraseId ??= match[i] >= 0 ? old[match[i]].Phrase.Id : null;

                    string key = LyricsText.Key(token.Text);
                    IReadOnlyList<string> pieces = changedSplits.TryGetValue(key, out string? learned) ? Recase(learned, token.Text)
                        : oldWord is not null || token.Hyphenated ? token.Pieces
                        : wordList.TryGetValue(key, out WordListEntry? listed) ? Recase(listed.Split, token.Text)
                        : autoSplit(token.Text, wordList);
                    if (pieces.Count == 0 || string.Concat(pieces).Length == 0)
                        pieces = token.Pieces;

                    var syllables = ImmutableArray.CreateBuilder<Syllable>(pieces.Count);
                    for (int s = 0; s < pieces.Count; s++)
                    {
                        Syllable? previous = oldWord is not null && s < oldWord.Syllables.Length ? oldWord.Syllables[s] : null;
                        syllables.Add(previous is not null
                            ? previous with { Text = pieces[s] }
                            : new Syllable { Id = new SyllableId(TakeId()), Text = pieces[s], Source = Source.Manual });
                    }
                    words.Add(new Word
                    {
                        Id = oldWord?.Id ?? new WordId(TakeId()),
                        Punctuation = token.Punctuation,
                        Syllables = syllables.MoveToImmutable()
                    });
                }
                phrases.Add(new Phrase { Id = phraseId is { } id && !phrases.Any(p => p.Id == id) ? id : new PhraseId(TakeId()), Words = words.ToImmutable() });
            }

            var lyrics = new Lyrics { Phrases = phrases.ToImmutable() };
            if (LyricsText.Format(lyrics) == LyricsText.Format(song.Lyrics) && wordList == song.WordList)
                return project;

            // Rhyme members whose syllables are gone are dropped; groups left empty go too.
            var alive = new HashSet<SyllableId>(lyrics.AllSyllables().Select(s => s.Id));
            ImmutableArray<RhymeGroup> rhymes = [.. song.Rhymes
                .Select(g => g with { Members = [.. g.Members.Where(m => alive.Contains(m.SyllableId))] })
                .Where(g => !g.Members.IsEmpty)];

            // Timed lyrics without a rhythm keep their timing by getting a rhythm built from it first.
            ImmutableArray<RhythmNote> rhythm = song.Rhythm.IsDefaultOrEmpty && song.Lyrics.AllSyllables().Any(s => s.IsPlaced)
                ? RhythmCommands.Effective(project)
                : song.Rhythm.IsDefault ? [] : song.Rhythm;

            Project updated = project with
            {
                Meta = project.Meta with { NextId = nextId },
                Song = song with { Lyrics = lyrics, Rhymes = rhymes, WordList = wordList, Rhythm = rhythm }
            };
            return RhythmCommands.Pour(updated);
        });

    /// <summary>
    /// Sets the syllables' own lead-in (how long before it's sung each starts to appear), or with null makes them use
    /// the song's lead-in again. One undoable edit.
    /// </summary>
    public static IEditCommand SetLeadIns(IReadOnlyCollection<SyllableId> syllables, Tick? leadIn) => new EditCommand(
        leadIn is null ? "Use the song's lead-in" : "Set lead-in",
        ChangeScope.Lyrics,
        project =>
        {
            Lyrics lyrics = project.Song.Lyrics;
            foreach (SyllableId id in syllables)
            {
                if (lyrics.FindSyllable(id) is { } current && current.LeadIn != leadIn)
                    lyrics = lyrics.UpdateSyllable(id, s => s with { LeadIn = leadIn });
            }
            return lyrics == project.Song.Lyrics ? project : project with { Song = project.Song with { Lyrics = lyrics } };
        });

    /// <summary>Sets (or with null, clears) one syllable's own sound, overriding the dictionary for this occurrence only.</summary>
    public static IEditCommand SetSoundOverride(SyllableId id, SyllableSoundOverride? sound) => new EditCommand(
        sound is null ? "Reset syllable sound" : "Change syllable sound",
        ChangeScope.Lyrics,
        project =>
        {
            Syllable? current = project.Song.Lyrics.FindSyllable(id);
            if (current is null || current.SoundOverride == sound)
                return project;
            Lyrics lyrics = project.Song.Lyrics.UpdateSyllable(id, s => s with { SoundOverride = sound });
            return project with { Song = project.Song with { Lyrics = lyrics } };
        });

    /// <summary>Sets or clears several syllables' own sounds in one undoable edit (e.g. all of a word's syllables).</summary>
    public static IEditCommand SetSoundOverrides(IReadOnlyDictionary<SyllableId, SyllableSoundOverride?> sounds, string name = "Change sounds") => new EditCommand(
        name,
        ChangeScope.Lyrics,
        project =>
        {
            Lyrics lyrics = project.Song.Lyrics;
            foreach ((SyllableId id, SyllableSoundOverride? sound) in sounds)
            {
                if (lyrics.FindSyllable(id) is { } current && current.SoundOverride != sound)
                    lyrics = lyrics.UpdateSyllable(id, s => s with { SoundOverride = sound });
            }
            return ReferenceEquals(lyrics, project.Song.Lyrics) ? project : project with { Song = project.Song with { Lyrics = lyrics } };
        });

    /// <summary>
    /// Sets (or with null, removes) a word's entry in the song's word list: its split and/or pronunciation, used for
    /// every occurrence. Occurrences are re-split to match.
    /// </summary>
    public static IEditCommand SetWordListEntry(string key, WordListEntry? entry) => new EditCommand(
        entry is null ? $"Forget \"{key}\"" : $"Change \"{key}\" everywhere",
        ChangeScope.Lyrics | ChangeScope.Meta,
        project =>
        {
            Song song = project.Song;
            ImmutableDictionary<string, WordListEntry> list = entry is null ? song.WordList.Remove(key) : song.WordList.SetItem(key, entry);
            if (list == song.WordList || (entry is not null && song.WordList.GetValueOrDefault(key) == entry))
                return project;
            project = project with { Song = song with { WordList = list } };
            if (entry is null)
                return project;

            // Re-split every occurrence through the text, which keeps IDs and pours the rhythm.
            string text = LyricsText.Format(project.Song.Lyrics);
            var words = LyricsText.Parse(text);
            string resplit = string.Join('\n', words.Select(line => string.Join(' ', line.Select(t =>
                (LyricsText.Key(t.Text) == key ? string.Join('-', Recase(entry.Split, t.Text)) : string.Join('-', t.Pieces)) + t.Punctuation))));
            return SetText(resplit, (word, _) => [word]).Apply(project);
        });

    /// <summary>Applies a lower-case split ("op-por-tu-ni-ty") to a word's own letters, keeping its capitals.</summary>
    private static IReadOnlyList<string> Recase(string split, string word)
    {
        string[] pieces = split.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (string.Concat(pieces).Length != word.Length)
            return pieces;
        var result = new string[pieces.Length];
        int at = 0;
        for (int i = 0; i < pieces.Length; i++)
        {
            result[i] = word.Substring(at, pieces[i].Length);
            at += pieces[i].Length;
        }
        return result;
    }

    private static string Letters(string text) => new([.. text.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>For each typed word, the index of the old word it continues, or -1 (LCS on letters).</summary>
    private static int[] Match(string[] old, string[] typed)
    {
        int n = old.Length, m = typed.Length;
        var lengths = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
                lengths[i, j] = old[i] == typed[j] ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
        }

        var match = Enumerable.Repeat(-1, m).ToArray();
        int a = 0, b = 0;
        while (a < n && b < m)
        {
            if (old[a] == typed[b])
            {
                match[b] = a;
                a++;
                b++;
            }
            else if (lengths[a + 1, b] >= lengths[a, b + 1])
            {
                a++;
            }
            else
            {
                b++;
            }
        }
        return match;
    }
}
