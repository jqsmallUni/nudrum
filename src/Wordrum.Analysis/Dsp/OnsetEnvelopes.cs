using Wordrum.Audio;
using Wordrum.Core.Platform;

namespace Wordrum.Analysis.Dsp;

/// <summary>Frequency bands with their own onset envelope (Docs/PLAN.md §7).</summary>
public enum OnsetBand
{
    /// <summary>Every bin: the beat tracker's input.</summary>
    Full,

    /// <summary>Below about 150 Hz: kick and bass, used to find downbeats.</summary>
    Low,

    /// <summary>About 150 Hz–2 kHz: snare body and voice.</summary>
    Mid,

    /// <summary>Above about 6 kHz: hats and cymbals.</summary>
    High
}

/// <summary>
/// Spectral-flux onset envelopes of a recording, one per <see cref="OnsetBand"/>, at <see cref="FrameRate"/> frames
/// per second (a hop of about 11.6 ms). Each value says how much louder the band got since the previous frame, on a
/// log-magnitude spectrum, with the local mean removed and scaled so the song's typical onset is about 1.
/// </summary>
public sealed class OnsetEnvelopes
{
    public const double HopSeconds = 0.0116;
    public const double LowBandTopHz = 150;
    public const double MidBandTopHz = 2000;
    public const double HighBandBottomHz = 6000;

    /// <summary>Changes whenever the envelopes' values would change, so cached copies stop matching (§7.2).</summary>
    public const int AlgorithmVersion = 1;

    private const int FramesPerChunk = 512;

    private readonly float[][] bands;

    private OnsetEnvelopes(double frameRate, float[][] bands)
    {
        FrameRate = frameRate;
        this.bands = bands;
    }

    /// <summary>Envelope frames per second.</summary>
    public double FrameRate { get; }

    public int FrameCount => bands[0].Length;

    public float[] this[OnsetBand band] => bands[(int)band];

    public double SecondsAt(double frame) => frame / FrameRate;

    public double FrameAt(double seconds) => seconds * FrameRate;

    /// <summary>For tests and cached copies: wraps envelopes computed elsewhere.</summary>
    public static OnsetEnvelopes FromBands(double frameRate, float[] full, float[] low, float[] mid, float[] high) =>
        new(frameRate, [full, low, mid, high]);

    /// <summary>The cache key of the envelopes of the audio with this content hash, or null when it has none.</summary>
    public static CacheKey? CacheKeyFor(string? contentHash, DecodedAudio audio) =>
        CacheKey.InputsOf(contentHash) is { } inputs
            ? new CacheKey("onsets", inputs,
                CacheKey.HashOf(FormattableString.Invariant($"{audio.SampleRate}|{audio.Channels}|{audio.FrameCount}|{HopSeconds}|{LowBandTopHz}|{MidBandTopHz}|{HighBandBottomHz}")),
                AlgorithmVersion)
            : null;

    /// <summary>The envelopes as a cache entry (<see cref="Wordrum.Core.Persistence.CacheBlob"/>).</summary>
    public byte[] ToCacheBlob() => Wordrum.Core.Persistence.CacheBlob.Write([FrameRate], bands);

    /// <summary>Envelopes read back from <see cref="ToCacheBlob"/>, or null when the entry isn't one.</summary>
    public static OnsetEnvelopes? FromCacheBlob(ReadOnlySpan<byte> bytes) =>
        Wordrum.Core.Persistence.CacheBlob.Read(bytes) is ({ Length: 1 } scalars, { Length: 4 } arrays) && arrays.All(a => a.Length == arrays[0].Length)
            ? new OnsetEnvelopes(scalars[0], arrays)
            : null;

    /// <summary>
    /// The envelopes from the cache when they're there, otherwise computed (and then cached). With no cache or no
    /// content hash, just computed.
    /// </summary>
    public static async ValueTask<OnsetEnvelopes> GetAsync(DecodedAudio audio, ICacheStore? cache, string? contentHash,
        IWorkContext? work = null, double progressFrom = 0, double progressTo = 1)
    {
        CacheKey? key = cache is null ? null : CacheKeyFor(contentHash, audio);
        CancellationToken token = work?.CancellationToken ?? default;
        if (key is { } hit && await cache!.TryReadAsync(hit, token) is { } bytes && FromCacheBlob(bytes) is { } cached)
        {
            work?.ReportProgress(progressTo);
            return cached;
        }
        OnsetEnvelopes envelopes = await ComputeAsync(audio, work, progressFrom, progressTo);
        if (key is { } miss)
            await cache!.WriteAsync(miss, envelopes.ToCacheBlob(), token);
        return envelopes;
    }

    public static async ValueTask<OnsetEnvelopes> ComputeAsync(DecodedAudio audio, IWorkContext? work = null, double progressFrom = 0, double progressTo = 1)
    {
        int rate = audio.SampleRate;
        int hop = Math.Max(1, (int)Math.Round(rate * HopSeconds));
        int size = 1 << (int)Math.Ceiling(Math.Log2(hop * 4)); // ≈ 46 ms window at 44.1 kHz (2048 samples)
        var fft = new Fft(size);
        int binCount = size / 2 + 1;
        double binHz = (double)rate / size;
        int lowTop = Math.Clamp((int)Math.Round(LowBandTopHz / binHz), 1, binCount);
        int midTop = Math.Clamp((int)Math.Round(MidBandTopHz / binHz), lowTop, binCount);
        int highBottom = Math.Clamp((int)Math.Round(HighBandBottomHz / binHz), midTop, binCount);

        double[] window = new double[size];
        for (int i = 0; i < size; i++)
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size);

        float[] mono = Mono(audio);
        int frames = (int)(mono.Length / hop) + 1;
        float[][] raw = [new float[frames], new float[frames], new float[frames], new float[frames]];

        double[] re = new double[size], im = new double[size], magnitudes = new double[binCount];
        double[] previous = new double[binCount], current = new double[binCount];
        for (int f = 0; f < frames; f++)
        {
            if (f % FramesPerChunk == 0 && work is not null)
            {
                work.ReportProgress(progressFrom + (progressTo - progressFrom) * f / frames);
                await work.YieldAsync();
            }

            // Frames are centred on f × hop, padding with silence at both ends.
            int start = f * hop - size / 2;
            for (int i = 0; i < size; i++)
            {
                int s = start + i;
                re[i] = s >= 0 && s < mono.Length ? mono[s] * window[i] : 0;
                im[i] = 0;
            }
            fft.Magnitudes(re, im, magnitudes);
            for (int k = 0; k < binCount; k++)
                current[k] = Math.Log(1 + 1000 * magnitudes[k]);

            if (f > 0)
            {
                double low = 0, mid = 0, high = 0, full = 0;
                for (int k = 1; k < binCount; k++)
                {
                    double rise = current[k] - previous[k];
                    if (rise <= 0)
                        continue;
                    full += rise;
                    if (k < lowTop)
                        low += rise;
                    else if (k < midTop)
                        mid += rise;
                    else if (k >= highBottom)
                        high += rise;
                }
                raw[0][f] = (float)full;
                raw[1][f] = (float)low;
                raw[2][f] = (float)mid;
                raw[3][f] = (float)high;
            }
            (previous, current) = (current, previous);
        }

        double frameRate = (double)rate / hop;
        for (int b = 0; b < raw.Length; b++)
            Normalise(raw[b], (int)Math.Round(frameRate)); // a one-second running mean
        work?.ReportProgress(progressTo);
        return new OnsetEnvelopes(frameRate, raw);
    }

    private static float[] Mono(DecodedAudio audio)
    {
        if (audio.Channels == 1)
            return audio.Samples;
        int channels = audio.Channels;
        long frames = audio.FrameCount;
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

    /// <summary>Subtracts a running mean (keeping only peaks above the local level), then scales to unit standard deviation.</summary>
    private static void Normalise(float[] envelope, int window)
    {
        int n = envelope.Length;
        if (n == 0)
            return;
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++)
            prefix[i + 1] = prefix[i] + envelope[i];
        var result = new float[n];
        int half = Math.Max(1, window / 2);
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(n, i + half + 1);
            double mean = (prefix[b] - prefix[a]) / (b - a);
            result[i] = (float)Math.Max(0, envelope[i] - mean);
        }

        double sumSquares = 0;
        for (int i = 0; i < n; i++)
            sumSquares += result[i] * result[i];
        double deviation = Math.Sqrt(sumSquares / n);
        for (int i = 0; i < n; i++)
            envelope[i] = deviation > 1e-9 ? (float)(result[i] / deviation) : 0;
    }
}
