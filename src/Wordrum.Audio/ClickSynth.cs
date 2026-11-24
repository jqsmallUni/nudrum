namespace Wordrum.Audio;

/// <summary>
/// Mixes metronome clicks into an interleaved buffer. Platform-neutral, so every <see cref="IAudioOutput"/>
/// sounds the same. A click is a short decaying sine: higher for accented beats.
/// </summary>
public sealed class ClickSynth
{
    public const double ClickSeconds = 0.03;

    private readonly int sampleRate;
    private readonly float[] normalClick;
    private readonly float[] accentClick;

    public ClickSynth(int sampleRate)
    {
        this.sampleRate = sampleRate;
        normalClick = Render(sampleRate, 1500);
        accentClick = Render(sampleRate, 2500);
    }

    public float Gain { get; set; } = 1f;

    /// <summary>Adds every click that overlaps frames <c>[startFrame, startFrame + frameCount)</c> into <paramref name="buffer"/>.</summary>
    public void Mix(Span<float> buffer, int channels, long startFrame, IReadOnlyList<Click> clicks)
    {
        int frameCount = buffer.Length / channels;
        long endFrame = startFrame + frameCount;
        int clickFrames = normalClick.Length;

        for (int c = FirstClickEndingAfter(clicks, startFrame - clickFrames); c < clicks.Count; c++)
        {
            long clickStart = (long)Math.Round(clicks[c].Seconds * sampleRate);
            if (clickStart >= endFrame)
                break;

            float[] wave = clicks[c].Accent ? accentClick : normalClick;
            long from = Math.Max(clickStart, startFrame);
            long to = Math.Min(clickStart + clickFrames, endFrame);
            for (long frame = from; frame < to; frame++)
            {
                float sample = wave[frame - clickStart] * Gain;
                int offset = (int)(frame - startFrame) * channels;
                for (int ch = 0; ch < channels; ch++)
                    buffer[offset + ch] += sample;
            }
        }
    }

    private int FirstClickEndingAfter(IReadOnlyList<Click> clicks, long frame)
    {
        int lo = 0, hi = clicks.Count;
        double seconds = (double)frame / sampleRate;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (clicks[mid].Seconds < seconds) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static float[] Render(int sampleRate, double frequency)
    {
        var wave = new float[(int)(ClickSeconds * sampleRate)];
        for (int i = 0; i < wave.Length; i++)
        {
            double t = (double)i / sampleRate;
            wave[i] = (float)(Math.Sin(2 * Math.PI * frequency * t) * Math.Exp(-t * 150));
        }
        return wave;
    }
}
