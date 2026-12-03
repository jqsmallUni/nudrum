using System.Collections.Concurrent;

namespace Wordrum.Core.Platform;

/// <summary>
/// An analysis cache that lasts as long as the app runs, for projects with nowhere to keep one (a Transcriber verse
/// opened read-only, the browser). Holds at most <see cref="MaximumBytes"/>, dropping the oldest entries first.
/// </summary>
public sealed class MemoryCacheStore : ICacheStore
{
    public const long MaximumBytes = 64L * 1024 * 1024;

    private readonly ConcurrentDictionary<string, (byte[] Data, long Stamp)> entries = new();
    private long clock;

    public Task<byte[]?> TryReadAsync(CacheKey key, CancellationToken cancellationToken = default)
    {
        if (!entries.TryGetValue(key.ToString(), out var entry))
            return Task.FromResult<byte[]?>(null);
        entries[key.ToString()] = (entry.Data, Interlocked.Increment(ref clock));
        return Task.FromResult<byte[]?>(entry.Data);
    }

    public Task WriteAsync(CacheKey key, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        entries[key.ToString()] = (data.ToArray(), Interlocked.Increment(ref clock));
        long total = entries.Values.Sum(e => (long)e.Data.Length);
        foreach (var old in entries.OrderBy(e => e.Value.Stamp).ToList())
        {
            if (total <= MaximumBytes)
                break;
            if (entries.TryRemove(old.Key, out var removed))
                total -= removed.Data.Length;
        }
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        entries.Clear();
        return Task.CompletedTask;
    }
}
