using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>A <c>.wordrum</c> project folder: <c>project.json</c>, <c>audio/</c> and <c>cache/</c>.</summary>
public sealed class FolderProjectStorage(string folderPath) : IProjectStorage
{
    public string FolderPath { get; } = Path.GetFullPath(folderPath);

    public string DisplayName => Path.GetFileNameWithoutExtension(FolderPath);

    private string ProjectFilePath => Path.Combine(FolderPath, ProjectPackage.ProjectFileName);

    public async Task<Project> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ProjectFilePath))
            throw new FileNotFoundException($"No {ProjectPackage.ProjectFileName} in {FolderPath}.", ProjectFilePath);

        string json = await File.ReadAllTextAsync(ProjectFilePath, cancellationToken);
        return ProjectSerializer.Deserialize(json);
    }

    public async Task SaveAsync(Project project, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(FolderPath);
        Directory.CreateDirectory(Path.Combine(FolderPath, ProjectPackage.AudioFolderName));
        Directory.CreateDirectory(Path.Combine(FolderPath, ProjectPackage.CacheFolderName));

        // Write beside the real file and swap it in, so a crash mid-save never leaves a half-written project.
        string tempPath = ProjectFilePath + ".tmp";
        await using (FileStream stream = File.Create(tempPath))
            await ProjectSerializer.SerializeAsync(project, stream, cancellationToken);
        File.Move(tempPath, ProjectFilePath, overwrite: true);
    }
}
