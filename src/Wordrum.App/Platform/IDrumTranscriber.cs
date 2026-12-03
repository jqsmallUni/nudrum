using Wordrum.Analysis.Drums;
using Wordrum.Audio;
using Wordrum.Core.Platform;

namespace Wordrum.App.Platform;

/// <summary>
/// What a drum transcriber is, for the Drums page's picker: its name, what it is, and the licence of its model, so a
/// model that may not be used commercially is never chosen without the user seeing that.
/// </summary>
/// <param name="Id">A stable id (cache keys and settings use it).</param>
/// <param name="ReportsProgress">False when it can't say how far along it is (the progress bar then just runs).</param>
public sealed record DrumTranscriberInfo(string Id, string Name, string Description, string Licence, bool CommercialUseAllowed, bool ReportsProgress = true);

/// <summary>Where a transcriber can run background work and keep its results between runs.</summary>
/// <param name="ContentHash">Identifies the audio's file; null when it has none (then nothing is cached).</param>
public sealed record DrumTranscriptionContext(IBackgroundRunner Runner, ICacheStore? Cache, string? ContentHash);

/// <summary>
/// Finds drum hits in a recording (Docs/PLAN.md §7, drum transcription). Each implementation is one detector the user
/// can pick on the Drums page: the built-in signal-processing one (<see cref="SignalDrumTranscriber"/>), or a trained
/// model (ADTOF on desktop, through <c>Scripts\transcribe_drums.py</c>). Adding a model, such as one trained on trap
/// drums, means adding another implementation (or another entry in that script), not changing the Drums page.
/// </summary>
public interface IDrumTranscriber
{
    DrumTranscriberInfo Info { get; }

    bool IsAvailable { get; }

    /// <summary>Where it runs, or why it isn't available and how to set it up.</summary>
    string Status { get; }

    /// <summary>
    /// Whether the Drums page should keep only hits that fit the beat's pattern by default (<see cref="DrumPattern"/>):
    /// yes for detectors that hear bleed as hits, no for trained models, whose fills are worth keeping.
    /// </summary>
    bool FollowPatternByDefault { get; }

    /// <summary>The hits, in the audio's own time, sorted by time.</summary>
    Task<IReadOnlyList<DetectedHit>> TranscribeAsync(DecodedAudio audio, DrumTranscriptionContext context,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
