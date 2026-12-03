using System.Collections.Immutable;
using Wordrum.Analysis.Dsp;
using Wordrum.Audio;
using Wordrum.Core.Platform;
using Wordrum.Core.Time;

namespace Wordrum.Analysis.Beats;

/// <summary>
/// A proposed beat grid (Docs/PLAN.md §7): every section is <c>Source.Auto</c>. The app applies it as one undoable edit
/// that replaces only automatic sections. <see cref="Candidates"/> lists other tempos worth trying, such as half or
/// double time.
/// </summary>
public sealed record BeatGridProposal(
    ImmutableArray<BeatSection> Sections,
    double Bpm,
    IReadOnlyList<TempoCandidate> Candidates,
    ImmutableArray<double> BeatSeconds)
{
    public bool IsEmpty => Sections.IsDefaultOrEmpty;
}

/// <summary>
/// Finds the beat grid of a recording: onset envelopes → tempo candidates → beat tracking → a grid of steady-tempo
/// sections with their downbeats. Keep the <see cref="BeatAnalysis"/> to try another tempo without recomputing the envelopes.
/// </summary>
public static class BeatDetector
{
    /// <summary>The expensive part, kept so <see cref="Propose"/> can be re-run at another tempo instantly.</summary>
    public sealed record BeatAnalysis(OnsetEnvelopes Envelopes, IReadOnlyList<TempoCandidate> Candidates, double DurationSeconds);

    /// <param name="cache">Where the onset envelopes (the slow part) are kept between runs, keyed by <paramref name="contentHash"/>.</param>
    public static async ValueTask<BeatAnalysis> AnalyseAsync(DecodedAudio audio, IWorkContext? work = null, ICacheStore? cache = null, string? contentHash = null)
    {
        OnsetEnvelopes envelopes = await OnsetEnvelopes.GetAsync(audio, cache, contentHash, work, 0, 0.9);
        IReadOnlyList<TempoCandidate> candidates = TempoEstimator.Estimate(envelopes[OnsetBand.Full], envelopes.FrameRate);
        work?.ReportProgress(1);
        return new BeatAnalysis(envelopes, candidates, audio.DurationSeconds);
    }

    public static async ValueTask<BeatGridProposal> DetectAsync(DecodedAudio audio, IWorkContext? work = null) =>
        Propose(await AnalyseAsync(audio, work));

    /// <summary>
    /// Tracks beats at <paramref name="bpm"/> (the best candidate when null) and fits a grid to them, with each downbeat
    /// moved by <paramref name="downbeatShift"/> beats from the detected one.
    /// </summary>
    public static BeatGridProposal Propose(BeatAnalysis analysis, double? bpm = null, int numerator = TempoMap.DefaultNumerator, int downbeatShift = 0)
    {
        double target = bpm ?? analysis.Candidates[0].Bpm;
        OnsetEnvelopes envelopes = analysis.Envelopes;
        double[] frames = BeatTracker.Track(envelopes[OnsetBand.Full], envelopes.FrameRate, target);
        double[] seconds = frames.Select(envelopes.SecondsAt).ToArray();
        IReadOnlyList<BeatSection> sections = GridFitter.Fit(seconds, envelopes, analysis.DurationSeconds, numerator, downbeatShift);
        double measured = sections.Count == 0 ? target : sections.MaxBy(s => s.Bars)!.Bpm;
        return new BeatGridProposal([.. sections], measured, analysis.Candidates, [.. seconds]);
    }
}
