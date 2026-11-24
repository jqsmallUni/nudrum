using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Time;

public class TapTempoTests
{
    [Fact]
    public void Needs_four_taps()
    {
        var tap = new TapTempo();
        tap.Tap(1.0);
        tap.Tap(1.5);
        tap.Tap(2.0);

        Assert.Null(tap.Estimate());
    }

    [Fact]
    public void Fits_tempo_and_phase_despite_jitter()
    {
        var tap = new TapTempo();
        double[] jitter = [0.01, -0.012, 0.008, -0.005, 0.011, -0.009, 0.004, -0.007];
        for (int i = 0; i < jitter.Length; i++)
            tap.Tap(2.0 + i * 0.6 + jitter[i]); // 100 BPM from 2.0 s

        TapEstimate estimate = tap.Estimate()!.Value;
        Assert.InRange(estimate.Bpm, 99, 101);
        Assert.InRange(estimate.FirstBeatSeconds, 1.99, 2.01);
        Assert.Equal(8, estimate.TapCount);
    }

    [Fact]
    public void A_long_pause_starts_a_new_run()
    {
        var tap = new TapTempo();
        foreach (double t in new[] { 0.0, 0.5, 1.0, 1.5 })
            tap.Tap(t);

        tap.Tap(10.0);

        Assert.Equal(1, tap.Count);
    }

    [Fact]
    public void Tapping_backwards_in_time_starts_a_new_run()
    {
        var tap = new TapTempo();
        tap.Tap(5.0);
        tap.Tap(5.5);
        tap.Tap(1.0); // the user seeked back

        Assert.Equal(1, tap.Count);
    }
}
