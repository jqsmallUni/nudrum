namespace Wordrum.Audio;

/// <summary>Decoded PCM. <see cref="Samples"/> is interleaved when there is more than one channel.</summary>
public sealed record DecodedAudio(int SampleRate, int Channels, float[] Samples)
{
    public long FrameCount => Samples.LongLength / Channels;

    public double DurationSeconds => (double)FrameCount / SampleRate;
}

/// <summary>Turns an audio file into PCM. FFmpeg on desktop, Web Audio in the browser.</summary>
public interface IAudioDecoder
{
    /// <param name="fileNameHint">The original file name, used to guess the format where the decoder needs it.</param>
    Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Plays audio. <see cref="PositionSeconds"/> is the master clock: the preview reads it every frame and renders
/// at that time. NAudio on Windows, Web Audio in the browser.
/// </summary>
public interface IAudioOutput : IDisposable
{
    bool IsPlaying { get; }

    double PositionSeconds { get; }

    void Load(DecodedAudio audio);

    void Play();

    void Pause();

    void Seek(double seconds);
}
