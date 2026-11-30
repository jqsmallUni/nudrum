using System.Collections.Immutable;
using Wordrum.Core.Model;

namespace Wordrum.Analysis.Language;

/// <summary>One sung syllable as the rhyme suggester sees it, in the order it's sung.</summary>
/// <param name="Beat">Where it's sung, in beats from anywhere (only distances matter).</param>
/// <param name="Word">The whole word's text, used to skip common function words.</param>
/// <param name="WordIndex">Which word of the verse it belongs to (consecutive syllables of one word share it).</param>
/// <param name="EndsLine">The last syllable of a lyrics line, where rhymes matter most.</param>
public sealed record RhymeSyllable(SyllableId Id, SyllableSound Sound, double Beat, string Word, int WordIndex, bool EndsLine);

/// <summary>A suggested rhyme group: syllables that share <see cref="Key"/> (a vowel, or a chain's follow-on).</summary>
public sealed record RhymeSuggestion(string Key, ImmutableArray<SyllableId> Members);

/// <summary>
/// Suggests rhyme groups for one verse (Docs/PLAN.md §7), the way the user marks them in the Transcriber: by vowel.
/// A stressed syllable joins the group of its vowel when another syllable with that vowel is sung within
/// <see cref="Options.WindowBeats"/> and the two sound alike enough: same vowel within a bar, or same vowel and coda
/// class, or same vowel at both line ends, or same vowel as the start of a multi-syllable rhyme. Repeating the same
/// word is not a rhyme. Tuned against the user's hand-coloured Transcriber verses. The syllable after each member of a
/// multi-syllable rhyme (dia-<i>mond</i>, is-<i>land</i>) gets a group of its own. Common function words (I, the, like)
/// never start a rhyme. Everything is a suggestion; the app marks the members automatic.
/// </summary>
public static class RhymeSuggester
{
    public sealed record Options
    {
        /// <summary>How far apart (in beats) two syllables can be and still be heard as rhyming: two bars of 4/4.</summary>
        public double WindowBeats { get; init; } = 8;

        /// <summary>Within this many beats (a bar), a shared stressed vowel is enough: assonance (check / death).</summary>
        public double CloseBeats { get; init; } = 4;

        /// <summary>Fewest members a group needs.</summary>
        public int MinimumMembers { get; init; } = 2;
    }

    /// <summary>Words too common to carry a rhyme on their own.</summary>
    internal static readonly ImmutableHashSet<string> FunctionWords = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "a", "an", "the", "i", "i'm", "i'ma", "me", "my", "you", "your", "ya", "he", "she", "it", "it's", "we", "they", "them",
        "his", "her", "its", "our", "their", "us", "to", "of", "in", "on", "at", "by", "for", "from", "with", "as", "is", "am",
        "are", "was", "were", "be", "been", "and", "or", "but", "so", "if", "that", "this", "than", "then", "like", "just",
        "do", "did", "don't", "not", "no", "up", "what", "when", "who", "how", "can", "will", "got", "get", "all", "too",
        "that's", "what's", "there", "where", "these", "those", "some", "an'", "n'", "'n'", "y'all");

    public static IReadOnlyList<RhymeSuggestion> Suggest(IReadOnlyList<RhymeSyllable> syllables, Options? options = null)
    {
        options ??= new Options();
        int n = syllables.Count;
        var member = new bool[n];
        var chainStart = new bool[n];

        for (int i = 0; i < n; i++)
        {
            if (!CanRhyme(syllables[i]))
                continue;
            for (int j = i + 1; j < n && syllables[j].Beat - syllables[i].Beat <= options.WindowBeats; j++)
            {
                if (!CanRhyme(syllables[j]) || syllables[j].WordIndex == syllables[i].WordIndex)
                    continue;
                RhymeSyllable a = syllables[i], b = syllables[j];
                if (a.Sound.Nucleus != b.Sound.Nucleus || SameWord(a, b))
                    continue; // the same word again is repetition (a hook), not a rhyme

                bool chain = Follows(syllables, i, j);
                bool sameCoda = SameCoda(a.Sound, b.Sound);
                bool lineEnds = EndsRhymeSpot(syllables, i) && EndsRhymeSpot(syllables, j);
                bool close = b.Beat - a.Beat <= options.CloseBeats;
                if (!(sameCoda || lineEnds || chain || close))
                    continue;

                member[i] = member[j] = true;
                if (chain)
                    chainStart[i] = chainStart[j] = true;
            }
        }

        var groups = new Dictionary<string, List<SyllableId>>();
        void AddTo(string key, int index)
        {
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = [];
            if (!list.Contains(syllables[index].Id))
                list.Add(syllables[index].Id);
        }

        for (int i = 0; i < n; i++)
        {
            if (!member[i])
                continue;
            string key = syllables[i].Sound.Nucleus;
            AddTo(key, i);
            // The rest of a multi-syllable rhyme: the next syllable of the same word, grouped by what it follows.
            if (chainStart[i] && i + 1 < n && syllables[i + 1].WordIndex == syllables[i].WordIndex && syllables[i + 1].Sound.HasVowel && !member[i + 1])
                AddTo(key + "+", i + 1);
        }

        return [.. groups
            .Where(g => g.Value.Count >= options.MinimumMembers)
            .Select(g => new RhymeSuggestion(g.Key, [.. g.Value]))
            .OrderBy(g => syllables.ToList().FindIndex(s => s.Id == g.Members[0]))];
    }

    private static bool SameWord(RhymeSyllable a, RhymeSyllable b) => string.Equals(Clean(a.Word), Clean(b.Word), StringComparison.OrdinalIgnoreCase);

    private static string Clean(string word) => word.Trim().Trim('(', ')', '"').TrimEnd(',', '.', '!', '?', ';', ':');

    /// <summary>A stressed vowel in a word that isn't a common function word.</summary>
    internal static bool CanRhyme(RhymeSyllable s) =>
        s.Sound.HasVowel && s.Sound.Stress > 0 && !FunctionWords.Contains(Clean(s.Word));

    /// <summary>Codas match when they are the same, or both end in the same class of consonant (nasal, stop, fricative…).</summary>
    internal static bool SameCoda(SyllableSound a, SyllableSound b)
    {
        if (a.Coda.SequenceEqual(b.Coda))
            return true;
        if (a.Coda.IsEmpty || b.Coda.IsEmpty)
            return false;
        return Arpabet.ConsonantClass(a.Coda[0]) == Arpabet.ConsonantClass(b.Coda[0]);
    }

    /// <summary>The syllable ends its line, or is the stressed syllable of a line's last word (fan-<i>tas</i>-tic).</summary>
    private static bool EndsRhymeSpot(IReadOnlyList<RhymeSyllable> syllables, int i)
    {
        int k = i;
        while (k + 1 < syllables.Count && syllables[k + 1].WordIndex == syllables[i].WordIndex)
            k++;
        return syllables[k].EndsLine;
    }

    /// <summary>Both syllables are followed, within their words, by syllables with matching vowels or endings: a two-syllable rhyme.</summary>
    private static bool Follows(IReadOnlyList<RhymeSyllable> syllables, int i, int j)
    {
        if (j + 1 >= syllables.Count || i + 1 == j)
            return false;
        RhymeSyllable a = syllables[i + 1], b = syllables[j + 1];
        if (a.WordIndex != syllables[i].WordIndex || b.WordIndex != syllables[j].WordIndex || !a.Sound.HasVowel || !b.Sound.HasVowel)
            return false;
        return a.Sound.Nucleus == b.Sound.Nucleus || SameCoda(a.Sound, b.Sound);
    }
}
