using Wordrum.Analysis.Dsp;
using Wordrum.Audio;

namespace Wordrum.Analysis.Audio;

/// <summary>
/// Finds how a separated stem lines up with the mix (Docs/PLAN.md §7.1): separators sometimes pad or trim the start.
/// A stem is part of the mix (mix = vocals + drums + …), so their waveforms correlate best at the true offset. The
/// search cross-correlates the waveforms at about 4 kHz over the first minute (by FFT, across ±<c>maxSeconds</c>),
/// then refines to the sample at the full rate. The result is the stem's offset: the stem's sound at
/// <c>t + offset</c> is the mix's sound at <c>t</c>.
/// <para>
/// The earlier version correlated onset envelopes, which is right for drums but was 40–60 ms out for vocals, whose
/// onsets are swamped by the drums in the mix.
/// </para>
/// </summary>
public static class StemAligner
{
    private const int CoarseRate = 4000;
    private const double WindowSeconds = 60;
    private const double FineWindowSeconds = 20;

    public static double FindOffset(DecodedAudio mix, DecodedAudio stem, double maxSeconds = 2)
    {
        // ---- Coarse: FFT cross-correlation at ~4 kHz ----
        int factor = Math.Max(1, mix.SampleRate / CoarseRate);
        double coarseRate = (double)mix.SampleRate / factor;
        float[] x = Downsample(mix, factor, WindowSeconds);
        float[] y = Downsample(stem, Math.Max(1, stem.SampleRate / CoarseRate), WindowSeconds + maxSeconds);
        int maxLag = (int)Math.Ceiling(maxSeconds * coarseRate);
        int coarse = BestLagByFft(x, y, maxLag);

        // ---- Fine: direct correlation at the full rate, around the coarse lag ----
        if (stem.SampleRate != mix.SampleRate)
            return coarse / coarseRate;
        float[] fx = Mono(mix, FineWindowSeconds);
        float[] fy = Mono(stem, FineWindowSeconds + maxSeconds);
        int centre = coarse * factor;
        int best = centre;
        double bestScore = double.NegativeInfinity;
        for (int lag = centre - factor * 2; lag <= centre + factor * 2; lag++)
        {
            double score = Correlation(fx, fy, lag);
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }
        return (double)best / mix.SampleRate;
    }

    /// <summary>The lag in [−maxLag, maxLag] maximising Σ x[i]·y[i + lag] / overlap, by FFT.</summary>
    private static int BestLagByFft(float[] x, float[] y, int maxLag)
    {
        int size = 1;
        while (size < x.Length + y.Length + maxLag)
            size <<= 1;
        var fft = new Fft(size);
        double[] xr = new double[size], xi = new double[size], yr = new double[size], yi = new double[size];
        for (int i = 0; i < x.Length; i++)
            xr[i] = x[i];
        for (int i = 0; i < y.Length; i++)
            yr[i] = y[i];
        fft.Forward(xr, xi);
        fft.Forward(yr, yi);

        // R = conj(X)·Y; inverse via conj(FFT(conj(R))).
        for (int k = 0; k < size; k++)
        {
            double re = xr[k] * yr[k] + xi[k] * yi[k];
            double im = xr[k] * yi[k] - xi[k] * yr[k];
            xr[k] = re;
            xi[k] = -im;
        }
        fft.Forward(xr, xi); // xr[lag mod size] is now size × Σ x[i]·y[i + lag]

        int best = 0;
        double bestScore = double.NegativeInfinity;
        for (int lag = -maxLag; lag <= maxLag; lag++)
        {
            int overlap = Math.Min(x.Length, y.Length - lag) - Math.Max(0, -lag);
            if (overlap <= 0)
                continue;
            double score = xr[((lag % size) + size) % size] / overlap;
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }
        return best;
    }

    private static double Correlation(float[] x, float[] y, int lag)
    {
        double sum = 0;
        int from = Math.Max(0, -lag), to = Math.Min(x.Length, y.Length - lag);
        for (int i = from; i < to; i++)
            sum += x[i] * y[i + lag];
        return to > from ? sum / (to - from) : double.NegativeInfinity;
    }

    /// <summary>Mono, averaged over blocks of <paramref name="factor"/> samples (a crude low-pass, plenty for alignment).</summary>
    private static float[] Downsample(DecodedAudio audio, int factor, double seconds)
    {
        float[] mono = Mono(audio, seconds);
        var result = new float[mono.Length / factor];
        for (int i = 0; i < result.Length; i++)
        {
            float sum = 0;
            for (int k = 0; k < factor; k++)
                sum += mono[i * factor + k];
            result[i] = sum / factor;
        }
        return result;
    }

    private static float[] Mono(DecodedAudio audio, double seconds)
    {
        long frames = Math.Min(audio.FrameCount, (long)(seconds * audio.SampleRate));
        int channels = audio.Channels;
        var mono = new float[frames];
        float[] samples = audio.Samples;
        for (long i = 0; i < frames; i++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
                sum += samples[i * channels + c];
            mono[i] = sum / channels;
        }
        return mono;
    }
}
