namespace Wordrum.Audio.Tests;

public class PeakPyramidTests
{
    [Fact]
    public void Levels_summarise_min_max_and_rms_across_channels()
    {
        // Stereo, 8 frames: left is a ramp, right a spike at frame 5.
        float[] samples = new float[16];
        for (int f = 0; f < 8; f++)
        {
            samples[f * 2] = f / 10f;
            samples[f * 2 + 1] = f == 5 ? -0.9f : 0;
        }
        var audio = new DecodedAudio(8, 2, samples);

        PeakPyramid pyramid = PeakPyramid.Build(audio, [2, 4]);

        PeakLevel fine = pyramid.Levels[0];
        Assert.Equal(4, fine.BinCount);
        Assert.Equal(0.1f, fine.Max[0], 5);
        Assert.Equal(-0.9f, fine.Min[2], 5);

        PeakLevel coarse = pyramid.Levels[1];
        Assert.Equal(2, coarse.BinCount);
        Assert.Equal(0.7f, coarse.Max[1], 5);
        Assert.Equal(-0.9f, coarse.Min[1], 5);
        Assert.True(coarse.Rms[1] > 0);
    }

    [Fact]
    public void A_partial_last_bin_is_kept()
    {
        var audio = new DecodedAudio(10, 1, [0.1f, 0.2f, 0.3f, 0.4f, 0.5f]);

        PeakLevel level = PeakPyramid.Build(audio, [2]).Levels[0];

        Assert.Equal(3, level.BinCount);
        Assert.Equal(0.5f, level.Max[2], 5);
    }

    [Fact]
    public void Picks_the_coarsest_level_that_still_fits_a_pixel()
    {
        PeakPyramid pyramid = PeakPyramid.Build(new DecodedAudio(44100, 1, new float[44100]));

        Assert.Null(pyramid.LevelFor(16));
        Assert.Equal(32, pyramid.LevelFor(64)!.FramesPerBin);
        Assert.Equal(128, pyramid.LevelFor(300)!.FramesPerBin);
        Assert.Equal(8192, pyramid.LevelFor(100_000)!.FramesPerBin);
    }

    [Fact]
    public void Rejects_bin_sizes_that_do_not_nest()
    {
        Assert.Throws<ArgumentException>(() => PeakPyramid.Build(new DecodedAudio(10, 1, new float[10]), [2, 3]));
    }
}
