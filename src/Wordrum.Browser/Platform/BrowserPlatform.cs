using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Audio;
using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Core.Platform;

namespace Wordrum.Browser.Platform;

/// <summary>
/// The browser's platform services. Phase 2 is a smoke test: open a Transcriber verse with its audio and play it.
/// Project packages (OPFS or the File System Access API) come later, so New, Open and Save as project aren't
/// available here yet.
/// </summary>
internal sealed class BrowserPlatform(Uri? page) : IPlatform
{
    public IAudioDecoder AudioDecoder { get; } = new WebAudioDecoder();

    public IBackgroundRunner BackgroundRunner { get; } = new InlineBackgroundRunner();

    /// <summary>A verse named in the page's query string (<c>verse</c>, <c>audio</c>, <c>lyrics</c>: URLs relative to the page).</summary>
    public IProjectStorage? StartupProject { get; } = UrlVerseStorage.FromQuery(page);

    public IAudioOutput CreateAudioOutput() => new WebAudioOutput();

    public IExportPlatform Export { get; } = new BrowserExport();

    public ISharedWordList SharedWordList { get; } = new InMemorySharedWordList();

    public Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName) =>
        throw new IOException("Saving projects isn't available in the browser yet.");

    public Task<IProjectStorage?> PickExistingProjectAsync(IStorageProvider storageProvider) =>
        throw new IOException("Opening projects isn't available in the browser yet; use Open verse.");

    /// <summary>
    /// The browser can't follow the absolute paths in a verse file, so the user picks the verse together with its
    /// audio (and optionally its lyrics .txt) in one go.
    /// </summary>
    public async Task<IProjectStorage?> PickVerseFileAsync(IStorageProvider storageProvider)
    {
        IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a verse .json together with its audio (and lyrics .txt)",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Verse, audio and lyrics") { Patterns = ["*.json", "*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.ogg", "*.txt"] }
            ]
        });
        if (files.Count == 0)
            return null;

        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (IStorageFile file in files)
        {
            await using Stream stream = await file.OpenReadAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            contents[file.Name] = copy.ToArray();
        }

        string? json = contents.Keys.FirstOrDefault(name => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        return json is null
            ? throw new IOException("Choose the verse's .json file as well as its audio.")
            : new PickedVerseStorage(json, contents);
    }
}

/// <summary>A verse downloaded from URLs given in the page's query string.</summary>
internal sealed class UrlVerseStorage(Uri page, string verse, string? audio, string? lyrics) : IProjectStorage
{
    private PickedVerseStorage? loaded;

    public static UrlVerseStorage? FromQuery(Uri? page)
    {
        if (page is null || string.IsNullOrEmpty(page.Query))
            return null;
        var query = page.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(kv => Uri.UnescapeDataString(kv[0]), kv => kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "", StringComparer.OrdinalIgnoreCase);
        return query.TryGetValue("verse", out string? verse) && verse.Length > 0
            ? new UrlVerseStorage(page, verse, query.GetValueOrDefault("audio"), query.GetValueOrDefault("lyrics"))
            : null;
    }

    public string DisplayName => Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(verse));

    public bool CanSave => false;

    public async Task<Project> LoadAsync(CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient { BaseAddress = page };
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string? url in new[] { verse, audio, lyrics })
        {
            if (!string.IsNullOrWhiteSpace(url))
                files[Path.GetFileName(Uri.UnescapeDataString(url))] = await http.GetByteArrayAsync(url, cancellationToken);
        }
        loaded = new PickedVerseStorage(Path.GetFileName(Uri.UnescapeDataString(verse)), files);
        return await loaded.LoadAsync(cancellationToken);
    }

    public Task SaveAsync(Project project, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse is read-only.");

    public Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse is read-only.");

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default) =>
        loaded?.OpenFileAsync(relativePath, cancellationToken) ?? throw new InvalidOperationException("Load the verse first.");
}

/// <summary>A verse and the files picked with it, held in memory. Read-only.</summary>
internal sealed class PickedVerseStorage(string jsonName, IReadOnlyDictionary<string, byte[]> files) : IProjectStorage
{
    private static readonly string[] AudioExtensions = [".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg"];

    public string DisplayName => Path.GetFileNameWithoutExtension(jsonName);

    public bool CanSave => false;

    public Task<Project> LoadAsync(CancellationToken cancellationToken = default)
    {
        string json = System.Text.Encoding.UTF8.GetString(files[jsonName]);
        LegacyVerseInfo info = LegacyJsonImporter.ReadInfo(json);
        string? lyricsName = FindByName(info.LyricsPath, [".txt"]) ?? files.Keys.FirstOrDefault(n => n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        string? lyrics = lyricsName is null ? null : System.Text.Encoding.UTF8.GetString(files[lyricsName]);
        Project project = LegacyJsonImporter.Import(json, new LegacyImportOptions { LyricsText = lyrics });

        // Point the audio at a picked file: the one the verse names, or else any audio picked with it.
        string? audioName = FindByName(info.AudioPath, AudioExtensions) ?? files.Keys.FirstOrDefault(IsAudio);
        project = project with
        {
            Song = project.Song with { Audio = audioName is null ? null : new AudioSource { Path = audioName } }
        };
        return Task.FromResult(project);
    }

    public Task SaveAsync(Project project, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse is read-only.");

    public Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A verse is read-only.");

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default) =>
        files.TryGetValue(relativePath, out byte[]? data)
            ? Task.FromResult<Stream>(new MemoryStream(data, writable: false))
            : throw new FileNotFoundException($"'{relativePath}' wasn't picked with the verse.", relativePath);

    private string? FindByName(string? savedPath, string[] extensions)
    {
        if (string.IsNullOrWhiteSpace(savedPath))
            return null;
        string name = Path.GetFileName(savedPath.Replace('\\', '/'));
        return files.ContainsKey(name) && extensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ? name : null;
    }

    private static bool IsAudio(string name) => AudioExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Runs work on the UI thread, since .NET on WebAssembly has no real background threads without cross-origin
/// isolation. Work that calls <see cref="IWorkContext.YieldAsync"/> lets the page redraw between chunks.
/// </summary>
internal sealed class InlineBackgroundRunner : IBackgroundRunner
{
    public async Task<T> RunAsync<T>(Func<IWorkContext, ValueTask<T>> work, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        return await work(new Context(progress, cancellationToken));
    }

    private sealed class Context(IProgress<double>? progress, CancellationToken cancellationToken) : IWorkContext
    {
        public CancellationToken CancellationToken { get; } = cancellationToken;

        public void ReportProgress(double fraction) => progress?.Report(fraction);

        public async ValueTask YieldAsync() => await Task.Yield();
    }
}
