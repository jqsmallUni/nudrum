using System.Security.Cryptography;
using Wordrum.Audio;
using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Layout.Scene;

namespace Wordrum.Export.Tests;

/// <summary>Records what it is given instead of encoding: settings, and a hash of every frame.</summary>
internal sealed class RecordingEncoder(params VideoFormat[] formats) : IVideoEncoder
{
    public IReadOnlySet<VideoFormat> SupportedFormats { get; } = new HashSet<VideoFormat>(formats.Length == 0 ? [VideoFormat.H264Mp4] : formats);
    public VideoEncodeSettings? Settings { get; private set; }
    public string? Destination { get; private set; }
    public List<string> FrameHashes { get; } = [];
    public bool Finished { get; private set; }
    public int? CancelAfterFrames { get; init; }
    public CancellationTokenSource? ToCancel { get; init; }

    public Task BeginAsync(VideoEncodeSettings settings, string destination, CancellationToken cancellationToken = default)
    {
        Settings = settings;
        Destination = destination;
        return Task.CompletedTask;
    }

    public ValueTask WriteFrameAsync(ReadOnlyMemory<byte> bgraPixels, CancellationToken cancellationToken = default)
    {
        Assert.Equal(Settings!.Width * Settings.Height * 4, bgraPixels.Length);
        FrameHashes.Add(Convert.ToHexString(SHA256.HashData(bgraPixels.Span)));
        if (FrameHashes.Count == CancelAfterFrames)
            ToCancel?.Cancel();
        return ValueTask.CompletedTask;
    }

    public Task FinishAsync(CancellationToken cancellationToken = default)
    {
        Finished = true;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public class FrameExporterTests : IDisposable
{
    // 120 BPM from 1 s: "Back" is sung at 1 s, "block" at 1.75 s.
    private const string Verse = """
        {
          "timing": [1.0, 3.0, 4],
          "notes": [
            ["Back",  0, 1, 1, 2, false, "white"],
            ["on",    1, 2, 1, 2, false, "white"],
            ["the",   1, 1, 1, 2, false, "white"],
            ["block", 3, 2, 1, 1, false, "#FF0000"]
          ]
        }
        """;

    private readonly SceneCompiler compiler = new();

    private CompiledScene Scene() => compiler.Compile(LegacyJsonImporter.Import(Verse));

    private static ExportRequest Request(double start = 0.5, double end = 2.5, int fps = 30) =>
        new() { StartSeconds = start, EndSeconds = end, Width = 320, Height = 180, FramesPerSecond = fps };

    [Fact]
    public void Frames_sample_start_plus_n_over_fps()
    {
        ExportRequest request = Request(fps: 30);

        Assert.Equal(60, request.FrameCount);
        Assert.Equal(0.5, request.FrameTime(0), 12);
        Assert.Equal(0.5 + 59 / 30.0, request.FrameTime(59), 12);
        Assert.Equal(61, Request(0, 2.0001, 30).FrameCount); // a partial last frame still gets drawn
        Assert.Equal(61 / 30.0, Request(0, 2.0001, 30).DurationSeconds, 12); // …and the video is long enough to keep it
    }

    [Theory]
    [InlineData(1920, 1080, 1080, 1920, 1080)]
    [InlineData(1920, 1080, 720, 1280, 720)]
    [InlineData(1080, 1920, 2160, 2160, 3840)]
    [InlineData(1000, 1000, 333, 334, 334)]  // rounded to even
    public void Sizes_keep_the_canvas_aspect_and_are_even(int canvasW, int canvasH, int shortSide, int w, int h)
    {
        Assert.Equal((w, h), FrameExporter.SizeFor(canvasW, canvasH, shortSide));
    }

    [Fact]
    public async Task Exports_every_frame_then_finishes()
    {
        var encoder = new RecordingEncoder();
        var audio = new DecodedAudio(1000, 1, new float[5000]);
        var progress = new List<ExportProgress>();

        await FrameExporter.ExportAsync(Scene(), Request() with { Audio = audio }, encoder, "out.mp4", new SyncProgress(progress));

        Assert.Equal(60, encoder.FrameHashes.Count);
        Assert.True(encoder.Finished);
        Assert.Equal("out.mp4", encoder.Destination);
        Assert.Equal(0.5, encoder.Settings!.AudioStartSeconds, 12);
        Assert.Equal(2.0, encoder.Settings.DurationSeconds, 12);
        Assert.Same(audio, encoder.Settings.Audio);
        Assert.Equal(new ExportProgress(60, 60), progress[^1]);
        Assert.NotEqual(encoder.FrameHashes[0], encoder.FrameHashes[^1]); // the verse appears
    }

    [Fact]
    public async Task Exporting_twice_gives_identical_frames()
    {
        CompiledScene scene = Scene();
        var first = new RecordingEncoder();
        var second = new RecordingEncoder();

        await FrameExporter.ExportAsync(scene, Request(), first, "a.mp4");
        await FrameExporter.ExportAsync(Scene(), Request(), second, "b.mp4"); // a fresh compile, too

        Assert.Equal(first.FrameHashes, second.FrameHashes);
    }

    [Fact]
    public async Task Cancelling_stops_without_finishing()
    {
        var cancel = new CancellationTokenSource();
        var encoder = new RecordingEncoder { CancelAfterFrames = 5, ToCancel = cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FrameExporter.ExportAsync(Scene(), Request(), encoder, "out.mp4", cancellationToken: cancel.Token));

        Assert.Equal(5, encoder.FrameHashes.Count);
        Assert.False(encoder.Finished);
    }

    [Fact]
    public async Task Rejects_an_empty_range_and_unsupported_formats()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => FrameExporter.ExportAsync(Scene(), Request(2, 2), new RecordingEncoder(), "x"));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            FrameExporter.ExportAsync(Scene(), Request() with { Format = VideoFormat.ProRes4444Mov }, new RecordingEncoder(VideoFormat.H264Mp4), "x"));
    }

    public void Dispose() => compiler.Dispose();

    /// <summary>Progress&lt;T&gt; posts asynchronously; this records synchronously so the test can read it right away.</summary>
    private sealed class SyncProgress(List<ExportProgress> into) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => into.Add(value);
    }
}
