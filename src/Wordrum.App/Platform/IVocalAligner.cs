using Wordrum.Audio;
using Wordrum.Core.Platform;

namespace Wordrum.App.Platform;

/// <summary>
/// What the aligner found: which of the offered lines the vocal sings (<see cref="FirstLine"/> to
/// <see cref="LastLine"/>, indexes into the lines it was given) and when each of their syllables starts.
/// </summary>
/// <param name="Starts">One time per syllable of the chosen lines, in order (seconds in the vocal's time); null where none was found.</param>
/// <param name="Doubtful">Per syllable, whether the aligner wasn't sure of it (worth checking by ear); null when it doesn't say.</param>
public sealed record VocalAlignment(int FirstLine, int LastLine, IReadOnlyList<double?> Starts, IReadOnlyList<bool>? Doubtful = null);

/// <summary>
/// Where the aligner may keep the speech model's output for a vocal (the slow part), so aligning the same window
/// again, after fixing a few syllables say, skips it. <paramref name="ContentHash"/> identifies the vocal's file.
/// </summary>
/// <summary>
/// A syllable whose time the user fixed: syllable <paramref name="Syllable"/> of line <paramref name="Line"/> (of the
/// lines given) is sung at <paramref name="Seconds"/> (in the vocal's time). The aligner keeps it there and aligns the
/// rest around it, so a mistake can't pull syllables past it.
/// </summary>
public sealed record AlignmentAnchor(int Line, int Syllable, double Seconds);

public sealed record AlignmentCache(ICacheStore Store, string? ContentHash);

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
    /// <param name="anchors">Syllables the user fixed, which stay where they are.</param>
    /// <param name="cache">Where to keep the model's output between runs; null to always run the model.</param>
    Task<VocalAlignment> AlignAsync(DecodedAudio vocal, double fromSeconds, double toSeconds,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> lines, IReadOnlyList<int> firstLines, IReadOnlyList<int> lastLines,
        IReadOnlyList<AlignmentAnchor>? anchors = null, AlignmentCache? cache = null, CancellationToken cancellationToken = default);
}
