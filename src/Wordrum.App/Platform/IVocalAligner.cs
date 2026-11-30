using Wordrum.Audio;

namespace Wordrum.App.Platform;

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

    /// <param name="vocal">The vocal (a stem, or the mix when there is none).</param>
    /// <param name="words">The verse's words in sung order, each as its syllables' spellings.</param>
    /// <returns>One start time per syllable (seconds, in the vocal's time), null where the aligner found none.</returns>
    Task<IReadOnlyList<double?>> AlignAsync(DecodedAudio vocal, double fromSeconds, double toSeconds,
        IReadOnlyList<IReadOnlyList<string>> words, CancellationToken cancellationToken = default);
}
