namespace Wordrum.Audio;

/// <summary>Decoded PCM. <see cref="Samples"/> is interleaved when there is more than one channel.</summary>
public sealed record DecodedAudio(int SampleRate, int Channels, float[] Samples)
{
    public long FrameCount => Samples.LongLength / Channels;

    public double DurationSeconds => (double)FrameCount / SampleRate;
}

/// <summary>Turns an audio file into PCM. Media Foundation on Windows, Web Audio in the browser.</summary>
public interface IAudioDecoder
{
    /// <param name="fileNameHint">The original file name, used to guess the format where the decoder needs it.</param>
    Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default);
}

/// <summary>A metronome click at a beat. Accented clicks mark downbeats.</summary>
public readonly record struct Click(double Seconds, bool Accent);

/// <summary>
/// Plays audio. <see cref="PositionSeconds"/> is the master clock: the preview reads it every frame and renders
/// at that time. NAudio on Windows, Web Audio in the browser.
/// </summary>
public interface IAudioOutput : IDisposable
{
    bool IsPlaying { get; }

    double PositionSeconds { get; }

    /// <summary>When true, the clicks from <see cref="SetClicks"/> are mixed into playback.</summary>
    bool ClicksEnabled { get; set; }

    /// <summary>Click loudness: 1 is the default, up to 4 to cut through a loud mix. The output is clipped to full scale.</summary>
    float ClickVolume { get; set; }

    /// <summary>Raised when playback reaches the end. May be raised on any thread.</summary>
    event EventHandler? PlaybackEnded;

    void Load(DecodedAudio? audio);

    void Play();

    void Pause();

    void Seek(double seconds);

    /// <summary>Replaces the metronome clicks. Must be sorted by time.</summary>
    void SetClicks(IReadOnlyList<Click> clicks);
}
