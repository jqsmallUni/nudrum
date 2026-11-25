using System.Collections.Immutable;
using System.Text;
using Wordrum.Core.Model;

namespace Wordrum.Analysis.Language;

/// <summary>Where a word's reading came from. Guesses are flagged for the user to check.</summary>
public enum ReadingSource
{
    /// <summary>The song's own word list (a fix the user made).</summary>
    WordList,

    /// <summary>The user's word list shared by all songs.</summary>
    SharedWordList,

    /// <summary>CMUdict, directly or after normalising a rap spelling.</summary>
    Dictionary,

    /// <summary>Not in any list or the dictionary: split and sounded out by spelling rules.</summary>
    Guess
}

public sealed record SyllableReading(string Spelling, SyllableSound Sound);

/// <param name="Problem">Why the reading should be checked (a guess, or a split that doesn't match the sound), or null.</param>
public sealed record WordReading(string Word, ImmutableArray<SyllableReading> Syllables, ReadingSource Source, string? Problem)
{
    public bool IsFlagged => Problem is not null;

    /// <summary>"op-por-tu-ni-ty".</summary>
    public string Split => string.Join('-', Syllables.Select(s => s.Spelling));
}

/// <summary>
/// Reads words: their syllable split and each syllable's sound (Docs/PLAN.md §4, §7). In order: the song's word list,
/// the shared word list, CMUdict (also trying common rap spellings: goin' → going with -in, 'cause, tha → the), and
/// finally a guess from the spelling, which is flagged. Never fails: every word gets a reading.
/// </summary>
public sealed class Pronouncer(CmuDictionary dictionary)
{
    private static readonly Dictionary<string, string> Respellings = new(StringComparer.Ordinal)
    {
        ["tha"] = "the", ["da"] = "the", ["dat"] = "that", ["dis"] = "this", ["dem"] = "them", ["dey"] = "they",
        ["wit"] = "with", ["fo"] = "for", ["yo"] = "yo", ["ya"] = "ya", ["cuz"] = "because", ["coz"] = "because",
        ["'cause"] = "'cause", ["til"] = "until", ["'til"] = "until", ["lil"] = "little", ["lil'"] = "little",
        ["ain't"] = "ain't", ["y'all"] = "y'all", ["gon'"] = "gonna", ["finna"] = "fixing"
    };

    public Pronouncer() : this(CmuDictionary.Default)
    {
    }

    /// <summary>The key a word is filed under in word lists: lower case, outer punctuation removed, apostrophes kept.</summary>
    public static string WordKey(string word)
    {
        string lower = word.Trim().ToLowerInvariant();
        int start = 0, end = lower.Length;
        while (start < end && !char.IsLetterOrDigit(lower[start]) && lower[start] != '\'')
            start++;
        while (end > start && !char.IsLetterOrDigit(lower[end - 1]) && lower[end - 1] != '\'')
            end--;
        return lower[start..end];
    }

    /// <summary>A word's reading with its split chosen automatically.</summary>
    public WordReading Read(string word, IReadOnlyDictionary<string, WordListEntry>? songList = null, IReadOnlyDictionary<string, WordListEntry>? sharedList = null)
    {
        string key = WordKey(word);
        if (Listed(key, songList, sharedList) is { } listed)
            return FromList(word, listed.Entry, listed.Source);

        if (Phonemes(key) is { } phonemes)
        {
            ImmutableArray<SyllableSound> sounds = Syllabifier.Split(phonemes);
            string[]? pieces = SpellingSplitter.Split(word, sounds.Length);
            return pieces is null
                ? new WordReading(word, [new SyllableReading(word, Merge(sounds))], ReadingSource.Dictionary,
                    $"\"{word}\" has {sounds.Length} syllables in the dictionary, but its spelling couldn't be split into that many.")
                : new WordReading(word, [.. pieces.Zip(sounds, (p, s) => new SyllableReading(p, s))], ReadingSource.Dictionary, null);
        }

        return Guess(word);
    }

    /// <summary>
    /// A word split the way the user typed it (<paramref name="pieces"/>). Sounds come from the lists or dictionary
    /// when their syllable count matches; otherwise each piece is sounded out and the word is flagged.
    /// </summary>
    public WordReading ReadSplit(string word, IReadOnlyList<string> pieces, IReadOnlyDictionary<string, WordListEntry>? songList = null, IReadOnlyDictionary<string, WordListEntry>? sharedList = null)
    {
        string key = WordKey(word);
        (WordListEntry Entry, ReadingSource Source)? listed = Listed(key, songList, sharedList);
        string? listedPronunciation = listed?.Entry.Pronunciation;
        string[]? phonemes = listedPronunciation is null ? Phonemes(key) : null;
        ReadingSource source = listedPronunciation is not null ? listed!.Value.Source : phonemes is not null ? ReadingSource.Dictionary : ReadingSource.Guess;

        if (listedPronunciation is not null || phonemes is not null)
        {
            ImmutableArray<SyllableSound> sounds = listedPronunciation is not null ? SyllableSound.ParseWord(listedPronunciation) : Syllabifier.Split(phonemes!);
            if (sounds.Length == pieces.Count)
                return new WordReading(word, [.. pieces.Zip(sounds, (p, s) => new SyllableReading(p, s))], source, null);
            return new WordReading(word, [.. pieces.Select((p, i) => new SyllableReading(p, LetterToSound.Sound(p, i == 0)))], source,
                $"\"{word}\" is split into {pieces.Count} syllables, but it has {sounds.Length} when spoken; check the sounds.");
        }

        return new WordReading(word, [.. pieces.Select((p, i) => new SyllableReading(p, LetterToSound.Sound(p, i == 0)))], ReadingSource.Guess,
            $"\"{word}\" isn't in the dictionary; its sounds are a guess.");
    }

    private WordReading FromList(string word, WordListEntry entry, ReadingSource source)
    {
        string[] pieces = SplitPieces(entry.Split, word);
        if (entry.Pronunciation is { } pronunciation)
        {
            ImmutableArray<SyllableSound> sounds = SyllableSound.ParseWord(pronunciation);
            if (sounds.Length == pieces.Length)
                return new WordReading(word, [.. pieces.Zip(sounds, (p, s) => new SyllableReading(p, s))], source, null);
        }
        WordReading split = ReadSplit(word, pieces);
        return split with { Source = source };
    }

    /// <summary>The list's split applied to this occurrence's own letters, so capitals and punctuation are kept.</summary>
    private static string[] SplitPieces(string split, string word)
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

    private static (WordListEntry Entry, ReadingSource Source)? Listed(string key, IReadOnlyDictionary<string, WordListEntry>? songList, IReadOnlyDictionary<string, WordListEntry>? sharedList)
    {
        if (songList is not null && songList.TryGetValue(key, out WordListEntry? song))
            return (song, ReadingSource.WordList);
        if (sharedList is not null && sharedList.TryGetValue(key, out WordListEntry? shared))
            return (shared, ReadingSource.SharedWordList);
        return null;
    }

    /// <summary>The dictionary's phonemes for a word key, trying rap spellings; null when unknown.</summary>
    public string[]? Phonemes(string key)
    {
        if (key.Length == 0)
            return null;

        // goin' / nothin' / runnin': the -ing word with its final NG sung as N. Checked first: CMUdict's "goin" is wrong.
        if (key.EndsWith("in'", StringComparison.Ordinal) && First(key[..^1] + "g") is { } ing && ing[^1] == "NG")
            return [.. ing[..^1], "N"];

        if (First(key) is { } exact)
            return exact;
        if (Respellings.TryGetValue(key, out string? respelled) && First(respelled) is { } fromRespelling)
            return fromRespelling;

        string trimmed = key.Trim('\'');
        if (trimmed != key && First(trimmed) is { } fromTrimmed)
            return fromTrimmed;

        // Plurals and possessives of known words: add the right ending sound.
        if (trimmed.EndsWith("'s", StringComparison.Ordinal) || (trimmed.EndsWith('s') && !trimmed.EndsWith("ss", StringComparison.Ordinal)))
        {
            string stem = trimmed.EndsWith("'s", StringComparison.Ordinal) ? trimmed[..^2] : trimmed[..^1];
            if (stem.Length > 1 && First(stem) is { } stemPhonemes)
            {
                string last = Arpabet.Split(stemPhonemes[^1]).Symbol;
                string[] ending = last is "S" or "Z" or "SH" or "ZH" or "CH" or "JH" ? ["IH0", "Z"]
                    : last is "P" or "T" or "K" or "F" or "TH" ? ["S"] : ["Z"];
                return [.. stemPhonemes, .. ending];
            }
        }
        return null;
    }

    private string[]? First(string key)
    {
        IReadOnlyList<string[]> found = dictionary.Lookup(key);
        return found.Count > 0 ? found[0] : null;
    }

    private static WordReading Guess(string word)
    {
        int count = SpellingSplitter.CountSyllables(Letters(word));
        string[] pieces = SpellingSplitter.Split(word, count) ?? [word];
        return new WordReading(word, [.. pieces.Select((p, i) => new SyllableReading(p, LetterToSound.Sound(p, i == 0)))], ReadingSource.Guess,
            $"\"{word}\" isn't in the dictionary; its split and sounds are a guess.");
    }

    private static SyllableSound Merge(ImmutableArray<SyllableSound> sounds)
    {
        if (sounds.Length == 1)
            return sounds[0];
        SyllableSound stressed = sounds.OrderByDescending(s => s.Stress == 1).First();
        return stressed with { Onset = sounds[0].Onset, Coda = sounds[^1].Coda };
    }

    private static string Letters(string word)
    {
        var builder = new StringBuilder(word.Length);
        foreach (char c in word)
        {
            if (char.IsLetter(c))
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.Length > 0 ? builder.ToString() : word;
    }
}

/// <summary>A rough sounding-out of one spelled syllable, for words the dictionary doesn't know. Always flagged.</summary>
public static class LetterToSound
{
    private static readonly (string Letters, string[] Phonemes)[] ConsonantRules =
    [
        ("tch", ["CH"]), ("sch", ["S", "K"]), ("ch", ["CH"]), ("sh", ["SH"]), ("th", ["TH"]), ("ph", ["F"]), ("wh", ["W"]),
        ("ck", ["K"]), ("ng", ["NG"]), ("qu", ["K", "W"]), ("gh", []), ("kn", ["N"]), ("wr", ["R"]),
        ("b", ["B"]), ("c", ["K"]), ("d", ["D"]), ("f", ["F"]), ("g", ["G"]), ("h", ["HH"]), ("j", ["JH"]), ("k", ["K"]),
        ("l", ["L"]), ("m", ["M"]), ("n", ["N"]), ("p", ["P"]), ("r", ["R"]), ("s", ["S"]), ("t", ["T"]), ("v", ["V"]),
        ("w", ["W"]), ("x", ["K", "S"]), ("y", ["Y"]), ("z", ["Z"])
    ];

    private static readonly (string Letters, string Vowel)[] VowelRules =
    [
        ("eau", "OW"), ("igh", "AY"), ("ee", "IY"), ("ea", "IY"), ("oo", "UW"), ("ou", "AW"), ("ow", "OW"), ("ai", "EY"), ("ay", "EY"),
        ("oi", "OY"), ("oy", "OY"), ("au", "AO"), ("aw", "AO"), ("ie", "IY"), ("ey", "IY"), ("ue", "UW"), ("oa", "OW"),
        ("a", "AE"), ("e", "EH"), ("i", "IH"), ("o", "AA"), ("u", "AH"), ("y", "IY")
    ];

    public static SyllableSound Sound(string spelling, bool stressed)
    {
        string s = new([.. spelling.ToLowerInvariant().Where(char.IsLetter)]);
        if (s.Length == 0)
            return new SyllableSound([], "AH", [], stressed ? 1 : 0);

        // Split into consonants before the vowel, the vowel letters, and what follows.
        int v = s.IndexOfAny("aeiouy".ToCharArray(), s.Length > 1 && s[0] == 'y' ? 1 : 0);
        if (v < 0)
            return new SyllableSound([.. Consonants(s)], "AH", [], stressed ? 1 : 0);
        int vEnd = v;
        while (vEnd < s.Length && "aeiouy".Contains(s[vEnd]))
            vEnd++;
        string onset = s[..v], vowelLetters = s[v..vEnd], rest = s[vEnd..];

        // Magic e: make, time, home, tune.
        bool magicE = rest.Length >= 2 && rest[^1] == 'e' && !"aeiouy".Contains(rest[^2]) && vowelLetters.Length == 1;
        if (magicE)
            rest = rest[..^1];
        string vowel = magicE
            ? vowelLetters switch { "a" => "EY", "i" => "AY", "o" => "OW", "u" => "UW", _ => "IY" }
            : VowelRules.First(r => vowelLetters.StartsWith(r.Letters, StringComparison.Ordinal)).Vowel;

        // r after the vowel colours it: car, her, bird, turn.
        if (rest.StartsWith('r') && vowel is "EH" or "IH" or "AH")
        {
            vowel = "ER";
            rest = rest[1..];
        }
        return new SyllableSound([.. Consonants(onset)], vowel, [.. Consonants(rest)], stressed ? 1 : 0);
    }

    private static IEnumerable<string> Consonants(string letters)
    {
        int i = 0;
        while (i < letters.Length)
        {
            (string Letters, string[] Phonemes) rule = ConsonantRules.FirstOrDefault(r => string.CompareOrdinal(letters, i, r.Letters, 0, r.Letters.Length) == 0);
            if (rule.Letters is null)
            {
                i++; // a stray vowel letter (silent e) or symbol
                continue;
            }
            foreach (string phoneme in rule.Phonemes)
                yield return phoneme;
            i += rule.Letters.Length;
        }
    }
}
