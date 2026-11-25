using System.Collections.Immutable;

namespace Wordrum.Analysis.Language;

/// <summary>
/// A syllable's sound in ARPAbet: onset consonants, the nucleus vowel (no stress digit), coda consonants and stress
/// 0, 1 or 2 (Docs/PLAN.md §4). Rhyme matching compares nucleus and coda. An empty nucleus is a syllable sung with no
/// vowel (a held "mm", a bitten-off "-n't"); its consonants are all in <see cref="Onset"/>.
/// </summary>
public sealed record SyllableSound(ImmutableArray<string> Onset, string Nucleus, ImmutableArray<string> Coda, int Stress)
{
    public bool HasVowel => Nucleus.Length > 0;

    public override string ToString() =>
        string.Join(' ', HasVowel ? Onset.Append($"{Nucleus}{Stress}").Concat(Coda) : Onset.Concat(Coda));

    /// <summary>
    /// A whole word's pronunciation: syllables separated by " . " when the boundaries are given (needed for a syllable
    /// with no vowel), otherwise split by <see cref="Syllabifier"/>.
    /// </summary>
    public static ImmutableArray<SyllableSound> ParseWord(string pronunciation) =>
        pronunciation.Contains('.')
            ? [.. pronunciation.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(p => Parse(p) ?? new SyllableSound([], "", [], 0))]
            : Syllabifier.Split(pronunciation.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A word's pronunciation with its syllables marked: "AA2 P . ER0 . T UW1".</summary>
    public static string FormatWord(IEnumerable<SyllableSound> syllables) => string.Join(" . ", syllables.Select(s => s.ToString()));

    /// <summary>"B L AA1 K" → the sound; null when it holds more than one vowel. No vowel gives an empty nucleus.</summary>
    public static SyllableSound? Parse(string text)
    {
        string[] phonemes = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int vowel = Array.FindIndex(phonemes, Arpabet.IsVowel);
        if (vowel < 0)
            return new SyllableSound([.. phonemes], "", [], 0);
        if (Array.FindLastIndex(phonemes, Arpabet.IsVowel) != vowel)
            return null;
        (string nucleus, int? stress) = Arpabet.Split(phonemes[vowel]);
        return new SyllableSound([.. phonemes[..vowel]], nucleus, [.. phonemes[(vowel + 1)..]], stress ?? 0);
    }
}

/// <summary>Splits a word's phonemes into syllables: one per vowel, consonants between vowels by maximal onset.</summary>
public static class Syllabifier
{
    public static ImmutableArray<SyllableSound> Split(IReadOnlyList<string> phonemes)
    {
        var vowels = new List<int>();
        for (int i = 0; i < phonemes.Count; i++)
        {
            if (Arpabet.IsVowel(phonemes[i]))
                vowels.Add(i);
        }
        if (vowels.Count == 0)
            return [];

        // Where each syllable starts: the next syllable takes the longest legal onset of the consonants between vowels.
        var starts = new int[vowels.Count];
        starts[0] = 0;
        for (int v = 1; v < vowels.Count; v++)
        {
            int from = vowels[v - 1] + 1, to = vowels[v];
            int onsetStart = to;
            for (int s = from; s <= to; s++)
            {
                if (Arpabet.IsLegalOnset([.. phonemes.Skip(s).Take(to - s)]))
                {
                    onsetStart = s;
                    break;
                }
            }
            starts[v] = onsetStart;
        }

        var syllables = ImmutableArray.CreateBuilder<SyllableSound>(vowels.Count);
        for (int v = 0; v < vowels.Count; v++)
        {
            int start = starts[v], end = v + 1 < vowels.Count ? starts[v + 1] : phonemes.Count;
            (string nucleus, int? stress) = Arpabet.Split(phonemes[vowels[v]]);
            syllables.Add(new SyllableSound(
                [.. phonemes.Skip(start).Take(vowels[v] - start)],
                nucleus,
                [.. phonemes.Skip(vowels[v] + 1).Take(end - vowels[v] - 1)],
                stress ?? 0));
        }
        return syllables.MoveToImmutable();
    }
}
