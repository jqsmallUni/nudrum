namespace Wordrum.Audio;

/// <summary>Min/max/RMS over fixed-size bins of frames, with all channels combined.</summary>
public sealed class PeakLevel(int framesPerBin, float[] min, float[] max, float[] rms)
{
    public int FramesPerBin { get; } = framesPerBin;
    public int BinCount => Min.Length;
    public float[] Min { get; } = min;
    public float[] Max { get; } = max;
    public float[] Rms { get; } = rms;
}

/// <summary>
/// Waveform summaries at several zoom levels, so the waveform lane draws quickly at any zoom (Docs/PLAN.md §7.2).
/// Each level is built from the one below, so building costs one pass over the samples.
/// </summary>
public sealed class PeakPyramid
{
    // 32 keeps the waveform off the raw samples until about a second fills the screen; it costs ~4 MB for a 4-minute song.
    public static readonly IReadOnlyList<int> DefaultBinSizes = [32, 128, 512, 2048, 8192];

    private PeakPyramid(int sampleRate, long frameCount, IReadOnlyList<PeakLevel> levels)
    {
        SampleRate = sampleRate;
        FrameCount = frameCount;
        Levels = levels;
    }

    public int SampleRate { get; }
    public long FrameCount { get; }
    public IReadOnlyList<PeakLevel> Levels { get; }

    /// <param name="binSizes">Ascending; each must be a multiple of the one before.</param>
    public static PeakPyramid Build(DecodedAudio audio, IReadOnlyList<int>? binSizes = null)
    {
        binSizes ??= DefaultBinSizes;
        for (int i = 1; i < binSizes.Count; i++)
        {
            if (binSizes[i] % binSizes[i - 1] != 0)
                throw new ArgumentException("Each bin size must be a multiple of the previous one.", nameof(binSizes));
        }

        var levels = new List<PeakLevel> { BuildBase(audio, binSizes[0]) };
        for (int i = 1; i < binSizes.Count; i++)
            levels.Add(Combine(levels[^1], binSizes[i] / binSizes[i - 1]));

        return new PeakPyramid(audio.SampleRate, audio.FrameCount, levels);
    }

    /// <summary>The coarsest level whose bins are no wider than <paramref name="framesPerPixel"/>, or null when even the finest is too coarse.</summary>
    public PeakLevel? LevelFor(double framesPerPixel)
    {
        PeakLevel? best = null;
        foreach (PeakLevel level in Levels)
        {
            if (level.FramesPerBin <= framesPerPixel)
                best = level;
        }
        return best;
    }

    private static PeakLevel BuildBase(DecodedAudio audio, int framesPerBin)
    {
        int channels = audio.Channels;
        long frames = audio.FrameCount;
        int bins = (int)((frames + framesPerBin - 1) / framesPerBin);
        var min = new float[bins];
        var max = new float[bins];
        var rms = new float[bins];
        float[] samples = audio.Samples;

        for (int b = 0; b < bins; b++)
        {
            long start = (long)b * framesPerBin * channels;
            long end = Math.Min(start + (long)framesPerBin * channels, samples.LongLength);
            float lo = 0, hi = 0;
            double sumSquares = 0;
            for (long i = start; i < end; i++)
            {
                float s = samples[i];
                if (s < lo) lo = s;
                if (s > hi) hi = s;
                sumSquares += s * s;
            }
            min[b] = lo;
            max[b] = hi;
            rms[b] = end > start ? (float)Math.Sqrt(sumSquares / (end - start)) : 0;
        }

        return new PeakLevel(framesPerBin, min, max, rms);
    }

    private static PeakLevel Combine(PeakLevel source, int factor)
    {
        int bins = (source.BinCount + factor - 1) / factor;
        var min = new float[bins];
        var max = new float[bins];
        var rms = new float[bins];

        for (int b = 0; b < bins; b++)
        {
            int start = b * factor;
            int end = Math.Min(start + factor, source.BinCount);
            float lo = 0, hi = 0;
            double sumSquares = 0;
            for (int i = start; i < end; i++)
            {
                lo = Math.Min(lo, source.Min[i]);
                hi = Math.Max(hi, source.Max[i]);
                sumSquares += source.Rms[i] * source.Rms[i];
            }
            min[b] = lo;
            max[b] = hi;
            rms[b] = (float)Math.Sqrt(sumSquares / (end - start));
        }

        return new PeakLevel(source.FramesPerBin * factor, min, max, rms);
    }
}
