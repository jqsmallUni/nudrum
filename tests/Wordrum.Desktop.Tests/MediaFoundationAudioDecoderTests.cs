using NAudio.Wave;
using Wordrum.Audio;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public sealed class MediaFoundationAudioDecoderTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"wordrum-decode-{Guid.NewGuid():N}.wav");

    [Fact]
    public async Task Decodes_a_mono_48k_wav_to_44k_stereo_float()
    {
        // One second of a 440 Hz tone at 48 kHz, mono, 16-bit.
        using (var writer = new WaveFileWriter(path, new WaveFormat(48000, 16, 1)))
        {
            for (int i = 0; i < 48000; i++)
                writer.WriteSample((float)Math.Sin(2 * Math.PI * 440 * i / 48000) * 0.5f);
        }

        DecodedAudio audio;
        await using (FileStream stream = File.OpenRead(path))
            audio = await new MediaFoundationAudioDecoder().DecodeAsync(stream, path);

        Assert.Equal(44100, audio.SampleRate);
        Assert.Equal(2, audio.Channels);
        Assert.InRange(audio.DurationSeconds, 0.98, 1.02);
        Assert.InRange(audio.Samples.Max(), 0.4f, 0.6f);
    }

    public void Dispose()
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
