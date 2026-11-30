using Wordrum.Audio;

namespace Wordrum.App.Platform;

/// <summary>
/// What the aligner found: which of the offered lines the vocal sings (<see cref="FirstLine"/> to
/// <see cref="LastLine"/>, indexes into the lines it was given) and when each of their syllables starts.
/// </summary>
/// <param name="Starts">One time per syllable of the chosen lines, in order (seconds in the vocal's time); null where none was found.</param>
public sealed record VocalAlignment(int FirstLine, int LastLine, IReadOnlyList<double?> Starts);

/// <summary>
/// Finds when each syllable of a verse starts in a vocal recording (Docs/PLAN.md §7, syllable alignment), by forced
/// alignment with a speech model. Desktop runs it with the Python environment Demucs is installed in; the browser
/// has none.
/// </summary>
public interface IVocalAligner
{
    bool IsAvailable { get; }

    /// <summary>Where the aligner runs, or why it isn't available and how to set it up.</summary>
    string Status { get; }

    /// <summary>
    /// Aligns lyrics lines to the vocal between two times. Every pair of a first line from <paramref name="firstLines"/>
    /// and a last line from <paramref name="lastLines"/> is tried, and the lines the vocal most likely sings win.
    /// </summary>
    /// <param name="vocal">The vocal (a stem, or the mix when there is none).</param>
    /// <param name="lines">Lines in order, each its words, each word its syllables' spellings.</param>
    Task<VocalAlignment> AlignAsync(DecodedAudio vocal, double fromSeconds, double toSeconds,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> lines, IReadOnlyList<int> firstLines, IReadOnlyList<int> lastLines,
        CancellationToken cancellationToken = default);
}
