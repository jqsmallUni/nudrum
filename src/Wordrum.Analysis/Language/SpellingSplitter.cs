namespace Wordrum.Analysis.Language;

/// <summary>
/// Splits a word's spelling into syllables, for the text shown on screen: "opportunity" → op-por-tu-ni-ty. Works from
/// vowel groups, with the usual English rules (silent final e, -ed, -le, consonant digraphs kept together). It is a
/// heuristic: the user corrects splits with '-' in the lyrics, and corrections are remembered in the word list.
/// </summary>
public static class SpellingSplitter
{
    private static readonly string[] Digraphs = ["ch", "sh", "th", "ph", "wh", "gh", "ck", "qu", "ng"];

    /// <summary>How many syllables the spelling suggests, for words the dictionary doesn't know.</summary>
    public static int CountSyllables(string word) => Math.Max(1, VowelGroups(word.ToLowerInvariant()).Count);

    /// <summary>
    /// The spelling in <paramref name="count"/> pieces, or null when the word has too few letters. Non-letters
    /// (apostrophes) stay with the letters beside them.
    /// </summary>
    public static string[]? Split(string word, int count)
    {
        if (count <= 1)
            return [word];
        string lower = word.ToLowerInvariant();
        List<(int Start, int End)> groups = VowelGroups(lower);
        // A "silent" ending that is really sung ("hun-dred", "ti-red") when the count says so.
        if (groups.Count < count)
            groups = VowelGroups(lower, silentEndings: false);
        // A syllable with no vowel letter: "did-n't", "could-n't".
        if (groups.Count < count && lower.EndsWith("n't", StringComparison.Ordinal) && lower.Length > 3)
            groups.Add((lower.Length - 3, lower.Length - 3));

        // Too many vowel groups: merge from the end ("creature" has ea, u, e).
        while (groups.Count > count)
        {
            int k = groups.Count - 2;
            groups[k] = (groups[k].Start, groups[k + 1].End);
            groups.RemoveAt(k + 1);
        }

        // Too few: split a group of two or more vowels ("idea", "create"), longest first.
        while (groups.Count < count)
        {
            int best = -1;
            for (int g = 0; g < groups.Count; g++)
            {
                if (groups[g].End - groups[g].Start >= 2 && (best < 0 || groups[g].End - groups[g].Start > groups[best].End - groups[best].Start))
                    best = g;
            }
            if (best < 0)
                return null;
            (int s, int e) = groups[best];
            groups[best] = (s, s + 1);
            groups.Insert(best + 1, (s + 1, e));
        }

        // A boundary between each pair of groups, in the consonants between them.
        var cuts = new List<int>();
        for (int g = 0; g + 1 < groups.Count; g++)
            cuts.Add(groups[g + 1].Start == groups[g + 1].End
                ? groups[g + 1].Start                        // a vowelless syllable takes no consonants before it
                : Boundary(lower, groups[g].End, groups[g + 1].Start));

        var pieces = new string[count];
        int from = 0;
        for (int i = 0; i < cuts.Count; i++)
        {
            pieces[i] = word[from..cuts[i]];
            from = cuts[i];
        }
        pieces[^1] = word[from..];
        return pieces.Any(p => p.Length == 0) ? null : pieces;
    }

    /// <summary>Where to cut the consonants between <paramref name="from"/> and <paramref name="to"/> (exclusive).</summary>
    private static int Boundary(string word, int from, int to)
    {
        int consonants = to - from;
        if (consonants <= 0)
            return to;                 // vowel-vowel: i-de-a
        if (consonants == 1)
            // V-CV (ta-ble), but x and a w that closes a vowel stay behind: ex-it, draw-als, pow-er (not a-way).
            return word[from] == 'x' || (word[from] == 'w' && from >= 2) ? to : from;
        // Keep a digraph or "le" together with the following vowel/syllable where it starts the cluster's tail.
        string tail2 = word.Substring(to - 2, 2);
        if (Digraphs.Contains(tail2) && consonants == 2)
            return tail2 is "ck" or "ng" or "gh" ? to : to - 2; // pock-et, sing-er; but fa-ther
        if (to < word.Length && word[to - 1] == 'l' && word[to] == 'e' && to + 1 == word.Length)
            return to - 2;             // ta-ble, lit-tle
        // VC-CV (hap-py, win-ter), without cutting through a digraph (with-draw, ath-lete).
        string head2 = word.Substring(from, 2);
        return Digraphs.Contains(head2) && head2 is not "qu" && consonants > 2 ? from + 2 : from + 1;
    }

    private static List<(int Start, int End)> VowelGroups(string word, bool silentEndings = true)
    {
        var groups = new List<(int Start, int End)>();
        for (int i = 0; i < word.Length; i++)
        {
            if (!IsVowel(word, i))
                continue;
            int start = i;
            while (i + 1 < word.Length && IsVowel(word, i + 1))
                i++;
            groups.Add((start, i + 1));
        }

        // Silent endings: "make", "jumped", "cakes" (but not "table", "wanted", "boxes" or a lone vowel like "the").
        if (silentEndings && groups.Count > 1)
        {
            (int s, int e) = groups[^1];
            bool lastIsE = e - s == 1 && word[s] == 'e';
            bool silentE = lastIsE && s == word.Length - 1 && !(s >= 2 && word[s - 1] == 'l' && !IsVowel(word, s - 2));
            bool silentEd = lastIsE && s == word.Length - 2 && word[^1] == 'd' && s >= 1 && word[s - 1] is not ('t' or 'd');
            bool silentEs = lastIsE && s == word.Length - 2 && word[^1] == 's' && s >= 1 && word[s - 1] is not ('s' or 'x' or 'z' or 'h' or 'c' or 'g');
            if (silentE || silentEd || silentEs)
                groups.RemoveAt(groups.Count - 1);
        }
        return groups;
    }

    private static bool IsVowel(string word, int i)
    {
        char c = word[i];
        if (c is 'a' or 'e' or 'i' or 'o' or 'u')
            return true;
        // y is a vowel unless it starts the word or follows another vowel ("yes", "play").
        return c == 'y' && i > 0 && !(word[i - 1] is 'a' or 'e' or 'i' or 'o' or 'u');
    }
}
