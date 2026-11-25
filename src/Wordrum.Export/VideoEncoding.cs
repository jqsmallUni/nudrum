using Wordrum.Audio;

namespace Wordrum.Export;

public enum VideoFormat
{
    /// <summary>ProRes 4444 in a .mov, with alpha. Desktop only.</summary>
    ProRes4444Mov,

    /// <summary>H.264 in an .mp4, no alpha. Layers are drawn over a background colour.</summary>
    H264Mp4
}

/// <param name="Audio">Muxed into the video when set; leave null for silent layer exports.</param>
/// <param name="AudioStartSeconds">Where in <paramref name="Audio"/> the video's first frame is.</param>
/// <param name="DurationSeconds">How long the video is; the audio is cut to match.</param>
public sealed record VideoEncodeSettings(
    int Width,
    int Height,
    int FramesPerSecond,
    VideoFormat Format,
    DecodedAudio? Audio = null,
    double AudioStartSeconds = 0,
    double DurationSeconds = 0);

/// <summary>Encodes BGRA frames. FFmpeg on desktop, WebCodecs (H.264 only) in the browser.</summary>
public interface IVideoEncoder : IAsyncDisposable
{
    IReadOnlySet<VideoFormat> SupportedFormats { get; }

    /// <param name="destination">A file path on desktop; a suggested download file name in the browser.</param>
    Task BeginAsync(VideoEncodeSettings settings, string destination, CancellationToken cancellationToken = default);

    /// <summary>One frame of <c>Width × Height</c> BGRA pixels, premultiplied alpha, rows tightly packed.</summary>
    ValueTask WriteFrameAsync(ReadOnlyMemory<byte> bgraPixels, CancellationToken cancellationToken = default);

    Task FinishAsync(CancellationToken cancellationToken = default);
}
