using Avalonia.Platform.Storage;
using Wordrum.Export;

namespace Wordrum.App.Platform;

/// <summary>Video export for one head: FFmpeg on desktop; not yet in the browser (WebCodecs comes later).</summary>
public interface IExportPlatform
{
    /// <summary>False when nothing can encode here; <see cref="Status"/> says why and what to do.</summary>
    bool IsAvailable { get; }

    /// <summary>"FFmpeg: C:\…\ffmpeg.exe", or why export isn't available.</summary>
    string Status { get; }

    IReadOnlySet<VideoFormat> Formats { get; }

    /// <summary>A new encoder for one export. Throws <see cref="InvalidOperationException"/> when unavailable.</summary>
    IVideoEncoder CreateEncoder();

    /// <summary>Asks where to save the video. Null when the user cancels.</summary>
    Task<string?> PickDestinationAsync(IStorageProvider storageProvider, string suggestedName, VideoFormat format);

    /// <summary>Lets the user point at the encoder (e.g. ffmpeg.exe) and remembers it. False when cancelled or not supported.</summary>
    Task<bool> LocateEncoderAsync(IStorageProvider storageProvider);
}
