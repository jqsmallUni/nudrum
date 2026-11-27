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

    public FakeExport FakeExport { get; } = new();

    public IExportPlatform Export => FakeExport;

    public ISharedWordList SharedWordList { get; } = new InMemorySharedWordList();

    /// <summary>What "create project" picks; null cancels.</summary>
    public IProjectStorage? NewProjectTarget { get; set; }

    public Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName) => Task.FromResult(NewProjectTarget);

    /// <summary>Projects findable by location (see <see cref="InMemoryProjectStorage.Location"/>).</summary>
    public Dictionary<string, IProjectStorage> Projects { get; } = [];

    public IProjectStorage? ProjectAt(string location) => Projects.GetValueOrDefault(location);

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

    public string? Location { get; init; }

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

/// <summary>Export that "saves" to a fixed name and counts the frames it is given.</summary>
internal sealed class FakeExport : IExportPlatform
{
    public bool IsAvailable => true;
    public string Status => "Fake encoder";
    public IReadOnlySet<Wordrum.Export.VideoFormat> Formats { get; } = new HashSet<Wordrum.Export.VideoFormat> { Wordrum.Export.VideoFormat.H264Mp4 };
    public string? Destination { get; set; } = "out.mp4";
    public CountingEncoder? LastEncoder { get; private set; }

    public Wordrum.Export.IVideoEncoder CreateEncoder() => LastEncoder = new CountingEncoder();

    public Task<string?> PickDestinationAsync(IStorageProvider storageProvider, string suggestedName, Wordrum.Export.VideoFormat format) => Task.FromResult(Destination);

    public Task<bool> LocateEncoderAsync(IStorageProvider storageProvider) => Task.FromResult(false);
}

internal sealed class CountingEncoder : Wordrum.Export.IVideoEncoder
{
    public IReadOnlySet<Wordrum.Export.VideoFormat> SupportedFormats { get; } = new HashSet<Wordrum.Export.VideoFormat> { Wordrum.Export.VideoFormat.H264Mp4 };
    public Wordrum.Export.VideoEncodeSettings? Settings { get; private set; }
    public int Frames { get; private set; }
    public bool Finished { get; private set; }

    public Task BeginAsync(Wordrum.Export.VideoEncodeSettings settings, string destination, CancellationToken cancellationToken = default)
    {
        Settings = settings;
        return Task.CompletedTask;
    }

    public ValueTask WriteFrameAsync(ReadOnlyMemory<byte> bgraPixels, CancellationToken cancellationToken = default)
    {
        Frames++;
        return ValueTask.CompletedTask;
    }

    public Task FinishAsync(CancellationToken cancellationToken = default)
    {
        Finished = true;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
