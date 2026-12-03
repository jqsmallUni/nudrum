namespace Wordrum.Audio.Tests;

public class AudioExcerptTests
{
    // 20 s of stereo at 100 Hz where every sample holds its own frame number, so positions can be checked.
    private static DecodedAudio Ramp()
    {
        var samples = new float[2000 * 2];
        for (int f = 0; f < 2000; f++)
            samples[2 * f] = samples[2 * f + 1] = f;
        return new DecodedAudio(100, 2, samples);
    }

    [Fact]
    public void Ranges_are_padded_merged_and_joined_with_gaps()
    {
        // 2–4 s and 4.5–5 s merge once padded by 1 s; 15–16 s stays apart.
        AudioExcerpt excerpt = AudioExcerpt.Build(Ramp(), [(15, 16), (2, 4), (4.5, 5)], padSeconds: 1, gapSeconds: 1);

        Assert.Equal([new AudioExcerpt.Piece(100, 0, 500), new AudioExcerpt.Piece(1400, 600, 300)], excerpt.Pieces);
        Assert.Equal(900, excerpt.Audio.FrameCount);
        Assert.Equal(100, excerpt.Audio.Samples[0]);        // the first piece starts at 1 s
        Assert.Equal(0, excerpt.Audio.Samples[550 * 2]);     // the gap is silent
        Assert.Equal(1400, excerpt.Audio.Samples[600 * 2]);  // the second piece starts at 14 s
        Assert.Equal(8, excerpt.CoveredSeconds, 6);
    }

    [Fact]
    public void Processed_audio_goes_back_to_the_original_times()
    {
        DecodedAudio source = Ramp();
        AudioExcerpt excerpt = AudioExcerpt.Build(source, [(5, 6)], padSeconds: 0.5);

        DecodedAudio placed = excerpt.PlaceBack(excerpt.Audio); // "processing" that changes nothing

        Assert.Equal(source.FrameCount, placed.FrameCount);
        Assert.Equal(0, placed.Samples[449 * 2]);   // silent before the piece (4.5 s)
        Assert.Equal(450, placed.Samples[450 * 2]);
        Assert.Equal(649, placed.Samples[649 * 2 + 1]);
        Assert.Equal(0, placed.Samples[650 * 2]);   // and after it
    }

    [Fact]
    public void Ranges_are_clamped_to_the_recording()
    {
        AudioExcerpt excerpt = AudioExcerpt.Build(Ramp(), [(-3, 0.5), (19.5, 30)], padSeconds: 1);

        Assert.Equal(0, excerpt.Pieces[0].SourceFrame);
        Assert.Equal(2000, excerpt.Pieces[^1].SourceFrame + excerpt.Pieces[^1].Frames);
    }
}
