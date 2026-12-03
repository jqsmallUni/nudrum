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

    public FakeDecoder Decoder { get; } = new();

    public IAudioDecoder AudioDecoder => Decoder;

    public IBackgroundRunner BackgroundRunner { get; } = new InlineRunner();

    public IProjectStorage? StartupProject { get; } = startupProject;

    public IAudioOutput CreateAudioOutput() => Output;

    public FakeExport FakeExport { get; } = new();

    public IExportPlatform Export => FakeExport;

    public ISharedWordList SharedWordList { get; } = new InMemorySharedWordList();

    /// <summary>The syllable aligner, if a test gives one.</summary>
    public IVocalAligner? VocalAligner { get; set; }

    /// <summary>Trained drum models, if a test gives any.</summary>
    public IReadOnlyList<IDrumTranscriber> DrumTranscribers { get; set; } = [];

    /// <summary>The stem separator, if a test gives one.</summary>
    public IStemSeparator? StemSeparator { get; set; }

    /// <summary>What "create project" picks; null cancels.</summary>
    public IProjectStorage? NewProjectTarget { get; set; }

    public Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName) => Task.FromResult(NewProjectTarget);

    /// <summary>Projects findable by location (see <see cref="InMemoryProjectStorage.Location"/>).</summary>
    public Dictionary<string, IProjectStorage> Projects { get; } = [];

    public IProjectStorage? ProjectAt(string location) => Projects.GetValueOrDefault(location);

    public Task<IProjectStorage?> PickExistingProjectAsync(IStorageProvider storageProvider) => Task.FromResult<IProjectStorage?>(null);

    public Task<IProjectStorage?> PickVerseFileAsync(IStorageProvider storageProvider) => Task.FromResult<IProjectStorage?>(null);

    /// <summary>Every file decodes to <see cref="Audio"/>: ten seconds of silence unless a test sets it.</summary>
    internal sealed class FakeDecoder : IAudioDecoder
    {
        public DecodedAudio Audio { get; set; } = new(1000, 1, new float[10_000]);

        public Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Audio);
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
    /// <summary>When set, Play throws it (a device that can't be opened).</summary>
    public Exception? PlayFails { get; set; }

    public void Play() => IsPlaying = PlayFails is null ? true : throw PlayFails;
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

/// <summary>Writes two small files as the "separated" vocals and drums.</summary>
internal sealed class FakeSeparator : IStemSeparator
{
    public string Name => "Fake";

    public bool IsAvailable { get; set; } = true;

    public string Status => IsAvailable ? "Fake separator" : "Not installed";

    public int Runs { get; private set; }

    /// <summary>What the last run was given.</summary>
    public DecodedAudio? LastInput { get; private set; }

    public async Task<SeparatedStems> SeparateAsync(DecodedAudio mix, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Runs++;
        LastInput = mix;
        string folder = Path.Combine(Path.GetTempPath(), "wordrum-fake-stems-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string vocals = Path.Combine(folder, "vocals.wav"), drums = Path.Combine(folder, "drums.wav");
        await File.WriteAllBytesAsync(vocals, [1, 2, 3], cancellationToken);
        await File.WriteAllBytesAsync(drums, [4, 5, 6], cancellationToken);
        progress?.Report(1);
        return new SeparatedStems(folder, vocals, drums);
    }

    public Task<bool> LocateAsync(IStorageProvider storageProvider) => Task.FromResult(false);
}

/// <summary>
/// Answers with the times a test sets (in the vocal's time) for the verse's own first line through the last line
/// <see cref="ChooseLast"/> picks (the first candidate by default), and records what it was asked.
/// </summary>
internal sealed class FakeVocalAligner(params double?[] times) : IVocalAligner
{
    public bool IsAvailable => true;

    public string Status => "Fake aligner";

    public Func<IReadOnlyList<int>, int>? ChooseLast { get; set; }

    /// <summary>Which syllables the fake answer calls doubtful, if a test sets it.</summary>
    public IReadOnlyList<bool>? Doubtful { get; set; }

    public (double From, double To, IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> Lines, IReadOnlyList<int> First, IReadOnlyList<int> Last)? Last { get; private set; }

    public AlignmentCache? Cache { get; private set; }

    public IReadOnlyList<AlignmentAnchor>? Anchors { get; private set; }

    public Task<VocalAlignment> AlignAsync(DecodedAudio vocal, double fromSeconds, double toSeconds,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> lines, IReadOnlyList<int> firstLines, IReadOnlyList<int> lastLines,
        IReadOnlyList<AlignmentAnchor>? anchors = null, AlignmentCache? cache = null, CancellationToken cancellationToken = default)
    {
        Last = (fromSeconds, toSeconds, lines, firstLines, lastLines);
        Cache = cache;
        Anchors = anchors;
        return Task.FromResult(new VocalAlignment(firstLines[^1], ChooseLast?.Invoke(lastLines) ?? lastLines[0], times, Doubtful));
    }
}
