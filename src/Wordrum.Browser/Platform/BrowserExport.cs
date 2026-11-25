using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Export;

namespace Wordrum.Browser.Platform;

/// <summary>Export isn't available in the browser yet; WebCodecs H.264 export is planned (Docs/PLAN.md §2.1, §9).</summary>
internal sealed class BrowserExport : IExportPlatform
{
    public bool IsAvailable => false;

    public string Status => "Video export isn't available in the browser yet. Use the desktop app to export.";

    public IReadOnlySet<VideoFormat> Formats { get; } = new HashSet<VideoFormat>();

    public IVideoEncoder CreateEncoder() => throw new InvalidOperationException(Status);

    public Task<string?> PickDestinationAsync(IStorageProvider storageProvider, string suggestedName, VideoFormat format) => Task.FromResult<string?>(null);

    public Task<bool> LocateEncoderAsync(IStorageProvider storageProvider) => Task.FromResult(false);
}
