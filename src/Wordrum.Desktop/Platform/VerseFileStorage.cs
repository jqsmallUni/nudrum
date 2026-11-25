using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// A Transcriber verse file opened as a project. Read-only: saving creates a new package instead. The file's
/// <c>paths</c> are absolute and often out of date (the files get moved), so a path that no longer exists falls back
/// to a file of the same name next to the verse file.
/// </summary>
public sealed class VerseFileStorage(string jsonPath) : IProjectStorage
{
    public string JsonPath { get; } = Path.GetFullPath(jsonPath);

    public string DisplayName => Path.GetFileNameWithoutExtension(JsonPath);

    public bool CanSave => false;

    public async Task<Project> LoadAsync(CancellationToken cancellationToken = default)
    {
        string json = await File.ReadAllTextAsync(JsonPath, cancellationToken);
        LegacyVerseInfo info;
        try
        {
            info = LegacyJsonImporter.ReadInfo(json);
        }
        catch (FormatException e)
        {
            throw new IOException($"{Path.GetFileName(JsonPath)} isn't a verse file: {e.Message}", e);
        }

        string? lyrics = FindLyricsText(info.LyricsPath) is { } lyricsPath ? await File.ReadAllTextAsync(lyricsPath, cancellationToken) : null;
        try
        {
            return LegacyJsonImporter.Import(json, new LegacyImportOptions { LyricsText = lyrics });
        }
        catch (FormatException e)
        {
            throw new IOException($"{Path.GetFileName(JsonPath)} isn't a verse file: {e.Message}", e);
        }
    }

    public Task SaveAsync(Project project, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse file is read-only; save it as a new project.");

    public Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse file is read-only; save it as a new project first.");

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        string path = Resolve(relativePath)
            ?? throw new FileNotFoundException($"'{relativePath}' isn't there any more, and there's no '{Path.GetFileName(relativePath)}' next to {Path.GetFileName(JsonPath)}.", relativePath);
        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true));
    }

    /// <summary>
    /// The plain-text lyrics, which give word boundaries. Some verses were transcribed from a <c>.csv</c> of syllables,
    /// which has none, so a <c>.txt</c> of the same name, or named like the verse file (without " PROJECT"), is
    /// preferred.
    /// </summary>
    private string? FindLyricsText(string? savedPath)
    {
        string folder = Path.GetDirectoryName(JsonPath)!;
        string verseName = DisplayName;
        foreach (string suffix in new[] { " PROJECT", " project", " PROJET" })
        {
            if (verseName.EndsWith(suffix, StringComparison.Ordinal))
                verseName = verseName[..^suffix.Length];
        }

        var candidates = new List<string?>();
        if (savedPath is not null)
        {
            string? resolved = Resolve(savedPath);
            if (resolved is not null && resolved.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                return resolved;
            candidates.Add(Resolve(Path.ChangeExtension(savedPath, ".txt")));
        }
        candidates.Add(Path.Combine(folder, verseName + ".txt"));
        return candidates.FirstOrDefault(path => path is not null && File.Exists(path));
    }

    /// <summary>The path as saved if it still exists, else the same file name next to the verse file.</summary>
    private string? Resolve(string? savedPath)
    {
        if (string.IsNullOrWhiteSpace(savedPath))
            return null;
        string absolute = Path.IsPathRooted(savedPath) ? savedPath : Path.Combine(Path.GetDirectoryName(JsonPath)!, savedPath);
        if (File.Exists(absolute))
            return absolute;
        string sibling = Path.Combine(Path.GetDirectoryName(JsonPath)!, Path.GetFileName(savedPath.Replace('\\', '/')));
        return File.Exists(sibling) ? sibling : null;
    }
}
