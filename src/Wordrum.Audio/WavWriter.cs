using System.Text;

namespace Wordrum.Audio;

/// <summary>Writes a slice of decoded audio as 16-bit PCM WAV. Times outside the audio are silence.</summary>
public static class WavWriter
{
    public static void Write(Stream stream, DecodedAudio audio, double startSeconds, double durationSeconds)
    {
        int channels = audio.Channels;
        long frames = (long)Math.Round(durationSeconds * audio.SampleRate);
        long first = (long)Math.Round(startSeconds * audio.SampleRate);
        long dataBytes = frames * channels * 2;

        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write((uint)Math.Min(uint.MaxValue, 36 + dataBytes));
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(audio.SampleRate);
        writer.Write(audio.SampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write((uint)Math.Min(uint.MaxValue, dataBytes));

        var chunk = new byte[64 * 1024];
        int used = 0;
        float[] samples = audio.Samples;
        long available = audio.FrameCount;
        for (long f = 0; f < frames; f++)
        {
            long source = first + f;
            for (int c = 0; c < channels; c++)
            {
                float value = source >= 0 && source < available ? samples[source * channels + c] : 0f;
                short pcm = (short)Math.Clamp((int)Math.Round(value * 32767f), short.MinValue, short.MaxValue);
                chunk[used++] = (byte)pcm;
                chunk[used++] = (byte)(pcm >> 8);
                if (used == chunk.Length)
                {
                    stream.Write(chunk, 0, used);
                    used = 0;
                }
            }
        }
        stream.Write(chunk, 0, used);
    }
}
