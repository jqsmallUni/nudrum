namespace Wordrum.Analysis.Language;

/// <summary>One sound as people see it: its IPA symbol and an everyday example word, the letters for the sound highlighted.</summary>
/// <param name="Arpabet">The stored symbol (no stress digit).</param>
/// <param name="Unstressed">The reduced form a vowel takes without stress: ə (AH) and ɚ (ER).</param>
public sealed record SoundInfo(string Arpabet, string Ipa, string Before, string Letters, string After, bool IsVowel, bool Unstressed = false)
{
    public string Example => Before + Letters + After;
}

/// <summary>
/// Shows sounds in IPA (General American) instead of ARPAbet. Sounds are still stored as CMUdict's ARPAbet, which maps
/// one-to-one; only the unstressed schwa (ə) and unstressed r-vowel (ɚ) depend on stress.
/// </summary>
public static class Ipa
{
    /// <summary>Consonants in a natural order: stops, affricates, fricatives, nasals, approximants.</summary>
    public static readonly IReadOnlyList<SoundInfo> Consonants =
    [
        new("P", "p", "", "p", "en", false), new("B", "b", "", "b", "at", false),
        new("T", "t", "", "t", "op", false), new("D", "d", "", "d", "og", false),
        new("K", "k", "", "c", "at", false), new("G", "ɡ", "", "g", "o", false),
        new("CH", "tʃ", "", "ch", "ip", false), new("JH", "dʒ", "", "j", "am", false),
        new("F", "f", "", "f", "ish", false), new("V", "v", "", "v", "an", false),
        new("TH", "θ", "", "th", "in", false), new("DH", "ð", "", "th", "is", false),
        new("S", "s", "", "s", "un", false), new("Z", "z", "", "z", "oo", false),
        new("SH", "ʃ", "", "sh", "ip", false), new("ZH", "ʒ", "mea", "s", "ure", false),
        new("HH", "h", "", "h", "at", false),
        new("M", "m", "", "m", "an", false), new("N", "n", "", "n", "et", false), new("NG", "ŋ", "si", "ng", "", false),
        new("L", "l", "", "l", "eg", false), new("R", "r", "", "r", "ed", false),
        new("Y", "j", "", "y", "es", false), new("W", "w", "", "w", "et", false)
    ];

    /// <summary>Vowels from front to back, then the r-vowel and the glides.</summary>
    public static readonly IReadOnlyList<SoundInfo> Vowels =
    [
        new("IY", "i", "s", "ee", "", true), new("IH", "ɪ", "s", "i", "t", true),
        new("EY", "eɪ", "d", "ay", "", true), new("EH", "ɛ", "b", "e", "d", true),
        new("AE", "æ", "c", "a", "t", true), new("AA", "ɑ", "f", "a", "ther", true),
        new("AO", "ɔ", "s", "aw", "", true), new("OW", "oʊ", "g", "o", "", true),
        new("UH", "ʊ", "p", "u", "t", true), new("UW", "u", "bl", "ue", "", true),
        new("AH", "ʌ", "c", "u", "p", true), new("AH", "ə", "", "a", "bout", true, Unstressed: true),
        new("ER", "ɝ", "b", "ir", "d", true), new("ER", "ɚ", "butt", "er", "", true, Unstressed: true),
        new("AY", "aɪ", "m", "y", "", true), new("AW", "aʊ", "n", "ow", "", true), new("OY", "ɔɪ", "b", "oy", "", true)
    ];

    private static readonly Dictionary<string, SoundInfo> ByArpabet =
        Consonants.Concat(Vowels).Where(s => !s.Unstressed).ToDictionary(s => s.Arpabet, StringComparer.Ordinal);

    public static SoundInfo? Info(string arpabet) => ByArpabet.GetValueOrDefault(Arpabet.Split(arpabet).Symbol);

    /// <summary>The sound as shown at this stress: unstressed AH and ER are the schwas ə and ɚ.</summary>
    public static SoundInfo? Info(string arpabet, int stress)
    {
        string symbol = Arpabet.Split(arpabet).Symbol;
        return stress == 0 && symbol is "AH" or "ER"
            ? Vowels.First(v => v.Arpabet == symbol && v.Unstressed)
            : Info(symbol);
    }

    /// <summary>The IPA for one ARPAbet sound; unstressed AH and ER become ə and ɚ.</summary>
    public static string Of(string arpabet, int stress = 1)
    {
        if (arpabet.Length == 0)
            return "";
        string symbol = Arpabet.Split(arpabet).Symbol;
        if (stress == 0 && symbol == "AH")
            return "ə";
        if (stress == 0 && symbol == "ER")
            return "ɚ";
        return ByArpabet.TryGetValue(symbol, out SoundInfo? info) ? info.Ipa : symbol.ToLowerInvariant();
    }

    /// <summary>A syllable in IPA, e.g. "blɑk".</summary>
    public static string Of(SyllableSound sound) =>
        string.Concat(sound.Onset.Select(p => Of(p)).Append(Of(sound.Nucleus, sound.Stress)).Concat(sound.Coda.Select(p => Of(p))));

    /// <summary>A word in IPA with stress and syllable marks: "ˈsʌn.sɛt".</summary>
    public static string Of(IReadOnlyList<SyllableSound> syllables) =>
        string.Concat(syllables.Select((s, i) => (s.Stress == 1 ? "ˈ" : s.Stress == 2 ? "ˌ" : i > 0 ? "." : "") + Of(s)));
}
