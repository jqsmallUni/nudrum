using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Audio;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.App.Tests;

internal sealed class FakePlatform(IProjectStorage? startupProject = null) : IPlatform
{
    public FakeAudioOutput Output { get; } = new();

    public IAudioDecoder AudioDecoder { get; } = new FakeDecoder();

    public IBackgroundRunner BackgroundRunner { get; } = new InlineRunner();

    public IProjectStorage? StartupProject { get; } = startupProject;

    public IAudioOutput CreateAudioOutput() => Output;

    /// <summary>What "create project" picks; null cancels.</summary>
    public IProjectStorage? NewProjectTarget { get; set; }

    public Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName) => Task.FromResult(NewProjectTarget);

    public Task<IProjectStorage?> PickExistingProjectAsync(IStorageProvider storageProvider) => Task.FromResult<IProjectStorage?>(null);

    public Task<IProjectStorage?> PickVerseFileAsync(IStorageProvider storageProvider) => Task.FromResult<IProjectStorage?>(null);

    /// <summary>Every file decodes to ten seconds of silence.</summary>
    private sealed class FakeDecoder : IAudioDecoder
    {
        public Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DecodedAudio(1000, 1, new float[10_000]));
    }

    private sealed class InlineRunner : IBackgroundRunner
    {
        public async Task<T> RunAsync<T>(Func<IWorkContext, ValueTask<T>> work, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            await work(new Context(cancellationToken));

        private sealed class Context(CancellationToken cancellationToken) : IWorkContext
        {
            public CancellationToken CancellationToken { get; } = cancellationToken;
            public void ReportProgress(double fraction) { }
            public ValueTask YieldAsync() => ValueTask.CompletedTask;
        }
    }
}

/// <summary>A controllable clock: tests set the position directly.</summary>
internal sealed class FakeAudioOutput : IAudioOutput
{
    public bool IsPlaying { get; set; }
    public double PositionSeconds { get; set; }
    public bool ClicksEnabled { get; set; }
    public float ClickVolume { get; set; } = 1f;
    public IReadOnlyList<Click> Clicks { get; private set; } = [];
    public DecodedAudio? Loaded { get; private set; }

    public event EventHandler? PlaybackEnded;

    public void Load(DecodedAudio? audio) => Loaded = audio;
    public void Play() => IsPlaying = true;
    public void Pause() => IsPlaying = false;
    public void Seek(double seconds) => PositionSeconds = seconds;
    public void SetClicks(IReadOnlyList<Click> clicks) => Clicks = clicks;
    public void End() => PlaybackEnded?.Invoke(this, EventArgs.Empty);
    public void Dispose() { }
}

/// <summary>A Transcriber verse file held in memory: read-only, with its audio at the path the file names.</summary>
internal sealed class InMemoryVerseStorage(string json, string? lyrics = null) : IProjectStorage
{
    public string DisplayName => "Verse";

    public bool CanSave => false;

    public Task<Project> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Wordrum.Core.Import.LegacyJsonImporter.Import(json, new Wordrum.Core.Import.LegacyImportOptions { LyricsText = lyrics }));

    public Task SaveAsync(Project project, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream>(new MemoryStream([9, 9, 9]));
}

internal sealed class InMemoryProjectStorage(Project project) : IProjectStorage
{
    private readonly Dictionary<string, byte[]> files = new() { ["audio/song.wav"] = [1, 2, 3] };

    public IReadOnlyDictionary<string, byte[]> Files => files;

    public string? SavedJson { get; private set; } = ProjectSerializer.Serialize(project);

    public string DisplayName => "Memory";

    public Task<Project> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(ProjectSerializer.Deserialize(SavedJson!));

    public Task SaveAsync(Project project, CancellationToken cancellationToken = default)
    {
        SavedJson = ProjectSerializer.Serialize(project);
        return Task.CompletedTask;
    }

    public async Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        await source.CopyToAsync(copy, cancellationToken);
        string path = $"{packageFolder}/{fileName}";
        files[path] = copy.ToArray();
        return path;
    }

    public Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream>(new MemoryStream(files[relativePath]));
}
