namespace Wordrum.Core.Time;

/// <param name="FirstBeatSeconds">Where the fitted beat line puts the first tap.</param>
/// <param name="LastBeatSeconds">Where the fitted beat line puts the last tap.</param>
public readonly record struct TapEstimate(double Bpm, double FirstBeatSeconds, double LastBeatSeconds, int TapCount);

/// <summary>
/// Estimates tempo and phase from taps on the audio clock. Fits a straight line through the taps rather than
/// averaging the gaps, so one sloppy tap barely moves the result. A long pause starts a new run of taps.
/// </summary>
public sealed class TapTempo
{
    public const int MinimumTaps = 4;
    public const double ResetAfterSeconds = 2.0;

    private readonly List<double> taps = [];

    public int Count => taps.Count;

    public void Tap(double seconds)
    {
        if (taps.Count > 0 && (seconds - taps[^1] > ResetAfterSeconds || seconds <= taps[^1]))
            taps.Clear();
        taps.Add(seconds);
    }

    public void Reset() => taps.Clear();

    /// <summary>Null until there are <see cref="MinimumTaps"/> taps.</summary>
    public TapEstimate? Estimate()
    {
        int n = taps.Count;
        if (n < MinimumTaps)
            return null;

        // Least squares for tap[i] = intercept + i * period.
        double meanI = (n - 1) / 2.0;
        double meanT = taps.Average();
        double covariance = 0, variance = 0;
        for (int i = 0; i < n; i++)
        {
            covariance += (i - meanI) * (taps[i] - meanT);
            variance += (i - meanI) * (i - meanI);
        }

        double period = covariance / variance;
        if (period <= 0)
            return null;

        double intercept = meanT - period * meanI;
        return new TapEstimate(60 / period, intercept, intercept + period * (n - 1), n);
    }
}
