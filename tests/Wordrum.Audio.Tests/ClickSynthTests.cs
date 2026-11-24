namespace Wordrum.Audio.Tests;

public class ClickSynthTests
{
    private const int SampleRate = 1000;

    [Fact]
    public void Mixes_a_click_only_where_it_falls()
    {
        var synth = new ClickSynth(SampleRate);
        float[] buffer = new float[200 * 2]; // 200 stereo frames from frame 0

        synth.Mix(buffer, 2, startFrame: 0, [new Click(0.1, Accent: false)]);

        Assert.All(buffer[..200], s => Assert.Equal(0, s));            // frames 0–99 untouched
        Assert.Contains(buffer[200..260], s => s != 0);                 // the click starts at frame 100
        Assert.Equal(buffer[202], buffer[203]);                         // same on both channels
    }

    [Fact]
    public void A_click_that_started_before_the_buffer_still_rings_into_it()
    {
        var synth = new ClickSynth(SampleRate);
        float[] buffer = new float[20];

        synth.Mix(buffer, 1, startFrame: 105, [new Click(0.1, Accent: true)]);

        Assert.Contains(buffer, s => s != 0);
    }

    [Fact]
    public void Clicks_outside_the_buffer_add_nothing()
    {
        var synth = new ClickSynth(SampleRate);
        float[] buffer = new float[50];

        synth.Mix(buffer, 1, startFrame: 500, [new Click(0.1, false), new Click(2.0, false)]);

        Assert.All(buffer, s => Assert.Equal(0, s));
    }
}
