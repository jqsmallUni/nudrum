using NAudio.Wave;
using Wordrum.Audio;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public class BufferSampleProviderTests
{
    // NAudio's sample-to-wave conversion hands Read a byte[] disguised as float[] through WaveBuffer.
    // Array.Copy or AsSpan on that array throws (or overruns), which once silently stalled playback.
    [Fact]
    public void Reads_into_a_WaveBuffer_disguised_array()
    {
        float[] samples = [0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f];
        var provider = new WasapiAudioOutput.BufferSampleProvider(new DecodedAudio(10, 2, samples)) { ClicksEnabled = true };
        var waveBuffer = new WaveBuffer(new byte[16]);

        int read = provider.Read(waveBuffer.FloatBuffer, 0, 4);

        Assert.Equal(4, read);
        Assert.Equal([0.1f, 0.2f, 0.3f, 0.4f], Enumerable.Range(0, 4).Select(i => waveBuffer.FloatBuffer[i]));
        Assert.Equal(2, provider.Read(waveBuffer.FloatBuffer, 0, 4)); // only one frame left
        Assert.True(provider.IsAtEnd);
    }

    [Fact]
    public void Seeking_moves_the_read_position()
    {
        var provider = new WasapiAudioOutput.BufferSampleProvider(new DecodedAudio(10, 1, [0f, 1f, 2f, 3f, 4f]));
        provider.SeekToSeconds(0.3);
        float[] buffer = new float[2];

        provider.Read(buffer, 0, 2);

        Assert.Equal([3f, 4f], buffer);
    }
}
