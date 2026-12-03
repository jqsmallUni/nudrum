using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.Core.Tests.Persistence;

public class CacheBlobTests
{
    [Fact]
    public void Scalars_and_arrays_read_back_exactly()
    {
        byte[] bytes = CacheBlob.Write([86.1328125, -0.5], [[1f, 2.5f, float.NaN], [], [-3f]]);

        var (scalars, arrays) = CacheBlob.Read(bytes)!.Value;

        Assert.Equal([86.1328125, -0.5], scalars);
        Assert.Equal(3, arrays.Length);
        Assert.Equal(1f, arrays[0][0]);
        Assert.Equal(2.5f, arrays[0][1]);
        Assert.True(float.IsNaN(arrays[0][2]));
        Assert.Empty(arrays[1]);
        Assert.Equal([-3f], arrays[2]);
    }

    [Fact]
    public void Anything_else_is_a_miss()
    {
        byte[] bytes = CacheBlob.Write([1], [[1f, 2f]]);

        Assert.Null(CacheBlob.Read([]));
        Assert.Null(CacheBlob.Read(bytes.AsSpan(0, bytes.Length - 1))); // cut short
        Assert.Null(CacheBlob.Read([.. bytes, 0])); // trailing bytes
        Assert.Null(CacheBlob.Read("not a cache entry at all"u8));
    }

    [Fact]
    public async Task The_memory_cache_drops_the_least_recently_used_entries_past_its_limit()
    {
        var store = new MemoryCacheStore();
        var a = new CacheKey("a", "x", "p", 1);
        var b = new CacheKey("b", "x", "p", 1);
        var c = new CacheKey("c", "x", "p", 1);
        int third = (int)(MemoryCacheStore.MaximumBytes / 3) + 1;

        await store.WriteAsync(a, new byte[third]);
        await store.WriteAsync(b, new byte[third]);
        await store.TryReadAsync(a); // a is now more recent than b
        await store.WriteAsync(c, new byte[third]);

        Assert.NotNull(await store.TryReadAsync(a));
        Assert.Null(await store.TryReadAsync(b));
        Assert.NotNull(await store.TryReadAsync(c));
    }

    [Fact]
    public void Keys_differ_with_any_part()
    {
        var key = new CacheKey("onsets", "abc", CacheKey.HashOf("44100|2"), 1);

        Assert.NotEqual(key.ToString(), (key with { InputsHash = "abd" }).ToString());
        Assert.NotEqual(CacheKey.HashOf("44100|2"), CacheKey.HashOf("48000|2"));
        Assert.NotEqual(key.ToString(), (key with { AlgorithmVersion = 2 }).ToString());
        Assert.Null(CacheKey.InputsOf(""));
        Assert.Null(CacheKey.InputsOf(null));
    }
}
