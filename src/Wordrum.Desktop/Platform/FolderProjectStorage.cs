using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>A <c>.wordrum</c> project folder: <c>project.json</c>, <c>audio/</c> and <c>cache/</c>.</summary>
public sealed class FolderProjectStorage(string folderPath) : IProjectStorage
{
    public string FolderPath { get; } = Path.GetFullPath(folderPath);

    public string DisplayName => Path.GetFileNameWithoutExtension(FolderPath);

    public string? Location => FolderPath;

    private string ProjectFilePath => Path.Combine(FolderPath, ProjectPackage.ProjectFileName);

    private FolderCacheStore? cache;

    public ICacheStore? Cache => cache ??= new FolderCacheStore(Path.Combine(FolderPath, ProjectPackage.CacheFolderName));

    public async Task<Project> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ProjectFilePath))
            throw new FileNotFoundException($"No {ProjectPackage.ProjectFileName} in {FolderPath}.", ProjectFilePath);

        string json = await File.ReadAllTextAsync(ProjectFilePath, cancellationToken);
        return ProjectSerializer.Deserialize(json);
    }

    public async Task SaveAsync(Project project, CancellationToken cancellationToken = default)
    {
        CreateLayout();

        // Write beside the real file and swap it in, so a crash mid-save never leaves a half-written project.
        string tempPath = ProjectFilePath + ".tmp";
        await using (FileStream stream = File.Create(tempPath))
            await ProjectSerializer.SerializeAsync(project, stream, cancellationToken);
        File.Move(tempPath, ProjectFilePath, overwrite: true);
    }

    public async Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default)
    {
        CreateLayout();
        string folder = ResolveInside(packageFolder);
        Directory.CreateDirectory(folder);

        string safeName = Path.GetFileName(fileName);
        if (safeName.Length == 0)
            throw new ArgumentException("A file name is required.", nameof(fileName));

        // Copy to a temporary name first, so we can tell whether the package already holds this exact file
        // (re-importing the same song, or picking a file that's already inside the project) and reuse it.
        string tempPath = Path.Combine(folder, $".import-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (FileStream destination = new(tempPath, FileMode.CreateNew, FileAccess.Write))
                await source.CopyToAsync(destination, cancellationToken);

            if (await FindIdenticalFileAsync(folder, tempPath, cancellationToken) is { } existing)
                return ToRelative(existing);

            string target = Path.Combine(folder, safeName);
            for (int n = 2; File.Exists(target); n++)
                target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(safeName)} ({n}){Path.GetExtension(safeName)}");

            File.Move(tempPath, target);
            return ToRelative(target);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static async Task<string?> FindIdenticalFileAsync(string folder, string candidatePath, CancellationToken cancellationToken)
    {
        long length = new FileInfo(candidatePath).Length;
        string? candidateHash = null;

        foreach (string path in Directory.EnumerateFiles(folder))
        {
            if (path.Equals(candidatePath, StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length != length)
                continue;

            candidateHash ??= await HashFileAsync(candidatePath, cancellationToken);
            if (await HashFileAsync(path, cancellationToken) == candidateHash)
                return path;
        }
        return null;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return await ContentHash.Sha256Async(stream, cancellationToken);
    }

    private string ToRelative(string fullPath) => Path.GetRelativePath(FolderPath, fullPath).Replace('\\', '/');

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        string path = ResolveInside(relativePath);
        if (!File.Exists(path))
            throw new FileNotFoundException($"'{relativePath}' is missing from the project folder.", path);
        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true));
    }

    private void CreateLayout()
    {
        Directory.CreateDirectory(FolderPath);
        Directory.CreateDirectory(Path.Combine(FolderPath, ProjectPackage.AudioFolderName));
        Directory.CreateDirectory(Path.Combine(FolderPath, ProjectPackage.CacheFolderName));
    }

    // Refuses paths like "../x" so a damaged project file can't reach outside its folder.
    private string ResolveInside(string relativePath)
    {
        string full = Path.GetFullPath(Path.Combine(FolderPath, relativePath));
        string root = FolderPath.EndsWith(Path.DirectorySeparatorChar) ? FolderPath : FolderPath + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !full.Equals(FolderPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"'{relativePath}' is outside the project folder.", nameof(relativePath));
        return full;
    }
}
