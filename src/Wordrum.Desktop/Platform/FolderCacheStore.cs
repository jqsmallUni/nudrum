using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// The analysis cache as files in a project's <c>cache/</c> folder (Docs/PLAN.md §7.2), one per entry, named by its
/// key. An entry that stops matching (new audio, parameters or algorithm) is never read again and goes when the
/// folder passes <see cref="MaximumBytes"/>: the least recently used entries are deleted first. Deleting the folder
/// only costs recomputation.
/// </summary>
public sealed class FolderCacheStore(string folderPath, long maximumBytes = FolderCacheStore.MaximumBytes) : ICacheStore
{
    public const long MaximumBytes = 512L * 1024 * 1024;

    private const string Extension = ".bin";

    public string FolderPath { get; } = Path.GetFullPath(folderPath);

    private string PathOf(CacheKey key) => Path.Combine(FolderPath, key + Extension);

    public async Task<byte[]?> TryReadAsync(CacheKey key, CancellationToken cancellationToken = default)
    {
        string path = PathOf(key);
        try
        {
            byte[] data = await File.ReadAllBytesAsync(path, cancellationToken);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // marks it recently used
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // missing, or in use: a miss, never an error
        }
    }

    public async Task WriteAsync(CacheKey key, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            // Write beside it and swap it in, so a reader never sees half an entry.
            string temp = Path.Combine(FolderPath, $".{Guid.NewGuid():N}.tmp");
            await File.WriteAllBytesAsync(temp, data.ToArray(), cancellationToken);
            File.Move(temp, PathOf(key), overwrite: true);
            Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A cache that can't be written only costs recomputation next time.
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        if (Directory.Exists(FolderPath))
            foreach (string path in Directory.EnumerateFiles(FolderPath, "*" + Extension))
                TryDelete(path);
        return Task.CompletedTask;
    }

    private void Trim()
    {
        var files = new DirectoryInfo(FolderPath).EnumerateFiles("*" + Extension).OrderBy(f => f.LastWriteTimeUtc).ToList();
        long total = files.Sum(f => f.Length);
        foreach (FileInfo file in files)
        {
            if (total <= maximumBytes)
                break;
            total -= file.Length;
            TryDelete(file.FullName);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
