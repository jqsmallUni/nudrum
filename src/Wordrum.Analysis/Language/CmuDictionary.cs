using System.IO.Compression;

namespace Wordrum.Analysis.Language;

/// <summary>
/// The CMU Pronouncing Dictionary (~135,000 words): each word's phonemes with lexical stress. Loaded once, on first
/// use, from the embedded copy (a few hundred milliseconds); thread-safe after that.
/// </summary>
public sealed class CmuDictionary
{
    private const string Resource = "Wordrum.Analysis.cmudict.dict.gz";

    private static readonly Lazy<CmuDictionary> Shared = new(() => Load(OpenEmbedded()));

    private readonly Dictionary<string, List<string[]>> entries;

    private CmuDictionary(Dictionary<string, List<string[]>> entries) => this.entries = entries;

    /// <summary>The bundled dictionary.</summary>
    public static CmuDictionary Default => Shared.Value;

    public int Count => entries.Count;

    /// <summary>All pronunciations of a lower-case word, most common first; empty when unknown.</summary>
    public IReadOnlyList<string[]> Lookup(string word) =>
        entries.TryGetValue(word, out List<string[]>? found) ? found : [];

    /// <summary>Reads CMUdict's text format: <c>word PH1 PH2 …</c>, variants as <c>word(2)</c>, comments after <c>#</c>.</summary>
    public static CmuDictionary Load(Stream text)
    {
        var entries = new Dictionary<string, List<string[]>>(140_000, StringComparer.Ordinal);
        using var reader = new StreamReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            int comment = line.IndexOf('#');
            if (comment >= 0)
                line = line[..comment];
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            string word = parts[0];
            int variant = word.IndexOf('(');
            if (variant > 0)
                word = word[..variant];
            if (!entries.TryGetValue(word, out List<string[]>? list))
                entries[word] = list = [];
            list.Add(parts[1..]);
        }
        return new CmuDictionary(entries);
    }

    private static Stream OpenEmbedded()
    {
        Stream compressed = typeof(CmuDictionary).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The embedded dictionary '{Resource}' is missing.");
        return new GZipStream(compressed, CompressionMode.Decompress);
    }
}
