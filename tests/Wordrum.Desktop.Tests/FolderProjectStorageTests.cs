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

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
