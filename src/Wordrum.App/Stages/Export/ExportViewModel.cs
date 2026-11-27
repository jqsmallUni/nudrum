using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Platform;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Export;
using Wordrum.Layout.Scene;
using Wordrum.Rendering;

namespace Wordrum.App.Stages.Export;

/// <summary>A preset export range: a verse, or the whole song.</summary>
public sealed record ExportRange(string Name, double StartSeconds, double EndSeconds)
{
    public override string ToString() => $"{Name} ({Format(StartSeconds)}–{Format(EndSeconds)})";

    internal static string Format(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss\.f");
}

/// <summary>An output size: the canvas scaled so its shorter side is <see cref="ShortSide"/> pixels.</summary>
public sealed record ExportSize(int ShortSide, int Width, int Height)
{
    public override string ToString() => $"{ShortSide}p · {Width}×{Height}";
}

public sealed record ExportFormatOption(VideoFormat Format, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Which parts of the display a video shows: everything, or one layer for compositing in an editor.</summary>
public enum ExportLayer
{
    Everything,
    LyricsOnly,
    DrumsOnly
}

public sealed record ExportLayerOption(ExportLayer Layer, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Export inspector (Docs/PLAN.md §9): range, size, frame rate, format, layer and audio, then the offscreen frame loop
/// with progress. The video shows exactly what the preview shows at each frame's time.
/// </summary>
public sealed partial class ExportViewModel : ObservableObject
{
    private static readonly int[] ShortSides = [720, 1080, 1440, 2160];

    private readonly ProjectWorkspace workspace;
    private readonly DisplayEngine display;
    private readonly IPlatform platform;
    private CancellationTokenSource? cancel;

    [ObservableProperty]
    private ExportRange? selectedRange;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeSummary))]
    private decimal startSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeSummary))]
    private decimal endSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeSummary))]
    private ExportSize? selectedSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeSummary))]
    private int framesPerSecond = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBeTransparent), nameof(BackgroundText))]
    private ExportFormatOption? selectedFormat;

    /// <summary>Lyrics and drums together, or one of them alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundText))]
    private ExportLayerOption layer = Layers[0];

    /// <summary>Leave the background clear (ProRes only, which has alpha), so the video can be laid over another.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundText))]
    private bool transparentBackground;

    public static ExportLayerOption[] Layers { get; } =
    [
        new(ExportLayer.Everything, "Lyrics and drums"),
        new(ExportLayer.LyricsOnly, "Lyrics only"),
        new(ExportLayer.DrumsOnly, "Drums only")
    ];

    public bool CanBeTransparent => SelectedFormat?.Format == VideoFormat.ProRes4444Mov;

    /// <summary>What the video's background will be, for the caption under the layer choice.</summary>
    public string BackgroundText => CanBeTransparent && TransparentBackground
        ? "The background is left clear (alpha), for laying the video over others in an editor."
        : Layer.Layer == ExportLayer.Everything
            ? "The background is the canvas colour (Background page)."
            : "The layer is drawn over the canvas colour (Background page): black suits Add or Screen blending, a green key colour suits chroma keying."
              + (CanBeTransparent ? "" : " ProRes can leave it clear instead.");

    /// <summary>A layer on its own is usually wanted see-through, where the format allows it.</summary>
    partial void OnLayerChanged(ExportLayerOption value)
    {
        if (value.Layer != ExportLayer.Everything)
            TransparentBackground = true;
    }

    [ObservableProperty]
    private bool includeAudio = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(CancelCommand), nameof(LocateFfmpegCommand))]
    private bool isExporting;

    [ObservableProperty]
    private double progress;

    [ObservableProperty]
    private string progressText = "";

    public ExportViewModel(ProjectWorkspace workspace, DisplayEngine display, IPlatform platform)
    {
        this.workspace = workspace;
        this.display = display;
        this.platform = platform;
        Formats = [.. new[]
        {
            new ExportFormatOption(VideoFormat.H264Mp4, "H.264 · .mp4"),
            new ExportFormatOption(VideoFormat.ProRes4444Mov, "ProRes 4444 · .mov (large, with alpha)")
        }.Where(option => platform.Export.Formats.Contains(option.Format))];
        SelectedFormat = Formats.FirstOrDefault();

        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace || (e.Scope & (ChangeScope.Sections | ChangeScope.TempoMap | ChangeScope.Layout | ChangeScope.Audio)) != 0)
                Refresh(keepRange: e.Kind != ChangeKind.Replace);
        };
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ProjectWorkspace.HasProject) or nameof(ProjectWorkspace.Audio))
                Refresh(keepRange: true);
        };
        Refresh(keepRange: false);
    }

    public ObservableCollection<ExportRange> Ranges { get; } = [];

    public ObservableCollection<ExportSize> Sizes { get; } = [];

    public int[] FrameRates { get; } = [30, 60];

    public IReadOnlyList<ExportFormatOption> Formats { get; }

    public bool HasAudio => workspace.Audio is not null;

    public bool CanEdit => !IsExporting;

    public bool IsAvailable => platform.Export.IsAvailable;

    public string EncoderStatus => platform.Export.Status;

    /// <summary>"0:42.0 long · 1260 frames".</summary>
    public string RangeSummary
    {
        get
        {
            double length = (double)(EndSeconds - StartSeconds);
            if (length <= 0)
                return "The end must come after the start.";
            int frames = (int)Math.Ceiling(length * FramesPerSecond - 1e-9);
            return $"{ExportRange.Format(length)} long · {frames} frames";
        }
    }

    partial void OnSelectedRangeChanged(ExportRange? value)
    {
        if (value is null)
            return;
        StartSeconds = Math.Round((decimal)value.StartSeconds, 3);
        EndSeconds = Math.Round((decimal)value.EndSeconds, 3);
    }

    /// <summary>Rebuilds the range and size choices from the project, keeping the user's picks where they still apply.</summary>
    private void Refresh(bool keepRange)
    {
        Project? project = workspace.Project;
        string? rangeName = SelectedRange?.Name;
        int? shortSide = SelectedSize?.ShortSide;

        Ranges.Clear();
        if (project is not null)
        {
            TempoMap map = project.Song.TempoMap;
            foreach (Section section in project.Song.Sections)
                Ranges.Add(new ExportRange(section.Name.Length > 0 ? section.Name : "Verse", map.SecondsAt(section.Start), map.SecondsAt(section.End)));
            double songEnd = workspace.Audio?.DurationSeconds ?? project.Song.Audio?.DurationSeconds ?? 0;
            if (songEnd <= 0 && map.HasGrid)
                songEnd = map.Sections[^1].EndSeconds;
            if (songEnd > 0)
                Ranges.Add(new ExportRange("Whole song", 0, songEnd));
        }

        CanvasSettings canvas = project?.Visualisation.Layout.Canvas ?? new CanvasSettings();
        Sizes.Clear();
        foreach (int side in ShortSides)
        {
            (int w, int h) = FrameExporter.SizeFor(canvas.Width, canvas.Height, side);
            Sizes.Add(new ExportSize(side, w, h));
        }
        SelectedSize = Sizes.FirstOrDefault(s => s.ShortSide == (shortSide ?? 1080)) ?? Sizes[1];

        (decimal start, decimal end) = (StartSeconds, EndSeconds);
        SelectedRange = Ranges.FirstOrDefault(r => r.Name == rangeName) ?? Ranges.FirstOrDefault();
        if (keepRange && rangeName is not null && end > start)
            (StartSeconds, EndSeconds) = (start, end);

        OnPropertyChanged(nameof(HasAudio));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(EncoderStatus));
        ExportCommand.NotifyCanExecuteChanged();
    }

    private bool CanExport() => !IsExporting && workspace.HasProject && platform.Export.IsAvailable;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        if (workspace.Ui is not { } ui || SelectedSize is not { } size || SelectedFormat is not { } format || workspace.Project is not { } project)
            return;
        if (EndSeconds <= StartSeconds)
        {
            workspace.Report("The export range is empty: its end must come after its start.");
            return;
        }

        string suggested = SelectedRange is { Name: not "Whole song" } range ? $"{project.Meta.Name} - {range.Name}" : project.Meta.Name;
        suggested += Layer.Layer switch { ExportLayer.LyricsOnly => " (lyrics)", ExportLayer.DrumsOnly => " (drums)", _ => "" };
        string? destination;
        try
        {
            destination = await platform.Export.PickDestinationAsync(ui.StorageProvider, suggested, format.Format);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            workspace.Report(e.Message);
            return;
        }
        if (destination is null)
            return;

        await display.Idle; // export the scene for the project as it is now
        CompiledScene scene = display.Scene;
        var request = new ExportRequest
        {
            StartSeconds = (double)StartSeconds,
            EndSeconds = (double)EndSeconds,
            Width = size.Width,
            Height = size.Height,
            FramesPerSecond = FramesPerSecond,
            Format = format.Format,
            Audio = IncludeAudio ? workspace.Audio : null,
            Paint = PaintFor(Layer.Layer, CanBeTransparent && TransparentBackground)
        };

        IsExporting = true;
        Progress = 0;
        cancel = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        double videoSeconds = request.EndSeconds - request.StartSeconds;
        var reporter = new Progress<ExportProgress>(p =>
        {
            Progress = p.Fraction;
            double speed = clock.Elapsed.TotalSeconds > 0 ? p.Frame / (double)request.FramesPerSecond / clock.Elapsed.TotalSeconds : 0;
            ProgressText = $"Frame {p.Frame} of {p.FrameCount} · {speed:0.0}× real time";
        });
        workspace.Report($"Exporting {Path.GetFileName(destination)}…");

        try
        {
            IVideoEncoder encoder = platform.Export.CreateEncoder();
            await using (encoder)
            {
                CancellationToken token = cancel.Token;
                await platform.BackgroundRunner.RunAsync<bool>(async _ =>
                {
                    await FrameExporter.ExportAsync(scene, request, encoder, destination, reporter, token);
                    return true;
                }, cancellationToken: token);
            }
            ProgressText = $"Done in {clock.Elapsed:m\\:ss} ({videoSeconds / Math.Max(0.001, clock.Elapsed.TotalSeconds):0.0}× real time).";
            workspace.Report($"Exported {ExportRange.Format(videoSeconds)} of video to {destination}.");
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Cancelled.";
            workspace.Report("Export cancelled; the partial file was removed.");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            ProgressText = "Failed.";
            workspace.Report($"Export failed: {e.Message}");
            DebugOutput.WriteLine(e);
        }
        finally
        {
            cancel.Dispose();
            cancel = null;
            IsExporting = false;
        }
    }

    /// <summary>What an export paints: the chosen layer, over the background unless it's left clear.</summary>
    public static PaintOptions PaintFor(ExportLayer layer, bool transparent) => new()
    {
        Background = !transparent,
        Lyrics = layer != ExportLayer.DrumsOnly,
        Drums = layer != ExportLayer.LyricsOnly
    };

    private bool CanCancel() => IsExporting;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => cancel?.Cancel();

    private bool CanLocate() => !IsExporting;

    [RelayCommand(CanExecute = nameof(CanLocate))]
    private async Task LocateFfmpegAsync()
    {
        if (workspace.Ui is not { } ui)
            return;
        if (await platform.Export.LocateEncoderAsync(ui.StorageProvider))
            workspace.Report(platform.Export.Status);
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(EncoderStatus));
        ExportCommand.NotifyCanExecuteChanged();
    }
}
