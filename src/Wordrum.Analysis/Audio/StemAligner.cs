using Wordrum.Audio;

namespace Wordrum.Analysis.Audio;

/// <summary>
/// Finds how a separated stem lines up with the mix (Docs/PLAN.md §7.1): separators sometimes pad or trim the start.
/// Cross-correlates the two files' onset envelopes, coarsely at 10 ms over ±<c>maxSeconds</c>, then at 1 ms around
/// the best match. The result is the stem's offset: the stem's sound at <c>t + offset</c> is the mix's sound at <c>t</c>.
/// </summary>
public static class StemAligner
{
    private const double CoarseHop = 0.010;
    private const double FineHop = 0.001;
    private const double CoarseWindowSeconds = 90;
    private const double FineWindowSeconds = 30;

    public static double FindOffset(DecodedAudio mix, DecodedAudio stem, double maxSeconds = 2)
    {
        double coarse = BestLag(Onsets(mix, CoarseHop, CoarseWindowSeconds + maxSeconds), Onsets(stem, CoarseHop, CoarseWindowSeconds + maxSeconds),
            (int)Math.Ceiling(maxSeconds / CoarseHop), 0) * CoarseHop;

        float[] fineMix = Onsets(mix, FineHop, FineWindowSeconds + maxSeconds);
        float[] fineStem = Onsets(stem, FineHop, FineWindowSeconds + maxSeconds);
        int centre = (int)Math.Round(coarse / FineHop);
        int fine = BestLag(fineMix, fineStem, (int)Math.Round(CoarseHop * 2 / FineHop), centre);
        return fine * FineHop;
    }

    /// <summary>The lag in <c>[centre − range, centre + range]</c> maximising Σ mix[i]·stem[i + lag], normalised by overlap.</summary>
    private static int BestLag(float[] mix, float[] stem, int range, int centre)
    {
        int best = centre;
        double bestScore = double.NegativeInfinity;
        for (int lag = centre - range; lag <= centre + range; lag++)
        {
            double sum = 0, mixEnergy = 0, stemEnergy = 0;
            int from = Math.Max(0, -lag), to = Math.Min(mix.Length, stem.Length - lag);
            for (int i = from; i < to; i++)
            {
                float a = mix[i], b = stem[i + lag];
                sum += a * b;
                mixEnergy += a * a;
                stemEnergy += b * b;
            }
            double score = mixEnergy > 0 && stemEnergy > 0 ? sum / Math.Sqrt(mixEnergy * stemEnergy) : 0;
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }
        return best;
    }

    /// <summary>A rising-energy envelope: per hop, how much louder it got than the hop before.</summary>
    private static float[] Onsets(DecodedAudio audio, double hopSeconds, double windowSeconds)
    {
        int hop = Math.Max(1, (int)Math.Round(audio.SampleRate * hopSeconds));
        long frames = Math.Min(audio.FrameCount, (long)(windowSeconds * audio.SampleRate));
        int count = (int)(frames / hop);
        var envelope = new float[count];
        int channels = audio.Channels;
        float[] samples = audio.Samples;
        for (int h = 0; h < count; h++)
        {
            double energy = 0;
            long start = (long)h * hop * channels, end = start + (long)hop * channels;
            for (long i = start; i < end; i++)
                energy += samples[i] * samples[i];
            envelope[h] = (float)Math.Sqrt(energy / (hop * channels));
        }
        var onsets = new float[count];
        for (int h = 1; h < count; h++)
            onsets[h] = Math.Max(0, envelope[h] - envelope[h - 1]);
        return onsets;
    }
}
