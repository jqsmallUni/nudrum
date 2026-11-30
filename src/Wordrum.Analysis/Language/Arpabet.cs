namespace Wordrum.Analysis.Language;

/// <summary>CMUdict's phoneme symbols (ARPAbet). Vowels carry a stress digit in the dictionary: 0, 1 or 2.</summary>
public static class Arpabet
{
    public static readonly IReadOnlySet<string> Vowels = new HashSet<string>(StringComparer.Ordinal)
    {
        "AA", "AE", "AH", "AO", "AW", "AY", "EH", "ER", "EY", "IH", "IY", "OW", "OY", "UH", "UW"
    };

    public static readonly IReadOnlySet<string> Consonants = new HashSet<string>(StringComparer.Ordinal)
    {
        "B", "CH", "D", "DH", "F", "G", "HH", "JH", "K", "L", "M", "N", "NG", "P", "R", "S", "SH", "T", "TH", "V", "W", "Y", "Z", "ZH"
    };

    /// <summary>Every phoneme, for the sound editor's chips.</summary>
    public static IEnumerable<string> All => Consonants.Concat(Vowels).Order(StringComparer.Ordinal);

    /// <summary>"AA1" → ("AA", 1); "K" → ("K", null).</summary>
    public static (string Symbol, int? Stress) Split(string phoneme)
    {
        char last = phoneme.Length > 0 ? phoneme[^1] : ' ';
        return char.IsDigit(last) ? (phoneme[..^1], last - '0') : (phoneme, null);
    }

    public static bool IsVowel(string phoneme) => Vowels.Contains(Split(phoneme).Symbol);

    /// <summary>
    /// How a consonant is made: nasal (M N NG), stop (P B T D K G), fricative (F V TH DH S Z SH ZH HH), affricate
    /// (CH JH), liquid (L R) or glide (W Y). Endings in the same class are heard as slant rhymes (time / mine).
    /// </summary>
    public static string ConsonantClass(string consonant) => consonant switch
    {
        "M" or "N" or "NG" => "nasal",
        "P" or "B" or "T" or "D" or "K" or "G" => "stop",
        "F" or "V" or "TH" or "DH" or "S" or "Z" or "SH" or "ZH" or "HH" => "fricative",
        "CH" or "JH" => "affricate",
        "L" or "R" => "liquid",
        "W" or "Y" => "glide",
        _ => consonant
    };

    // Consonant clusters English allows at the start of a syllable (beyond single consonants other than NG).
    // Used to split the consonants between two vowels: the next syllable takes the longest legal onset.
    private static readonly HashSet<string> LegalClusters = new(StringComparer.Ordinal)
    {
        "P R", "P L", "B R", "B L", "T R", "D R", "K R", "K L", "G R", "G L", "F R", "F L", "TH R", "SH R",
        "S P", "S T", "S K", "S M", "S N", "S L", "S W", "S F", "T W", "D W", "K W", "G W", "TH W",
        "P Y", "B Y", "F Y", "V Y", "M Y", "K Y", "HH Y", "G Y",
        "S P R", "S P L", "S T R", "S K R", "S K W", "S K Y", "S P Y"
    };

    public static bool IsLegalOnset(IReadOnlyList<string> consonants) => consonants.Count switch
    {
        0 => true,
        1 => consonants[0] != "NG",
        _ => LegalClusters.Contains(string.Join(' ', consonants))
    };
}
