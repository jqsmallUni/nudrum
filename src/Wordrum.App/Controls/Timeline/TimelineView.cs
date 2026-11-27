using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// Time on x, lanes stacked on y. Built from separate layers so a change redraws only what it affects:
/// <code>
///   LabelColumn      lane names in a fixed column on the left    redraws only when lanes change
///   GridLayer        bar and beat lines, behind everything       redraws on scroll/zoom and tempo-map edits
///   LaneControl × n  one per lane                                 redraws on scroll/zoom and its own DependsOn scope
///   PlayheadLayer    a 2 px line moved by a transform             never redraws; moving it repaints a thin strip
/// </code>
/// Avalonia keeps each control's last drawing, so unchanged layers cost nothing. Mouse wheel scrolls;
/// Ctrl + wheel zooms around the pointer.
/// </summary>
public sealed class TimelineView : Panel
{
    public static readonly StyledProperty<ITimelineHost?> HostProperty =
        AvaloniaProperty.Register<TimelineView, ITimelineHost?>(nameof(Host));

    public static readonly StyledProperty<TimelineViewport?> ViewportProperty =
        AvaloniaProperty.Register<TimelineView, TimelineViewport?>(nameof(Viewport));

    public static readonly StyledProperty<double> PlayheadSecondsProperty =
        AvaloniaProperty.Register<TimelineView, double>(nameof(PlayheadSeconds));

    /// <summary>Width of the lane-name column. Time starts at its right edge.</summary>
    public const double LabelWidth = 72;

    private readonly LabelColumn labels;
    private readonly GridLayer grid;
    private readonly PlayheadLayer playhead;
    private readonly TranslateTransform playheadOffset = new();
    private readonly List<LaneControl> laneControls = [];

    public TimelineView()
    {
        ClipToBounds = true;
        Focusable = true;
        labels = new LabelColumn(this);
        grid = new GridLayer(this) { ClipToBounds = true };
        playhead = new PlayheadLayer { RenderTransform = playheadOffset };
        Children.Add(labels);
        Children.Add(grid);
        Children.Add(playhead);
        Lanes.CollectionChanged += (_, _) => RebuildLanes();
    }

    /// <summary>The width that shows time: everything right of the label column.</summary>
    public double TrackWidth => Math.Max(0, Bounds.Width - LabelWidth);

    public ITimelineHost? Host
    {
        get => GetValue(HostProperty);
        set => SetValue(HostProperty, value);
    }

    public TimelineViewport? Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public double PlayheadSeconds
    {
        get => GetValue(PlayheadSecondsProperty);
        set => SetValue(PlayheadSecondsProperty, value);
    }

    /// <summary>The least height a filling lane (the waveform) gets before the timeline scrolls instead.</summary>
    public const double MinimumFillHeight = 120;

    public AvaloniaList<TimelineLane> Lanes { get; } = [];

    /// <summary>
    /// While set, every layer draws this grid instead of the project's: used to show a beat drag live before it's
    /// committed. Set it, then call <see cref="RedrawAll"/>.
    /// </summary>
    internal TempoMap? PreviewTempoMap { get; set; }

    internal TimelineLaneContext? ContextFor(Control layer) =>
        Host is { } host && Viewport is { } viewport ? new TimelineLaneContext(layer, layer.Bounds.Size, viewport, host, this) : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HostProperty && attached)
        {
            if (change.OldValue is ITimelineHost oldHost)
                oldHost.Changed -= OnHostChanged;
            if (change.NewValue is ITimelineHost newHost)
                newHost.Changed += OnHostChanged;
            RedrawAll();
        }
        else if (change.Property == ViewportProperty && attached)
        {
            if (change.OldValue is TimelineViewport oldViewport)
                oldViewport.Changed -= OnViewportChanged;
            if (change.NewValue is TimelineViewport newViewport)
                newViewport.Changed += OnViewportChanged;
            RedrawAll();
        }
        else if (change.Property == PlayheadSecondsProperty)
        {
            MovePlayhead();
        }
    }

    // Each page has its own timeline, all sharing one host and viewport, so only listen while on screen.
    private bool attached;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        attached = true;
        if (Host is { } host) host.Changed += OnHostChanged;
        if (Viewport is { } viewport) viewport.Changed += OnViewportChanged;
        RedrawAll();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        attached = false;
        if (Host is { } host) host.Changed -= OnHostChanged;
        if (Viewport is { } viewport) viewport.Changed -= OnViewportChanged;
    }

    private void OnViewportChanged(object? sender, EventArgs e) => RedrawAll();

    private void OnHostChanged(object? sender, ChangeScope scope)
    {
        if ((scope & ChangeScope.TempoMap) != 0)
            grid.InvalidateVisual();
        foreach (LaneControl control in laneControls)
        {
            if ((control.Lane.DependsOn & scope) != 0)
                control.InvalidateVisual();
        }
    }

    internal void RedrawAll()
    {
        grid.InvalidateVisual();
        foreach (LaneControl control in laneControls)
            control.InvalidateVisual();
        MovePlayhead();
    }

    private void MovePlayhead()
    {
        double x = Viewport?.ToX(PlayheadSeconds) ?? -10;
        playheadOffset.X = LabelWidth + x - PlayheadLayer.Thickness / 2;
        playhead.IsVisible = x >= 0 && x <= TrackWidth;
    }

    private void RebuildLanes()
    {
        foreach (LaneControl old in laneControls)
            Children.Remove(old);
        laneControls.Clear();

        foreach (TimelineLane lane in Lanes)
        {
            var control = new LaneControl(this, lane);
            laneControls.Add(control);
            Children.Insert(Children.Count - 1, control); // below the playhead
        }
        InvalidateMeasure();
        labels.InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (Control child in Children)
            child.Measure(availableSize);
        // Inside a scroll viewer the height is unbounded: ask for every lane's height, with room for the filling lanes
        // to be useful. The scroll viewer then gives at least the visible height, and filling lanes take what's spare.
        double wanted = Lanes.Sum(l => l.Fill ? l.MinimumFillHeight : l.Height);
        return new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? wanted : Math.Max(wanted, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double trackWidth = Math.Max(0, finalSize.Width - LabelWidth);
        labels.Arrange(new Rect(0, 0, Math.Min(LabelWidth, finalSize.Width), finalSize.Height));
        grid.Arrange(new Rect(LabelWidth, 0, trackWidth, finalSize.Height));

        double fixedHeight = Lanes.Where(l => !l.Fill).Sum(l => l.Height);
        int fillCount = Lanes.Count(l => l.Fill);
        double fillShare = fillCount == 0 ? 0 : Math.Max(0, (finalSize.Height - fixedHeight) / fillCount);
        double top = 0;
        foreach (LaneControl control in laneControls)
        {
            double height = control.Lane.Fill ? Math.Max(control.Lane.MinimumFillHeight, fillShare) : control.Lane.Height;
            control.Arrange(new Rect(LabelWidth, top, trackWidth, height));
            top += height;
        }

        playhead.Arrange(new Rect(0, 0, PlayheadLayer.Thickness, finalSize.Height));
        MovePlayhead();
        labels.InvalidateVisual(); // lane heights may have changed
        return finalSize;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Viewport is not { } viewport)
            return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // Shift + wheel scrolls the lanes vertically (the timeline sits in a scroll viewer).
            if (this.FindAncestorOfType<ScrollViewer>() is { } scroller)
            {
                scroller.Offset = scroller.Offset.WithY(Math.Clamp(scroller.Offset.Y - (e.Delta.Y + e.Delta.X) * 40, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
                e.Handled = true;
            }
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            viewport.ZoomAt(Math.Max(0, e.GetPosition(this).X - LabelWidth), Math.Pow(1.2, e.Delta.Y));
        else
            viewport.ScrollByPixels(-(e.Delta.Y + e.Delta.X) * 60);
        e.Handled = true;
    }

    /// <summary>The lane names, in a column that doesn't scroll.</summary>
    private sealed class LabelColumn : Control
    {
        private readonly TimelineView owner;

        public LabelColumn(TimelineView owner)
        {
            this.owner = owner;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(TimelinePalette.LaneBackground, new Rect(Bounds.Size));
            foreach (LaneControl control in owner.laneControls)
            {
                Rect lane = control.Bounds;
                FormattedText text = TimelinePalette.Label(control.Lane.Title, 11, TimelinePalette.MutedText);
                double y = control.Lane.Fill ? lane.Top + 8 : lane.Top + (lane.Height - text.Height) / 2;
                context.DrawText(text, new Point(8, y));
                context.DrawLine(TimelinePalette.Separator, new Point(0, lane.Bottom), new Point(Bounds.Width, lane.Bottom));
            }
            context.DrawLine(TimelinePalette.Separator, new Point(Bounds.Width - 0.5, 0), new Point(Bounds.Width - 0.5, Bounds.Height));
        }
    }

    /// <summary>The background and the bar/beat lines behind every lane.</summary>
    private sealed class GridLayer : Control
    {
        private const double MinimumSpacing = 6;
        private readonly TimelineView owner;

        public GridLayer(TimelineView owner)
        {
            this.owner = owner;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(TimelinePalette.Background, new Rect(Bounds.Size));
            if (owner.ContextFor(this) is not { } lane || lane.TempoMap is not { HasGrid: true } map)
                return;

            double height = Bounds.Height;
            bool drawBeats = TimelineGrid.BeatSpacing(map, lane) >= MinimumSpacing;
            double lastBeat = TimelineGrid.LastVisibleBeat(map, lane);
            foreach (BeatSection section in map.Sections)
            {
                double ex = lane.Viewport.ToX(section.EndSeconds);
                if (ex >= 0 && ex <= Bounds.Width)
                    context.DrawLine(TimelinePalette.BarLine, new Point(ex, 0), new Point(ex, height));
            }
            foreach ((int bar, int firstBeat) in TimelineGrid.VisibleBars(map, lane, MinimumSpacing))
            {
                double x = lane.Viewport.ToX(map.SecondsAtBeat(firstBeat));
                context.DrawLine(TimelinePalette.BarLine, new Point(x, 0), new Point(x, height));
                if (!drawBeats)
                    continue;

                int nextBar = map.FirstBeatOfBar(bar + 1);
                for (int beat = firstBeat + 1; beat < nextBar && beat <= lastBeat; beat++)
                {
                    double bx = lane.Viewport.ToX(map.SecondsAtBeat(beat));
                    context.DrawLine(TimelinePalette.BeatLine, new Point(bx, 0), new Point(bx, height));
                }
            }
        }
    }

    /// <summary>One lane: draws it, and routes the pointer to it.</summary>
    private sealed class LaneControl(TimelineView owner, TimelineLane lane) : Control
    {
        private bool captured;

        public TimelineLane Lane { get; } = lane;

        public override void Render(DrawingContext context)
        {
            // A transparent fill makes the whole lane hit-testable, including parts with nothing drawn.
            var rect = new Rect(Bounds.Size);
            context.FillRectangle(Brushes.Transparent, rect);
            if (owner.ContextFor(this) is not { } laneContext)
                return;

            using (context.PushClip(rect))
                Lane.Render(context, laneContext);
            context.DrawLine(TimelinePalette.Separator, rect.BottomLeft, rect.BottomRight);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            owner.Focus();
            if (owner.ContextFor(this) is not { } laneContext)
                return;

            if (Lane.OnPressed(e, e.GetPosition(this), laneContext))
            {
                captured = true;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (owner.ContextFor(this) is not { } laneContext)
                return;

            Point position = e.GetPosition(this);
            Lane.OnMoved(e, position, laneContext, captured);
            if (!captured)
            {
                Cursor? cursor = Lane.CursorAt(position, laneContext);
                if (!ReferenceEquals(Cursor, cursor))
                    Cursor = cursor;
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!captured || owner.ContextFor(this) is not { } laneContext)
                return;

            captured = false;
            e.Pointer.Capture(null);
            Lane.OnReleased(e, e.GetPosition(this), laneContext);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (captured && owner.ContextFor(this) is { } laneContext)
                Lane.OnCaptureLost(laneContext);
            captured = false;
        }
    }

    /// <summary>The playhead. It draws once; playback only changes its transform.</summary>
    private sealed class PlayheadLayer : Control
    {
        public const double Thickness = 2;

        public PlayheadLayer() => IsHitTestVisible = false;

        public override void Render(DrawingContext context) =>
            context.DrawLine(TimelinePalette.Playhead, new Point(Thickness / 2, 0), new Point(Thickness / 2, Bounds.Height));
    }
}
