using Wordrum.Analysis.Dsp;
using Wordrum.Core;
using Wordrum.Core.Time;

namespace Wordrum.Analysis.Beats;

/// <summary>
/// Turns tracked beat times into beat sections (Docs/PLAN.md §3). Each run of beats that lies on one steady grid
/// (within <see cref="ToleranceSeconds"/>) becomes a section; the run ends where the beats stop fitting it, at a pause
/// or a tempo change. A beat the tracker missed or doubled doesn't end a run: every beat is numbered by where it falls
/// on the run's grid, not by counting. Each section's tempo and downbeat come from a least-squares fit, so they are far
/// more precise than any one beat.
/// </summary>
public static class GridFitter
{
    public const double ToleranceSeconds = 0.035;

    /// <summary>A run shorter than this is noise, not a section.</summary>
    public const int MinimumBeats = 16;

    /// <summary>Beats in a row that miss the grid before the run ends (about two bars).</summary>
    public const int MaximumMisses = 8;

    /// <summary>The longest stretch of missing beats a run can bridge.</summary>
    public const int MaximumSkippedBeats = 4;

    /// <param name="downbeatShift">Beats to move every detected downbeat by (the user's correction when it chose beat 3).</param>
    public static IReadOnlyList<BeatSection> Fit(IReadOnlyList<double> beatSeconds, OnsetEnvelopes envelopes, double durationSeconds, int numerator = 4, int downbeatShift = 0)
    {
        var sections = new List<BeatSection>();
        foreach (Run run in FindRuns(beatSeconds))
        {
            (double start, double period) = run.Line();
            if (!(period > 0) || 60 / period < TempoMap.MinimumBpm || 60 / period > TempoMap.MaximumBpm)
                continue;
            int beats = run.LastIndex + 1;
            int phase = ((DownbeatPhase(start, period, beats, envelopes, numerator) + downbeatShift) % numerator + numerator) % numerator;
            int bars = (beats - phase) / numerator;
            if (bars < 1)
                continue;
            sections.Add(new BeatSection(start + phase * period, period, numerator, TempoMap.DefaultDenominator, bars, Source.Auto));
        }
        return Extend(sections, durationSeconds);
    }

    /// <summary>Beats that lie on one steady grid: each is (its number on the grid, its time).</summary>
    internal sealed class Run
    {
        private double n, sumX, sumY, sumXX, sumXY;

        public Run(double firstSeconds, double period)
        {
            InitialPeriod = period;
            Add(0, firstSeconds);
        }

        public double InitialPeriod { get; }

        public int LastIndex { get; private set; }

        public int Count => (int)n;

        public void Add(int index, double seconds)
        {
            n++;
            sumX += index;
            sumY += seconds;
            sumXX += (double)index * index;
            sumXY += index * seconds;
            LastIndex = index;
        }

        /// <summary>The least-squares grid: beat <c>i</c> is at <c>start + i × period</c>.</summary>
        public (double Start, double Period) Line()
        {
            double denominator = n * sumXX - sumX * sumX;
            if (n < 4 || Math.Abs(denominator) < 1e-9)
                return (sumY / n - InitialPeriod * sumX / n, InitialPeriod);
            double period = (n * sumXY - sumX * sumY) / denominator;
            return ((sumY - period * sumX) / n, period);
        }
    }

    internal static List<Run> FindRuns(IReadOnlyList<double> beats)
    {
        var runs = new List<Run>();
        int i = 0;
        while (i < beats.Count - 1)
        {
            var run = new Run(beats[i], MedianGap(beats, i));
            int lastInlier = i, misses = 0;
            for (int j = i + 1; j < beats.Count && misses < MaximumMisses; j++)
            {
                (double start, double period) = run.Line();
                int index = (int)Math.Round((beats[j] - start) / period);
                double error = Math.Abs(beats[j] - (start + index * period));
                if (index > run.LastIndex && index - run.LastIndex <= MaximumSkippedBeats && error <= ToleranceSeconds)
                {
                    run.Add(index, beats[j]);
                    lastInlier = j;
                    misses = 0;
                }
                else
                {
                    misses++;
                }
            }
            if (run.Count >= MinimumBeats)
                runs.Add(run);
            i = lastInlier + 1;
        }
        return runs;
    }

    private static double MedianGap(IReadOnlyList<double> beats, int from)
    {
        var gaps = new List<double>();
        for (int k = from + 1; k < Math.Min(beats.Count, from + 9); k++)
            gaps.Add(beats[k] - beats[k - 1]);
        gaps.Sort();
        return gaps[gaps.Count / 2];
    }

    /// <summary>
    /// Which of the first <paramref name="numerator"/> beats is a downbeat: the one with the strongest low-band (kick)
    /// onsets on average. Tested against hand-marked rap verses, the kick alone beat every mix of kick and snare cues:
    /// it finds the bar line in most songs and beat 3 in most of the rest, and it works for half-time beats too, where
    /// the snare lands on beat 3.
    /// </summary>
    internal static int DownbeatPhase(double start, double period, int beats, OnsetEnvelopes envelopes, int numerator)
    {
        if (numerator < 2)
            return 0;
        float[] low = envelopes[OnsetBand.Low];
        var sum = new double[numerator];
        for (int k = 0; k < beats; k++)
            sum[k % numerator] += Peak(low, (int)Math.Round(envelopes.FrameAt(start + k * period)));
        int best = 0;
        for (int p = 1; p < numerator; p++)
        {
            if (sum[p] > sum[best])
                best = p;
        }
        return best;
    }

    // The strongest onset within two frames either side, since the grid and the envelope differ by a frame or so.
    private static double Peak(float[] envelope, int frame)
    {
        double max = 0;
        for (int f = Math.Max(0, frame - 2); f <= Math.Min(envelope.Length - 1, frame + 2); f++)
            max = Math.Max(max, envelope[f]);
        return max;
    }

    /// <summary>
    /// Stretches the first section back towards 0 s and the last one on to the end of the audio in whole bars, so the
    /// grid covers the song, and trims any section that would run into the next one.
    /// </summary>
    private static IReadOnlyList<BeatSection> Extend(List<BeatSection> sections, double durationSeconds)
    {
        if (sections.Count == 0)
            return sections;

        for (int i = 0; i + 1 < sections.Count; i++)
        {
            BeatSection s = sections[i];
            double room = sections[i + 1].DownbeatSeconds - s.DownbeatSeconds;
            int fit = (int)Math.Floor(room / (s.Numerator * s.BeatSeconds) + 1e-6);
            if (fit < 1)
            {
                sections.RemoveAt(i--); // not one bar before the next section starts
                continue;
            }
            sections[i] = s with { Bars = Math.Min(s.Bars, fit) };
        }

        BeatSection first = sections[0];
        double barSeconds = first.Numerator * first.BeatSeconds;
        int before = (int)Math.Floor(first.DownbeatSeconds / barSeconds + 1e-6);
        if (before > 0)
            sections[0] = first with { DownbeatSeconds = first.DownbeatSeconds - before * barSeconds, Bars = first.Bars + before };

        BeatSection last = sections[^1];
        int bars = TempoMap.BarsToCover(last.DownbeatSeconds, last.Bpm, last.Numerator, durationSeconds);
        sections[^1] = last with { Bars = Math.Max(last.Bars, bars) };
        return sections;
    }
}
