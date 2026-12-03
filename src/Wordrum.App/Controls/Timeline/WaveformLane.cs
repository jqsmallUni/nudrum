using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Wordrum.Audio;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The waveform: one vertical line per pixel column for the peaks, with the RMS (loudness) level inside it.
/// <para>
/// Drawing it is the most expensive part of the timeline, so it is cached as screen-wide image tiles at fixed
/// positions for the current zoom. Scrolling draws the cached tiles shifted; scrolling into new territory draws
/// just the one new tile, and tiles more than a screen away are dropped. A zoom invalidates every tile, so while
/// zooming the old tiles are stretched as a preview and redrawn sharp once zooming pauses for <see cref="ZoomSettle"/>.
/// Tiles are drawn at the display's scaling, so the waveform stays sharp on high-DPI screens.
/// </para>
/// <para>
/// Inside a tile, all columns go into one stroked geometry, which measured fastest. A filled outline looks
/// equivalent but is up to 200× slower for Skia on jagged real-world audio. Uses the peak pyramid at every zoom
/// except the most extreme, where it reads the raw samples. Click or drag to move the playhead.
/// </para>
/// </summary>
public sealed class WaveformLane : TimelineLane
{
    private static readonly TimeSpan ZoomSettle = TimeSpan.FromMilliseconds(120);

    // Reused between tiles so drawing allocates nothing per column. Rendering only happens on the UI thread.
    private float[] mins = [];
    private float[] maxs = [];
    private float[] rmss = [];

    private TileSet? tiles;
    private DispatcherTimer? settleTimer;
    private Control? settleTarget;
    private double previewPixelsPerSecond;
    private bool zoomSettled;

    /// <summary>Tiles for one zoom level and lane shape. Tile k covers <c>[k, k + 1) × TileSeconds</c>; null means no audio there.</summary>
    private sealed record TileSet(DecodedAudio Audio, double PixelsPerSecond, double TileWidth, double Height, double Scaling)
    {
        public Dictionary<long, RenderTargetBitmap?> Tiles { get; } = [];

        public double TileSeconds => TileWidth / PixelsPerSecond;

        public void Dispose()
        {
            // Draw lists the renderer still holds keep their own reference to a bitmap, so disposing here is safe.
            foreach (RenderTargetBitmap? tile in Tiles.Values)
                tile?.Dispose();
            Tiles.Clear();
        }
    }

    private readonly string title;
    private readonly Func<ITimelineHost, (DecodedAudio? Audio, PeakPyramid? Peaks, double Offset)> source;
    private readonly bool fill;
    private readonly double height;
    private readonly string? emptyText;

    /// <summary>The mix, filling the lane's space.</summary>
    public WaveformLane() : this("Waveform", host => (host.Audio, host.Peaks, 0), fill: true, height: 40, "No audio yet — import a file in the Project stage.")
    {
    }

    /// <summary>The mix in a short strip of fixed height: for seeking on pages where the waveform isn't the focus.</summary>
    public static WaveformLane Compact() => new("Waveform", host => (host.Audio, host.Peaks, 0), fill: false, height: 36, "No audio yet.");

    /// <summary>The mix filling whatever height there is, however little: the whole of a timeline shrunk to a strip.</summary>
    public static WaveformLane Strip() => new("", host => (host.Audio, host.Peaks, 0), fill: true, height: 0, null) { minimumFill = 0 };

    private double minimumFill = TimelineView.MinimumFillHeight;

    public override double MinimumFillHeight => minimumFill;

    /// <param name="source">What to draw: audio, its peaks, and its offset against the mix (a stem's sound at t + offset is the mix's at t).</param>
    public WaveformLane(string title, Func<ITimelineHost, (DecodedAudio? Audio, PeakPyramid? Peaks, double Offset)> source, bool fill, double height, string? emptyText)
    {
        this.title = title;
        this.source = source;
        this.fill = fill;
        this.height = height;
        this.emptyText = emptyText;
    }

    /// <summary>A stem's waveform, lined up with the mix.</summary>
    public static WaveformLane ForStem(StemKind kind) => new(
        kind == StemKind.Vocals ? "Vocals" : "Drums",
        host => host.Stem(kind) is { } stem ? (stem.Audio, stem.Peaks, stem.OffsetSeconds) : (null, null, 0),
        fill: false, height: 44,
        $"No {(kind == StemKind.Vocals ? "vocal" : "drum")} stem — import one in Project settings.");

    public override string Title => title;

    public override bool Fill => fill;

    public override double Height => height;

    public override ChangeScope DependsOn => ChangeScope.Audio;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        double mid = lane.Size.Height / 2;
        context.DrawLine(TimelinePalette.Centre, new Point(0, mid), new Point(lane.Size.Width, mid));

        (DecodedAudio? sourceAudio, PeakPyramid? sourcePeaks, double offset) = source(lane.Host);
        if (sourceAudio is not { } audio || sourcePeaks is not { } peaks || lane.Size.Width < 1 || lane.Size.Height < 1)
        {
            tiles?.Dispose();
            tiles = null;
            if (sourceAudio is null && emptyText is not null)
                context.DrawText(TimelinePalette.Label(emptyText, fill ? 12 : 11, TimelinePalette.MutedText), new Point(12, mid - 8));
            return;
        }

        double scaling = TopLevel.GetTopLevel(lane.View)?.RenderScaling ?? 1;
        double pps = lane.Viewport.PixelsPerSecond;
        double tileWidth = Math.Ceiling(lane.Size.Width);
        bool sameShape = tiles is { } t && ReferenceEquals(t.Audio, audio) && t.TileWidth == tileWidth && t.Height == lane.Size.Height && t.Scaling == scaling;

        if (sameShape && tiles!.PixelsPerSecond != pps && !zoomSettled && tiles.Tiles.Count > 0)
        {
            // Zooming: stretch the old tiles now, and redraw sharp once the zoom stops changing.
            if (pps != previewPixelsPerSecond)
            {
                previewPixelsPerSecond = pps;
                RestartSettleTimer(lane.View);
            }
            foreach ((long k, RenderTargetBitmap? tile) in tiles.Tiles)
            {
                if (tile is not null)
                    context.DrawImage(tile, WholeBitmap(tile),
                        new Rect(lane.Viewport.ToX(k * tiles.TileSeconds - offset), 0, tileWidth * pps / tiles.PixelsPerSecond, tiles.Height));
            }
            return;
        }

        zoomSettled = false;
        if (!sameShape || tiles!.PixelsPerSecond != pps)
        {
            tiles?.Dispose();
            tiles = new TileSet(audio, pps, tileWidth, lane.Size.Height, scaling);
        }

        // Tiles are in the source's own time; a stem's is the mix's plus its offset.
        long first = (long)Math.Floor((lane.VisibleStartSeconds + offset) / tiles.TileSeconds);
        long last = (long)Math.Floor((lane.VisibleEndSeconds + offset) / tiles.TileSeconds);

        foreach (long k in tiles.Tiles.Keys.Where(k => k < first - 1 || k > last + 1).ToList())
        {
            tiles.Tiles[k]?.Dispose();
            tiles.Tiles.Remove(k);
        }

        // Position every tile from one rounded origin, so neighbours always meet exactly with no seam.
        double origin = Math.Round(lane.Viewport.ToX(first * tiles.TileSeconds - offset) * scaling) / scaling;
        for (long k = first; k <= last; k++)
        {
            if (!tiles.Tiles.TryGetValue(k, out RenderTargetBitmap? tile))
            {
                tile = CreateTile(tiles, peaks, k);
                tiles.Tiles[k] = tile;
            }
            if (tile is not null)
                context.DrawImage(tile, WholeBitmap(tile), new Rect(origin + (k - first) * tileWidth, 0, tileWidth, tiles.Height));
        }
    }

    // DrawImage's source rectangle is in bitmap pixels, not DIPs: at 150% scaling a DIP-sized source would crop the tile.
    private static Rect WholeBitmap(Bitmap bitmap) => new(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height);

    private RenderTargetBitmap? CreateTile(TileSet set, PeakPyramid peaks, long k)
    {
        double startSeconds = k * set.TileSeconds;
        if (startSeconds + set.TileSeconds <= 0 || startSeconds >= set.Audio.DurationSeconds)
            return null;

        // One column per device pixel.
        var pixelSize = new PixelSize((int)Math.Ceiling(set.TileWidth * set.Scaling), (int)Math.Ceiling(set.Height * set.Scaling));
        double secondsPerColumn = 1 / (set.PixelsPerSecond * set.Scaling);
        if (!Summarise(set.Audio, peaks, startSeconds, secondsPerColumn, pixelSize.Width, out int first, out int last))
            return null;

        var bitmap = new RenderTargetBitmap(pixelSize, new Vector(96 * set.Scaling, 96 * set.Scaling));
        double mid = set.Height / 2;
        double scale = mid * 0.95;
        double pixel = 1 / set.Scaling;
        using (DrawingContext context = bitmap.CreateDrawingContext())
        {
            context.DrawGeometry(null, new ImmutablePen(TimelinePalette.Waveform, pixel),
                Columns(first, last, pixel, x => mid - maxs[x] * scale, x => mid - mins[x] * scale + pixel));
            context.DrawGeometry(null, new ImmutablePen(TimelinePalette.WaveformRms, pixel),
                Columns(first, last, pixel, x => mid - rmss[x] * scale, x => mid + rmss[x] * scale));
        }
        return bitmap;
    }

    private void RestartSettleTimer(Control target)
    {
        settleTarget = target;
        if (settleTimer is null)
        {
            settleTimer = new DispatcherTimer { Interval = ZoomSettle };
            settleTimer.Tick += (_, _) =>
            {
                settleTimer.Stop();
                zoomSettled = true;
                settleTarget?.InvalidateVisual();
            };
        }
        settleTimer.Stop();
        settleTimer.Start();
    }

    /// <summary>Fills the per-column buffers for the columns that contain audio.</summary>
    private bool Summarise(DecodedAudio audio, PeakPyramid peaks, double startSeconds, double secondsPerColumn, int columns, out int first, out int last)
    {
        if (mins.Length < columns)
        {
            mins = new float[columns];
            maxs = new float[columns];
            rmss = new float[columns];
        }

        PeakLevel? level = peaks.LevelFor(audio.SampleRate * secondsPerColumn);
        first = -1;
        last = -1;
        for (int x = 0; x < columns; x++)
        {
            long fromFrame = (long)((startSeconds + x * secondsPerColumn) * audio.SampleRate);
            long toFrame = (long)((startSeconds + (x + 1) * secondsPerColumn) * audio.SampleRate);
            if (toFrame <= 0)
                continue;
            if (fromFrame >= audio.FrameCount)
                break;

            fromFrame = Math.Max(0, fromFrame);
            toFrame = Math.Min(audio.FrameCount, Math.Max(toFrame, fromFrame + 1));
            (mins[x], maxs[x], rmss[x]) = level is null ? FromSamples(audio, fromFrame, toFrame) : FromLevel(level, fromFrame, toFrame);
            if (first < 0)
                first = x;
            last = x;
        }
        return first >= 0;
    }

    /// <summary>One vertical line per column, all in one geometry so Skia strokes them in a single call.</summary>
    private static StreamGeometry Columns(int first, int last, double pixel, Func<int, double> top, Func<int, double> bottom)
    {
        var geometry = new StreamGeometry();
        using StreamGeometryContext path = geometry.Open();
        for (int x = first; x <= last; x++)
        {
            double px = (x + 0.5) * pixel;
            path.BeginFigure(new Point(px, top(x)), isFilled: false);
            path.LineTo(new Point(px, bottom(x)));
            path.EndFigure(isClosed: false);
        }
        return geometry;
    }

    private static (float Min, float Max, float Rms) FromLevel(PeakLevel level, long fromFrame, long toFrame)
    {
        int first = (int)(fromFrame / level.FramesPerBin);
        int last = (int)Math.Min(level.BinCount - 1, Math.Max(first, (toFrame - 1) / level.FramesPerBin));
        float min = 0, max = 0, rms = 0;
        for (int b = first; b <= last; b++)
        {
            min = Math.Min(min, level.Min[b]);
            max = Math.Max(max, level.Max[b]);
            rms = Math.Max(rms, level.Rms[b]);
        }
        return (min, max, rms);
    }

    private static (float Min, float Max, float Rms) FromSamples(DecodedAudio audio, long fromFrame, long toFrame)
    {
        int channels = audio.Channels;
        float min = 0, max = 0;
        double sumSquares = 0;
        long count = 0;
        for (long i = fromFrame * channels; i < Math.Min(toFrame * channels, audio.Samples.LongLength); i++)
        {
            float s = audio.Samples[i];
            min = Math.Min(min, s);
            max = Math.Max(max, s);
            sumSquares += s * s;
            count++;
        }
        return (min, max, count > 0 ? (float)Math.Sqrt(sumSquares / count) : 0);
    }

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (!e.GetCurrentPoint(lane.View).Properties.IsLeftButtonPressed)
            return false;
        lane.Host.Seek(lane.Viewport.ToSeconds(position.X));
        return true;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (captured)
            lane.Host.Seek(lane.Viewport.ToSeconds(position.X));
    }
}
