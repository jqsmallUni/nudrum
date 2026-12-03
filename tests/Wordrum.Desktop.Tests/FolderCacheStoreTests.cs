using Wordrum.Audio;
using Wordrum.Core.Platform;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public sealed class FolderCacheStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "wordrum-cache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static CacheKey Key(string artifact) => new(artifact, "0123abcd", CacheKey.HashOf("p"), 1);

    [Fact]
    public async Task Entries_read_back_and_a_missing_one_is_null()
    {
        var store = new FolderCacheStore(folder);

        await store.WriteAsync(Key("a"), new byte[] { 1, 2, 3 });

        Assert.Equal([1, 2, 3], await store.TryReadAsync(Key("a")));
        Assert.Null(await store.TryReadAsync(Key("b")));
        Assert.Null(await new FolderCacheStore(Path.Combine(folder, "nowhere")).TryReadAsync(Key("a")));
    }

    [Fact]
    public async Task Past_its_limit_the_least_recently_used_entries_go()
    {
        var store = new FolderCacheStore(folder, maximumBytes: 250);
        await store.WriteAsync(Key("old"), new byte[100]);
        File.SetLastWriteTimeUtc(Path.Combine(folder, Key("old") + ".bin"), DateTime.UtcNow.AddHours(-2));
        await store.WriteAsync(Key("used"), new byte[100]);
        File.SetLastWriteTimeUtc(Path.Combine(folder, Key("used") + ".bin"), DateTime.UtcNow.AddHours(-3));
        await store.TryReadAsync(Key("used")); // reading it makes it the most recent

        await store.WriteAsync(Key("new"), new byte[100]);

        Assert.Null(await store.TryReadAsync(Key("old")));
        Assert.NotNull(await store.TryReadAsync(Key("used")));
        Assert.NotNull(await store.TryReadAsync(Key("new")));
    }

    [Fact]
    public async Task Clear_empties_it()
    {
        var store = new FolderCacheStore(folder);
        await store.WriteAsync(Key("a"), new byte[] { 1 });

        await store.ClearAsync();

        Assert.Null(await store.TryReadAsync(Key("a")));
    }

    [Fact]
    public void A_project_folder_keeps_its_cache_in_its_cache_folder()
    {
        var storage = new FolderProjectStorage(folder);

        var cache = Assert.IsType<FolderCacheStore>(storage.Cache);
        Assert.Equal(Path.Combine(folder, "cache"), cache.FolderPath);
    }

    [Fact]
    public void The_model_output_key_follows_the_vocal_and_window()
    {
        var vocal = new DecodedAudio(44100, 2, new float[44100 * 2 * 60]);

        CacheKey key = DesktopVocalAligner.EmissionKey("ab12", vocal, 10, 40)!.Value;

        Assert.Equal(key, DesktopVocalAligner.EmissionKey("ab12", vocal, 10, 40));
        Assert.NotEqual(key, DesktopVocalAligner.EmissionKey("ab13", vocal, 10, 40));
        Assert.NotEqual(key, DesktopVocalAligner.EmissionKey("ab12", vocal, 10.5, 40));
        Assert.NotEqual(key, DesktopVocalAligner.EmissionKey("ab12", vocal, 10, 39));
        Assert.Null(DesktopVocalAligner.EmissionKey("", vocal, 10, 40));
    }
}
