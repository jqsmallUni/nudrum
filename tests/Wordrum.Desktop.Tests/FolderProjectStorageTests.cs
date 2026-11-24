using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public sealed class FolderProjectStorageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "wordrum-tests", Guid.NewGuid().ToString("N") + ProjectPackage.Extension);

    [Fact]
    public async Task Save_creates_the_package_layout_and_loads_back()
    {
        var storage = new FolderProjectStorage(folder);
        Project project = ProjectCommands.Rename("Saved").Apply(Project.CreateNew("Draft"));

        await storage.SaveAsync(project);
        Project loaded = await storage.LoadAsync();

        Assert.Equal("Saved", loaded.Meta.Name);
        Assert.Equal(project.Meta.ProjectId, loaded.Meta.ProjectId);
        Assert.True(File.Exists(Path.Combine(folder, ProjectPackage.ProjectFileName)));
        Assert.True(Directory.Exists(Path.Combine(folder, ProjectPackage.AudioFolderName)));
        Assert.True(Directory.Exists(Path.Combine(folder, ProjectPackage.CacheFolderName)));
        Assert.False(File.Exists(Path.Combine(folder, ProjectPackage.ProjectFileName + ".tmp")));
    }

    [Fact]
    public async Task Saving_again_overwrites()
    {
        var storage = new FolderProjectStorage(folder);
        await storage.SaveAsync(Project.CreateNew("One"));
        await storage.SaveAsync(Project.CreateNew("Two"));

        Assert.Equal("Two", (await storage.LoadAsync()).Meta.Name);
    }

    [Fact]
    public async Task Loading_a_missing_project_fails_clearly()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => new FolderProjectStorage(folder).LoadAsync());
    }

    [Fact]
    public async Task Imported_files_get_unique_relative_paths_and_open_again()
    {
        var storage = new FolderProjectStorage(folder);

        string first = await storage.ImportFileAsync(new MemoryStream([1, 2, 3]), "song.mp3", ProjectPackage.AudioFolderName);
        string second = await storage.ImportFileAsync(new MemoryStream([4]), @"C:\elsewhere\song.mp3", ProjectPackage.AudioFolderName);

        Assert.Equal("audio/song.mp3", first);
        Assert.Equal("audio/song (2).mp3", second);
        await using Stream stream = await storage.OpenFileAsync(first);
        Assert.Equal(3, stream.Length);
    }

    [Fact]
    public async Task Importing_identical_content_reuses_the_existing_file()
    {
        var storage = new FolderProjectStorage(folder);

        string first = await storage.ImportFileAsync(new MemoryStream([1, 2, 3]), "song.mp3", ProjectPackage.AudioFolderName);
        string again = await storage.ImportFileAsync(new MemoryStream([1, 2, 3]), "song.mp3", ProjectPackage.AudioFolderName);
        string renamed = await storage.ImportFileAsync(new MemoryStream([1, 2, 3]), "song (2).mp3", ProjectPackage.AudioFolderName);

        Assert.Equal("audio/song.mp3", first);
        Assert.Equal(first, again);
        Assert.Equal(first, renamed);
        Assert.Single(Directory.GetFiles(Path.Combine(folder, ProjectPackage.AudioFolderName)));
    }

    [Fact]
    public async Task Paths_outside_the_project_are_refused()
    {
        var storage = new FolderProjectStorage(folder);
        await storage.SaveAsync(Project.CreateNew("A"));

        await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenFileAsync("../outside.txt"));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.ImportFileAsync(new MemoryStream(), "x.mp3", ".."));
    }

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
