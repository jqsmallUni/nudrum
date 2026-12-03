namespace Wordrum.Analysis.Beats;

/// <summary>A tempo the music could be at. <see cref="Strength"/> is relative: the best candidate has 1.</summary>
public readonly record struct TempoCandidate(double Bpm, double Strength);

/// <summary>
/// Estimates tempo from an onset envelope: its autocorrelation, weighted towards 120 BPM by a log-normal prior one
/// octave wide (as in Ellis 2007), with peaks refined to a fraction of a frame. Only a starting point: the beat tracker
/// follows the beats and <see cref="GridFitter"/> measures the tempo from them.
/// </summary>
public static class TempoEstimator
{
    public const double MinimumBpm = 50;
    public const double MaximumBpm = 220;
    public const double PriorCentreBpm = 120;
    public const double PriorOctaves = 1.0;

    /// <summary>Ranked candidates, best first. The best one's half and double tempo are always included when in range.</summary>
    public static IReadOnlyList<TempoCandidate> Estimate(float[] envelope, double frameRate, int maxCandidates = 6)
    {
        int n = envelope.Length;
        int minLag = Math.Max(1, (int)Math.Floor(frameRate * 60 / MaximumBpm));
        int maxLag = Math.Min(n - 1, (int)Math.Ceiling(frameRate * 60 / MinimumBpm));
        if (maxLag <= minLag + 2)
            return [new TempoCandidate(PriorCentreBpm, 1)];

        // Autocorrelation at every lag up to twice the slowest tempo's period, normalised by overlap.
        int lagCount = Math.Min(n - 1, maxLag * 2 + 2);
        var acf = new double[lagCount + 1];
        for (int lag = 1; lag <= lagCount; lag++)
        {
            double sum = 0;
            for (int i = lag; i < n; i++)
                sum += envelope[i] * envelope[i - lag];
            acf[lag] = sum / (n - lag);
        }

        var weighted = new double[maxLag + 2];
        for (int lag = minLag; lag <= maxLag + 1 && lag <= lagCount; lag++)
            weighted[lag] = acf[lag] * Prior(frameRate * 60 / lag);

        var peaks = new List<TempoCandidate>();
        for (int lag = minLag + 1; lag <= maxLag && lag + 1 < weighted.Length; lag++)
        {
            if (weighted[lag] <= 0 || weighted[lag] < weighted[lag - 1] || weighted[lag] < weighted[lag + 1])
                continue;
            double refined = lag + ParabolicOffset(acf[lag - 1], acf[lag], acf[lag + 1]);
            peaks.Add(new TempoCandidate(frameRate * 60 / refined, weighted[lag]));
        }
        if (peaks.Count == 0)
            return [new TempoCandidate(PriorCentreBpm, 1)];

        peaks.Sort((a, b) => b.Strength.CompareTo(a.Strength));
        double top = peaks[0].Strength;
        var ranked = peaks.Take(maxCandidates).Select(p => p with { Strength = p.Strength / top }).ToList();

        // Half and double time are the tracker's most common mistake, so always offer them.
        foreach (double factor in new[] { 0.5, 2.0 })
        {
            double bpm = ranked[0].Bpm * factor;
            if (bpm < MinimumBpm || bpm > MaximumBpm || ranked.Any(c => Math.Abs(Math.Log2(c.Bpm / bpm)) < 0.03))
                continue;
            double lag = frameRate * 60 / bpm;
            int i = (int)Math.Round(lag);
            double strength = i >= 1 && i <= lagCount ? Math.Max(0, acf[i] * Prior(bpm)) / top : 0;
            ranked.Add(new TempoCandidate(bpm, strength));
        }
        return ranked;
    }

    private static double Prior(double bpm)
    {
        double octaves = Math.Log2(bpm / PriorCentreBpm) / PriorOctaves;
        return Math.Exp(-0.5 * octaves * octaves);
    }

    /// <summary>Where the peak of a parabola through three equally spaced points lies, relative to the middle one.</summary>
    internal static double ParabolicOffset(double left, double centre, double right)
    {
        double denominator = left - 2 * centre + right;
        return Math.Abs(denominator) < 1e-12 ? 0 : Math.Clamp(0.5 * (left - right) / denominator, -0.5, 0.5);
    }
}
