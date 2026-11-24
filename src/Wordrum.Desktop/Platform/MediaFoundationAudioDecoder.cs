using NAudio.MediaFoundation;
using NAudio.Wave;
using Wordrum.Audio;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Decodes with Windows Media Foundation (mp3, m4a/aac, wav, flac, wma), so no extra binary is needed.
/// Everything is converted to 44.1 kHz stereo float, which is what analysis and playback expect.
/// </summary>
public sealed class MediaFoundationAudioDecoder : IAudioDecoder
{
    public const int OutputSampleRate = 44100;
    public const int OutputChannels = 2;

    private static readonly Lazy<bool> Started = new(() =>
    {
        MediaFoundationApi.Startup();
        return true;
    });

    public Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Decode(source, cancellationToken), cancellationToken);

    private static DecodedAudio Decode(Stream source, CancellationToken cancellationToken)
    {
        _ = Started.Value;

        using WaveStream reader = source is FileStream file
            ? new MediaFoundationReader(file.Name)
            : new StreamMediaFoundationReader(source);
        using var resampler = new MediaFoundationResampler(reader, WaveFormat.CreateIeeeFloatWaveFormat(OutputSampleRate, OutputChannels));
        ISampleProvider samples = resampler.ToSampleProvider();

        // Pre-size from the reader's length estimate; resampling can make the real count differ slightly.
        long estimatedFrames = (long)(reader.TotalTime.TotalSeconds * OutputSampleRate) + OutputSampleRate;
        var output = new List<float>((int)Math.Min(estimatedFrames * OutputChannels, int.MaxValue / 2));
        var buffer = new float[OutputSampleRate * OutputChannels];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.AddRange(buffer.AsSpan(0, read));
        }

        return new DecodedAudio(OutputSampleRate, OutputChannels, [.. output]);
    }
}
