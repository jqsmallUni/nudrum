using Wordrum.Analysis.Drums;
using Wordrum.Analysis.Dsp;
using Wordrum.Audio;

namespace Wordrum.Analysis.Tests;

public class DrumDetectorTests
{
    private const int Rate = 44100;
    private const double Bpm = 100, FirstDownbeat = 0.5;
    private const int Bars = 6;

    private static double Eighth => 30 / Bpm;

    // Eighths of the bar each drum plays on: a boom-bap pattern with hats on every eighth, so hats also play under the
    // kicks and snares.
    private static readonly int[] KickEighths = [0, 5], SnareEighths = [2, 6], HatEighths = [0, 1, 2, 3, 4, 5, 6, 7];

    /// <summary>
    /// A synthetic drum stem: a kick (a falling 60 Hz thump), a snare (low-passed noise over a 180 Hz body) and a hat
    /// (high-passed noise, short and quieter).
    /// </summary>
    private static DecodedAudio Stem()
    {
        var samples = new float[(int)((FirstDownbeat + Bars * 8 * Eighth + 1.5) * Rate)];
        var noise = new Random(11);
        for (int k = 0; k < Bars * 8; k++)
        {
            int start = (int)Math.Round((FirstDownbeat + k * Eighth) * Rate);
            int e = k % 8;
            if (KickEighths.Contains(e))
                for (int i = 0; i < Rate; i++) // long enough to die away: a sudden end would click
                    samples[start + i] += (float)(Math.Sin(2 * Math.PI * (55 + 60 * Math.Exp(-i / (Rate * 0.03))) * i / Rate) * Math.Exp(-i / (Rate * 0.12)));
            if (SnareEighths.Contains(e))
            {
                double low = 0;
                for (int i = 0; i < Rate / 2; i++)
                {
                    low += 0.2 * (noise.NextDouble() * 2 - 1 - low); // one-pole low-pass, about 1.5 kHz
                    double body = 0.4 * Math.Sin(2 * Math.PI * 180 * i / Rate);
                    samples[start + i] += (float)((1.5 * low + body) * Math.Exp(-i / (Rate * 0.06)));
                }
            }
            if (HatEighths.Contains(e))
            {
                double previous = 0;
                for (int i = 0; i < Rate / 8; i++)
                {
                    double n = noise.NextDouble() * 2 - 1;
                    samples[start + i] += (float)(0.25 * (n - previous) * Math.Exp(-i / (Rate * 0.015))); // a first difference: mostly highs
                    previous = n;
                }
            }
        }
        return new DecodedAudio(Rate, 1, samples);
    }

    /// <summary>The eighths of the loop (0 = the first downbeat) a drum was detected on; fails on a hit off the eighths.</summary>
    private static List<int> Eighths(IEnumerable<DetectedHit> hits, DetectedDrum drum) =>
    [
        .. hits.Where(h => h.Drum == drum).Select(h =>
        {
            double at = (h.Seconds - FirstDownbeat) / Eighth;
            Assert.True(Math.Abs(at - Math.Round(at)) * Eighth < 0.03, $"{drum} at {h.Seconds:0.000} s is off the grid");
            return (int)Math.Round(at);
        })
    ];

    private static List<int> Expected(int[] eighthsOfBar) => [.. Enumerable.Range(0, Bars * 8).Where(k => eighthsOfBar.Contains(k % 8))];

    [Fact]
    public async Task Kicks_snares_and_hats_are_told_apart_and_land_on_their_eighths()
    {
        DecodedAudio stem = Stem();
        OnsetEnvelopes envelopes = await OnsetEnvelopes.ComputeAsync(stem);

        IReadOnlyList<DetectedHit> hits = DrumDetector.Detect(stem, envelopes);

        Assert.Equal(Expected(KickEighths), Eighths(hits, DetectedDrum.Kick));
        Assert.Equal(Expected(SnareEighths), Eighths(hits, DetectedDrum.Snare));
        // Hats on their own and under kicks; under a snare the snare's own rattle hides them (a known limit).
        Assert.Equal(Expected([0, 1, 3, 4, 5, 7]), Eighths(hits, DetectedDrum.HiHat));
        Assert.All(hits, h => Assert.InRange(h.Velocity, 0.2f, 1f));
    }

    [Fact]
    public async Task Without_enough_hats_to_compare_kicks_get_no_hats()
    {
        DecodedAudio stem = Stem();
        OnsetEnvelopes envelopes = await OnsetEnvelopes.ComputeAsync(stem);

        IReadOnlyList<DetectedHit> hits = DrumDetector.Detect(stem, envelopes, new DrumDetector.Options { HatsToCompare = 1000 });

        Assert.Equal(Expected([1, 3, 4, 7]), Eighths(hits, DetectedDrum.HiHat));
    }

    [Fact]
    public async Task Silence_has_no_hits()
    {
        var silence = new DecodedAudio(Rate, 1, new float[Rate * 3]);
        Assert.Empty(DrumDetector.Detect(silence, await OnsetEnvelopes.ComputeAsync(silence)));
    }
}
