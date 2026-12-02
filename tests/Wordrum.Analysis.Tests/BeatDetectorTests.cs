using Wordrum.Analysis.Beats;
using Wordrum.Analysis.Dsp;
using Wordrum.Audio;
using Wordrum.Core;
using Wordrum.Core.Platform;

namespace Wordrum.Analysis.Tests;

public class BeatDetectorTests
{
    private const int Rate = 22050;

    /// <summary>
    /// A synthetic boom-bap loop in 4/4: a kick (a falling 60 Hz thump) on beat 1 and the "and" of 3, a snare (noise
    /// burst) on 2 and 4, and quiet hats on every eighth. Silence before <paramref name="firstDownbeat"/>.
    /// </summary>
    private static DecodedAudio DrumLoop(double bpm, double firstDownbeat, double seconds, int seed = 7)
    {
        var samples = new float[(int)(seconds * Rate)];
        var noise = new Random(seed);
        double beat = 60 / bpm;
        for (int k = 0; firstDownbeat + k * beat / 2 < seconds; k++)
        {
            double t = firstDownbeat + k * beat / 2;
            int start = (int)Math.Round(t * Rate);
            bool onBeat = k % 2 == 0;
            int beatInBar = (k / 2) % 4;
            int eighthInBar = k % 8;
            if (eighthInBar is 0 or 5)
                Add(samples, start, 0.25, i => Math.Sin(2 * Math.PI * (60 + 80 * Math.Exp(-i / (Rate * 0.03))) * i / Rate) * Math.Exp(-i / (Rate * 0.12)), 1.0);
            if (onBeat && beatInBar is 1 or 3)
                Add(samples, start, 0.15, i => (noise.NextDouble() * 2 - 1) * Math.Exp(-i / (Rate * 0.04)), 0.5);
            Add(samples, start, 0.03, i => (noise.NextDouble() * 2 - 1) * Math.Exp(-i / (Rate * 0.005)), 0.1);
        }
        return new DecodedAudio(Rate, 1, samples);
    }

    private static void Add(float[] samples, int start, double seconds, Func<int, double> wave, double gain)
    {
        int length = (int)(seconds * Rate);
        for (int i = 0; i < length && start + i < samples.Length; i++)
            samples[start + i] += (float)(wave(i) * gain);
    }

    [Theory]
    [InlineData(90, 1.0)]
    [InlineData(128, 0.37)]
    [InlineData(72, 2.5)]
    public async Task Finds_the_tempo_and_downbeat_of_a_drum_loop(double bpm, double firstDownbeat)
    {
        DecodedAudio audio = DrumLoop(bpm, firstDownbeat, 40);

        BeatDetector.BeatAnalysis analysis = await BeatDetector.AnalyseAsync(audio);
        // Half or double time are equally valid readings of a loop; the user picks. Track at the true octave.
        double octave = Math.Pow(2, Math.Round(Math.Log2(bpm / analysis.Candidates[0].Bpm)));
        BeatGridProposal proposal = BeatDetector.Propose(analysis, analysis.Candidates[0].Bpm * octave);

        var section = Assert.Single(proposal.Sections);
        Assert.Equal(Source.Auto, section.Source);
        Assert.Equal(bpm, section.Bpm, bpm * 0.002);
        double bar = 4 * section.BeatSeconds;
        double offset = (section.DownbeatSeconds - firstDownbeat) / bar;
        Assert.True(Math.Abs(offset - Math.Round(offset)) * bar < 0.02, $"Bar lines are {offset} bars from the loop's downbeats.");
        Assert.True(section.DownbeatSeconds >= 0 && section.DownbeatSeconds < bar, "The grid reaches back to the start of the audio.");
        Assert.True(section.EndSeconds >= audio.DurationSeconds, "The grid reaches the end of the audio.");
    }

    [Fact]
    public async Task The_best_tempo_candidate_is_the_loop_tempo_or_an_octave_of_it()
    {
        BeatDetector.BeatAnalysis analysis = await BeatDetector.AnalyseAsync(DrumLoop(95, 0.5, 30));

        double ratio = analysis.Candidates[0].Bpm / 95;
        double octaves = Math.Log2(ratio);
        Assert.True(Math.Abs(octaves - Math.Round(octaves)) < 0.01, $"Best candidate {analysis.Candidates[0].Bpm} BPM");
    }

    [Fact]
    public async Task Moving_the_downbeat_shifts_bar_lines_by_one_beat()
    {
        BeatDetector.BeatAnalysis analysis = await BeatDetector.AnalyseAsync(DrumLoop(100, 1.2, 30));
        double bpm = BeatDetector.Propose(analysis).Bpm;
        double octave = Math.Pow(2, Math.Round(Math.Log2(100 / bpm)));

        var detected = BeatDetector.Propose(analysis, bpm * octave).Sections[0];
        var later = BeatDetector.Propose(analysis, bpm * octave, downbeatShift: 1).Sections[0];

        double moved = (later.DownbeatSeconds - detected.DownbeatSeconds) / detected.BeatSeconds;
        double inBar = ((moved % 4) + 4) % 4;
        Assert.Equal(1, inBar, 0.05);
    }

    [Fact]
    public void A_missed_or_extra_beat_does_not_split_the_grid()
    {
        const double period = 0.5;
        var beats = Enumerable.Range(0, 64).Select(k => 1 + k * period + (k % 3 - 1) * 0.004).ToList();
        beats.RemoveAt(20);                          // the tracker missed a beat
        beats.Insert(40, beats[39] + period * 0.45); // and added one off the grid

        List<GridFitter.Run> runs = GridFitter.FindRuns(beats);

        var run = Assert.Single(runs);
        Assert.Equal(63, run.LastIndex);
        Assert.Equal(period, run.Line().Period, 4);
    }

    [Fact]
    public void A_tempo_change_starts_a_new_run()
    {
        var beats = Enumerable.Range(0, 32).Select(k => k * 0.5).ToList();
        double last = beats[^1];
        beats.AddRange(Enumerable.Range(1, 32).Select(k => last + k * 0.6));

        List<GridFitter.Run> runs = GridFitter.FindRuns(beats);

        Assert.Equal(2, runs.Count);
        Assert.Equal(0.5, runs[0].Line().Period, 3);
        Assert.Equal(0.6, runs[1].Line().Period, 3);
    }

    [Fact]
    public void The_fft_finds_a_sine()
    {
        const int size = 1024;
        var fft = new Fft(size);
        double[] re = new double[size], im = new double[size], magnitudes = new double[size / 2 + 1];
        for (int i = 0; i < size; i++)
            re[i] = Math.Sin(2 * Math.PI * 37 * i / size);

        fft.Magnitudes(re, im, magnitudes);

        Assert.Equal(37, Array.IndexOf(magnitudes, magnitudes.Max()));
        Assert.Equal(size / 2.0, magnitudes[37], 6);
    }

    [Fact]
    public async Task Onset_envelopes_come_from_the_cache_the_second_time()
    {
        DecodedAudio loop = DrumLoop(95, 0.5, 8);
        var cache = new MemoryCacheStore();

        OnsetEnvelopes first = await OnsetEnvelopes.GetAsync(loop, cache, "feedface");
        CacheKey key = OnsetEnvelopes.CacheKeyFor("feedface", loop)!.Value;
        Assert.NotNull(await cache.TryReadAsync(key));

        // Plant different envelopes under the key: the second call returns them, so it read the cache.
        float[] planted = new float[first.FrameCount];
        planted[3] = 9;
        await cache.WriteAsync(key, OnsetEnvelopes.FromBands(first.FrameRate, planted, planted, planted, planted).ToCacheBlob());
        OnsetEnvelopes second = await OnsetEnvelopes.GetAsync(loop, cache, "feedface");

        Assert.Equal(first.FrameRate, second.FrameRate);
        Assert.Equal(9, second[OnsetBand.Low][3]);
    }

    [Fact]
    public async Task Cached_envelopes_give_the_same_grid()
    {
        DecodedAudio loop = DrumLoop(95, 0.5, 20);
        var cache = new MemoryCacheStore();

        BeatGridProposal fresh = BeatDetector.Propose(await BeatDetector.AnalyseAsync(loop, null, cache, "feedface"));
        BeatGridProposal cached = BeatDetector.Propose(await BeatDetector.AnalyseAsync(loop, null, cache, "feedface"));

        Assert.Equal(fresh.Bpm, cached.Bpm);
        Assert.Equal(fresh.BeatSeconds.ToArray(), cached.BeatSeconds.ToArray());
    }

    [Fact]
    public async Task Audio_without_a_content_hash_isnt_cached()
    {
        var cache = new MemoryCacheStore();
        DecodedAudio loop = DrumLoop(95, 0.5, 4);

        await OnsetEnvelopes.GetAsync(loop, cache, "");

        Assert.Null(OnsetEnvelopes.CacheKeyFor("", loop));
    }
}
