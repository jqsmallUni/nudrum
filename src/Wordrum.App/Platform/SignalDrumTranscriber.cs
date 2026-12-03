using Wordrum.Analysis.Drums;
using Wordrum.Analysis.Dsp;
using Wordrum.Audio;

namespace Wordrum.App.Platform;

/// <summary>
/// The built-in detector (<see cref="DrumDetector"/>): onset peaks labelled by where their energy lands. No model, so
/// it runs everywhere, the browser included, and it's Wordrum's own code.
/// </summary>
public sealed class SignalDrumTranscriber : IDrumTranscriber
{
    public DrumTranscriberInfo Info { get; } = new(
        "signal",
        "Built-in (no model)",
        "Onset peaks labelled kick, snare or hi-hat by where their energy lands. Fast and works everywhere; good on boom-bap drum stems, weak on trap (claps, 808s).",
        "Wordrum's own code",
        CommercialUseAllowed: true);

    public bool IsAvailable => true;

    public string Status => "Built in.";

    public bool FollowPatternByDefault => true;

    public Task<IReadOnlyList<DetectedHit>> TranscribeAsync(DecodedAudio audio, DrumTranscriptionContext context,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        context.Runner.RunAsync<IReadOnlyList<DetectedHit>>(async work =>
        {
            OnsetEnvelopes envelopes = await OnsetEnvelopes.GetAsync(audio, context.Cache, context.ContentHash, work, 0, 0.8);
            IReadOnlyList<DetectedHit> hits = DrumDetector.Detect(audio, envelopes);
            work.ReportProgress(1);
            return hits;
        }, progress, cancellationToken);
}
