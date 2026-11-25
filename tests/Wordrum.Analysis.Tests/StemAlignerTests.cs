using Wordrum.Analysis.Audio;
using Wordrum.Audio;

namespace Wordrum.Analysis.Tests;

public class StemAlignerTests
{
    // Short noise bursts at irregular times, like drum hits.
    private static float[] Hits(int sampleRate, double seconds, double delay, int seed)
    {
        var random = new Random(seed);
        var samples = new float[(int)(seconds * sampleRate)];
        double t = 0.3;
        var noise = new Random(99);
        while (t < seconds - 1)
        {
            int start = (int)((t + delay) * sampleRate);
            for (int i = 0; i < sampleRate / 50 && start + i < samples.Length; i++)
                samples[start + i] += (float)((noise.NextDouble() * 2 - 1) * Math.Exp(-i / (sampleRate / 200.0)));
            t += 0.15 + random.NextDouble() * 0.4;
        }
        return samples;
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(-0.137)]
    [InlineData(1.5)]
    public void Finds_the_padding_a_separator_added(double padding)
    {
        const int rate = 8000;
        var mix = new DecodedAudio(rate, 1, Hits(rate, 20, 0, seed: 1));
        var stem = new DecodedAudio(rate, 1, Hits(rate, 22, padding, seed: 1)); // the same hits, shifted

        double offset = StemAligner.FindOffset(mix, stem);

        Assert.Equal(padding, offset, 3);
    }
}
