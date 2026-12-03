namespace Wordrum.Analysis.Beats;

/// <summary>
/// Dynamic-programming beat tracker (Ellis 2007, "Beat Tracking by Dynamic Programming"): finds the beat sequence that
/// lands on strong onsets while keeping every gap close to the tempo's period. Gaps are penalised by
/// <c>tightness × log(gap / period)²</c>, so it follows small drifts but won't jump to another tempo.
/// </summary>
public static class BeatTracker
{
    public const double DefaultTightness = 100;

    /// <summary>Beat positions in envelope frames (fractional: each is refined to the centre of its onset peak).</summary>
    public static double[] Track(float[] envelope, double frameRate, double bpm, double tightness = DefaultTightness)
    {
        int n = envelope.Length;
        double period = frameRate * 60 / bpm;
        if (n < period * 2)
            return [];

        double[] local = Smooth(envelope, period / 32);

        var score = new double[n];
        var previous = new int[n];
        int minGap = Math.Max(1, (int)Math.Round(period / 2)), maxGap = (int)Math.Round(period * 2);
        var penalty = new double[maxGap + 1];
        for (int gap = minGap; gap <= maxGap; gap++)
        {
            double log = Math.Log(gap / period);
            penalty[gap] = tightness * log * log;
        }

        for (int t = 0; t < n; t++)
        {
            double best = 0;
            int from = -1;
            for (int gap = minGap; gap <= maxGap && gap <= t; gap++)
            {
                double candidate = score[t - gap] - penalty[gap];
                if (candidate > best)
                {
                    best = candidate;
                    from = t - gap;
                }
            }
            score[t] = local[t] + best;
            previous[t] = from;
        }

        // End on the last local maximum of the cumulative score that is reasonably strong (as librosa does), so a quiet
        // outro doesn't decide where the chain ends.
        var maxima = new List<int>();
        for (int t = 1; t < n - 1; t++)
        {
            if (score[t] > score[t - 1] && score[t] >= score[t + 1])
                maxima.Add(t);
        }
        if (maxima.Count == 0)
            return [];
        double median = maxima.Select(t => score[t]).Order().ElementAt(maxima.Count / 2);
        int end = maxima.Last(t => score[t] >= median / 2);

        var beats = new List<int>();
        for (int t = end; t >= 0; t = previous[t])
            beats.Add(t);
        beats.Reverse();

        int[] trimmed = TrimQuietEnds(beats, local);
        return trimmed.Select(b => Refine(local, b)).ToArray();
    }

    /// <summary>Drops beats at either end that land on almost nothing (silence or a sparse intro).</summary>
    private static int[] TrimQuietEnds(List<int> beats, double[] local)
    {
        if (beats.Count == 0)
            return [];
        double rms = Math.Sqrt(beats.Average(b => local[b] * local[b]));
        double threshold = rms * 0.5;
        // Judge each beat by the strongest onset in a small neighbourhood, so one soft beat in a busy part isn't cut.
        double Strength(int index)
        {
            double max = 0;
            for (int j = Math.Max(0, index - 2); j <= Math.Min(beats.Count - 1, index + 2); j++)
                max = Math.Max(max, local[beats[j]]);
            return max;
        }
        int first = 0, last = beats.Count - 1;
        while (first < last && Strength(first) < threshold)
            first++;
        while (last > first && Strength(last) < threshold)
            last--;
        return beats.GetRange(first, last - first + 1).ToArray();
    }

    private static double Refine(double[] local, int frame) =>
        frame <= 0 || frame >= local.Length - 1 ? frame : frame + TempoEstimator.ParabolicOffset(local[frame - 1], local[frame], local[frame + 1]);

    private static double[] Smooth(float[] envelope, double sigma)
    {
        int n = envelope.Length;
        var result = new double[n];
        if (sigma < 0.5)
        {
            for (int i = 0; i < n; i++)
                result[i] = envelope[i];
            return result;
        }
        int radius = (int)Math.Ceiling(sigma * 3);
        var kernel = new double[radius * 2 + 1];
        double total = 0;
        for (int k = -radius; k <= radius; k++)
            total += kernel[k + radius] = Math.Exp(-0.5 * k * k / (sigma * sigma));
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int k = -radius; k <= radius; k++)
            {
                int j = i + k;
                if (j >= 0 && j < n)
                    sum += envelope[j] * kernel[k + radius];
            }
            result[i] = sum / total;
        }
        return result;
    }
}
