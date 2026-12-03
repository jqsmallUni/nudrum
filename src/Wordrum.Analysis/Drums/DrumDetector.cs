using Wordrum.Analysis.Dsp;
using Wordrum.Audio;

namespace Wordrum.Analysis.Drums;

/// <summary>
/// Which drum a detected hit is (Docs/PLAN.md §7, drum transcription). The built-in detector finds the first three;
/// trained models can find more (ADTOF also toms and cymbals; a trap model, claps).
/// </summary>
public enum DetectedDrum
{
    Kick,
    Snare,
    HiHat,
    Tom,
    Cymbal,
    Clap
}

/// <summary>A detected drum hit: when (seconds, in the analysed audio's time), which drum, and how hard (0..1).</summary>
public readonly record struct DetectedHit(double Seconds, DetectedDrum Drum, float Velocity);

/// <summary>
/// Finds kick, snare and hi-hat hits in a drum recording (a drum stem, ideally) (Docs/PLAN.md §7). Hits are peaks of
/// the full-band onset envelope, plus strong low-band peaks the full band missed (kicks with no click); each is then labelled by where its new energy lands, measured on the spectrum just
/// after the onset against just before it: a hit with a good share below 150 Hz is a kick, else one with more energy
/// above 2 kHz than in 150 Hz–2 kHz is a hi-hat, else a snare. Hats often play with kicks, and the kick then wins the
/// label, so a kick also gets a hat when it has a good part of a typical hat's energy above 6 kHz (a kick's own click
/// reaches 2–6 kHz but little higher).
/// </summary>
/// <remarks>
/// Labelling by band share rather than picking peaks in each band separately: drums leak into each other's bands (a
/// kick's click is loud in the snare's band, a snare's rattle in the hat's), so per-band peaks fire on the same hit
/// twice. Tested on Demucs drum stems of the verse clips, where hits sat on the 16th grid in the expected places
/// (snares on 2 and 4, hats on the 8ths). On a full mix the labels are much less reliable.
/// </remarks>
public static class DrumDetector
{
    public sealed record Options
    {
        /// <summary>The least full-band envelope peak (in the envelope's standard deviations) that counts as a hit.</summary>
        public double Threshold { get; init; } = 1.5;

        /// <summary>
        /// The least low-band envelope peak that is a hit too, even when the full band barely moves: a kick with no click
        /// (an 808, a soft thump) under loud hats.
        /// </summary>
        public double LowThreshold { get; init; } = 2.0;

        /// <summary>The shortest time between two hits.</summary>
        public double GapSeconds { get; init; } = 0.045;

        /// <summary>The share of a hit's new energy below 150 Hz that makes it a kick.</summary>
        public double KickLowShare { get; init; } = 0.3;

        /// <summary>A kick's energy above 6 kHz, against the song's typical hat's, that makes it a hat too.</summary>
        public double HatUnderKickRatio { get; init; } = 0.4;

        /// <summary>Hats needed before hats under kicks are looked for (the typical hat needs to be known).</summary>
        public int HatsToCompare { get; init; } = 8;
    }

    private const double LowTopHz = 150, MidTopHz = 2000, HighBottomHz = 6000;
    private const int FramesAfter = 4, FramesBefore = 3;

    /// <summary>A hit's new energy below 150 Hz, 150 Hz–2 kHz, 2–6 kHz and above 6 kHz.</summary>
    private readonly record struct Hit(double Seconds, double Low, double Mid, double Presence, double High)
    {
        public double Top => Presence + High;
        public double Total => Low + Mid + Top;
    }

    /// <summary>
    /// Detects the hits in <paramref name="audio"/>. <paramref name="envelopes"/> must be the audio's own onset
    /// envelopes (from <see cref="OnsetEnvelopes.GetAsync"/>, so they come from the cache when they can).
    /// </summary>
    public static IReadOnlyList<DetectedHit> Detect(DecodedAudio audio, OnsetEnvelopes envelopes, Options? options = null)
    {
        Options o = options ?? new Options();
        int gap = Math.Max(1, (int)Math.Round(o.GapSeconds * envelopes.FrameRate));
        List<int> peaks = Peaks(envelopes[OnsetBand.Full], o.Threshold, gap);
        List<int> lowOnly = [.. Peaks(envelopes[OnsetBand.Low], o.LowThreshold, gap).Where(f => !peaks.Any(p => Math.Abs(p - f) <= gap))];
        peaks = [.. peaks.Concat(lowOnly).Order()];
        if (peaks.Count == 0)
            return [];

        var spectra = new HitSpectra(audio, envelopes.FrameRate);
        var hits = new List<(Hit Hit, DetectedDrum Drum)>();
        foreach (int f in peaks)
        {
            Hit hit = spectra.At(f);
            if (hit.Total <= 0)
                continue;
            DetectedDrum drum = hit.Low >= o.KickLowShare * hit.Total ? DetectedDrum.Kick
                : hit.Top > hit.Mid ? DetectedDrum.HiHat
                : DetectedDrum.Snare;
            hits.Add((hit, drum));
        }

        // Hats under kicks, against the song's typical hat.
        double[] hatHighs = [.. hits.Where(h => h.Drum == DetectedDrum.HiHat).Select(h => h.Hit.High).Order()];
        var all = new List<(Hit Hit, DetectedDrum Drum)>(hits);
        if (hatHighs.Length >= o.HatsToCompare)
        {
            double typical = hatHighs[hatHighs.Length / 2];
            all.AddRange(hits.Where(h => h.Drum == DetectedDrum.Kick && h.Hit.High >= o.HatUnderKickRatio * typical)
                .Select(h => (h.Hit, DetectedDrum.HiHat)));
        }

        var result = new List<DetectedHit>();
        foreach (DetectedDrum drum in Enum.GetValues<DetectedDrum>())
            result.AddRange(WithVelocity([.. all.Where(h => h.Drum == drum).Select(h => h.Hit)], drum));
        result.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Drum.CompareTo(b.Drum));
        return result;
    }

    /// <summary>The energy in a drum's own band: kick below 150 Hz, snare 150 Hz and up, hat above 2 kHz.</summary>
    private static double Own(Hit hit, DetectedDrum drum) => drum switch
    {
        DetectedDrum.Kick => hit.Low,
        DetectedDrum.Snare => hit.Mid + hit.Top,
        _ => hit.Top
    };

    /// <summary>Velocity from the hit's energy in its own band: the drum's loud hits (its 90th percentile) are 1, at least 0.2.</summary>
    private static IEnumerable<DetectedHit> WithVelocity(List<Hit> hits, DetectedDrum drum)
    {
        if (hits.Count == 0)
            yield break;
        double[] energies = [.. hits.Select(h => Own(h, drum)).Order()];
        double loud = Math.Max(energies[(int)(0.9 * (energies.Length - 1))], 1e-12);
        foreach (Hit h in hits)
            yield return new DetectedHit(h.Seconds, drum, (float)Math.Clamp(Math.Sqrt(Own(h, drum) / loud), 0.2, 1));
    }

    /// <summary>Frames that are the highest within <paramref name="gap"/> either side and at least <paramref name="threshold"/>.</summary>
    internal static List<int> Peaks(float[] envelope, double threshold, int gap)
    {
        var peaks = new List<int>();
        for (int f = 0; f < envelope.Length; f++)
        {
            float v = envelope[f];
            if (v < threshold)
                continue;
            bool highest = true;
            for (int g = Math.Max(0, f - gap); g <= Math.Min(envelope.Length - 1, f + gap) && highest; g++)
                highest = g == f || envelope[g] < v || (envelope[g] == v && g > f);
            if (highest)
                peaks.Add(f);
        }
        return peaks;
    }

    /// <summary>
    /// The new energy at an onset frame, per band: the power spectrum's average over the frames from the onset on,
    /// less its average over the frames just before (bins that got quieter count as nothing).
    /// </summary>
    private sealed class HitSpectra
    {
        private readonly float[] mono;
        private readonly int hop, size, bins, lowTop, midTop, highBottom;
        private readonly double frameRate;
        private readonly double[] window, re, im, magnitudes, before, after;
        private readonly Fft fft;

        public HitSpectra(DecodedAudio audio, double frameRate)
        {
            this.frameRate = frameRate;
            mono = Mono(audio);
            hop = Math.Max(1, (int)Math.Round(audio.SampleRate / frameRate));
            size = 1 << (int)Math.Ceiling(Math.Log2(hop * 4));
            bins = size / 2 + 1;
            double binHz = (double)audio.SampleRate / size;
            lowTop = Math.Clamp((int)Math.Round(LowTopHz / binHz), 1, bins);
            midTop = Math.Clamp((int)Math.Round(MidTopHz / binHz), lowTop, bins);
            highBottom = Math.Clamp((int)Math.Round(HighBottomHz / binHz), midTop, bins);
            fft = new Fft(size);
            window = new double[size];
            for (int i = 0; i < size; i++)
                window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size);
            re = new double[size];
            im = new double[size];
            magnitudes = new double[bins];
            before = new double[bins];
            after = new double[bins];
        }

        public Hit At(int frame)
        {
            Average(frame, FramesAfter, after);
            Average(frame - FramesBefore, FramesBefore, before);
            double low = 0, mid = 0, presence = 0, high = 0;
            for (int k = 1; k < bins; k++)
            {
                double gain = after[k] - before[k];
                if (gain <= 0)
                    continue;
                if (k < lowTop)
                    low += gain;
                else if (k < midTop)
                    mid += gain;
                else if (k < highBottom)
                    presence += gain;
                else
                    high += gain;
            }
            return new Hit(frame / frameRate, low, mid, presence, high);
        }

        /// <summary>The mean power spectrum of <paramref name="count"/> frames from <paramref name="first"/> (centred on frame × hop, as the envelopes are).</summary>
        private void Average(int first, int count, double[] into)
        {
            Array.Clear(into);
            for (int f = first; f < first + count; f++)
            {
                int start = f * hop - size / 2;
                for (int i = 0; i < size; i++)
                {
                    int s = start + i;
                    re[i] = s >= 0 && s < mono.Length ? mono[s] * window[i] : 0;
                    im[i] = 0;
                }
                fft.Magnitudes(re, im, magnitudes);
                for (int k = 0; k < bins; k++)
                    into[k] += magnitudes[k] * magnitudes[k] / count;
            }
        }

        private static float[] Mono(DecodedAudio audio)
        {
            if (audio.Channels == 1)
                return audio.Samples;
            int channels = audio.Channels;
            var mono = new float[audio.Samples.Length / channels];
            for (int i = 0; i < mono.Length; i++)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++)
                    sum += audio.Samples[i * channels + c];
                mono[i] = sum / channels;
            }
            return mono;
        }
    }
}
