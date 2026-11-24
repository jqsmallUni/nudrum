using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Audio;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

public sealed class DesktopPlatform(string? startupProjectPath) : IPlatform
{
    public IAudioDecoder AudioDecoder { get; } = new MediaFoundationAudioDecoder();

    public IBackgroundRunner BackgroundRunner { get; } = new ThreadPoolBackgroundRunner();

    public IProjectStorage? StartupProject { get; } =
        startupProjectPath is null ? null : new FolderProjectStorage(startupProjectPath);

    public IAudioOutput CreateAudioOutput() => new WasapiAudioOutput();

    public async Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName)
    {
        IStorageFile? file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Create project",
            SuggestedFileName = suggestedName + ProjectPackage.Extension,
            DefaultExtension = ProjectPackage.Extension,
            FileTypeChoices = [new FilePickerFileType("Wordrum project") { Patterns = ["*" + ProjectPackage.Extension] }]
        });

        string? path = file?.TryGetLocalPath();
        if (path is null)
            return null;

        // A project is a folder, but the save dialog may have created or chosen an empty file of that name.
        if (File.Exists(path) && new FileInfo(path).Length == 0)
            File.Delete(path);
        if (File.Exists(path))
            throw new IOException($"'{path}' is a file, not a Wordrum project folder.");
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
            throw new IOException($"'{path}' already exists and isn't empty.");

        return new FolderProjectStorage(path);
    }

    public async Task<IProjectStorage?> PickExistingProjectAsync(IStorageProvider storageProvider)
    {
        IReadOnlyList<IStorageFolder> folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open project (choose the .wordrum folder)",
            AllowMultiple = false
        });

        string? path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        return path is null ? null : new FolderProjectStorage(path);
    }
}
