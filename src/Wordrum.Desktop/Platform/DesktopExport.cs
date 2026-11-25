using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Export;

namespace Wordrum.Desktop.Platform;

/// <summary>Export through an installed FFmpeg (see <see cref="FfmpegLocator"/>).</summary>
public sealed class DesktopExport(FfmpegLocator locator) : IExportPlatform
{
    private string? ffmpeg = locator.Find();

    public bool IsAvailable => ffmpeg is not null;

    public string Status => ffmpeg is not null
        ? $"FFmpeg: {ffmpeg}"
        : "FFmpeg wasn't found. Install it (for example 'winget install Gyan.FFmpeg' in a terminal) and restart Wordrum, or choose ffmpeg.exe with Locate FFmpeg.";

    public IReadOnlySet<VideoFormat> Formats { get; } = new HashSet<VideoFormat> { VideoFormat.H264Mp4, VideoFormat.ProRes4444Mov };

    public IVideoEncoder CreateEncoder() =>
        new FfmpegVideoEncoder(ffmpeg ?? throw new InvalidOperationException(Status));

    public async Task<string?> PickDestinationAsync(IStorageProvider storageProvider, string suggestedName, VideoFormat format)
    {
        (string extension, string label) = format == VideoFormat.ProRes4444Mov ? (".mov", "ProRes video") : (".mp4", "MP4 video");
        IStorageFile? file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export video",
            SuggestedFileName = suggestedName + extension,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(label) { Patterns = ["*" + extension] }]
        });
        return file?.TryGetLocalPath();
    }

    public async Task<bool> LocateEncoderAsync(IStorageProvider storageProvider)
    {
        IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Locate ffmpeg.exe",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("FFmpeg") { Patterns = ["ffmpeg.exe"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null || !locator.Remember(path))
            return false;
        ffmpeg = path;
        return true;
    }
}
