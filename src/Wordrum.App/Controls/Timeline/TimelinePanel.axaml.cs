using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Workspace;
using Wordrum.Core.Model;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The timeline as a panel: a title, optional page tools, a Fit button, and the lanes (ruler, sections, beats, and
/// waveforms or, on the Drums page, a short mix strip and the drum lanes).
/// Its DataContext is the <see cref="BeatGridViewModel"/>, which every page shares, so zoom and scroll carry across pages.
/// While playing it pages the view to keep the playhead visible.
/// </summary>
public partial class TimelinePanel : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<TimelinePanel, string>(nameof(Title), "Timeline");

    public static readonly StyledProperty<object?> HeaderToolsProperty =
        AvaloniaProperty.Register<TimelinePanel, object?>(nameof(HeaderTools));

    /// <summary>Whether the Syllables lane is shown. Off for now; the lane is kept for when it's wanted again.</summary>
    public static readonly StyledProperty<bool> ShowSyllableLaneProperty =
        AvaloniaProperty.Register<TimelinePanel, bool>(nameof(ShowSyllableLane));

    /// <summary>Whether the ruler keyframe lane is shown (on the display pages).</summary>
    public static readonly StyledProperty<bool> ShowKeyframeLaneProperty =
        AvaloniaProperty.Register<TimelinePanel, bool>(nameof(ShowKeyframeLane));

    /// <summary>The Drums page: adds one lane per drum voice (rebuilt when voices are added or removed).</summary>
    public static readonly StyledProperty<Wordrum.App.Stages.Drums.DrumsViewModel?> DrumsProperty =
        AvaloniaProperty.Register<TimelinePanel, Wordrum.App.Stages.Drums.DrumsViewModel?>(nameof(Drums));

    private Transport? transport;
    private Wordrum.App.Stages.Drums.DrumsViewModel? watchedDrums;

    public Wordrum.App.Stages.Drums.DrumsViewModel? Drums
    {
        get => GetValue(DrumsProperty);
        set => SetValue(DrumsProperty, value);
    }

    public TimelinePanel()
    {
        InitializeComponent();
        BuildLanes();
    }

    public bool ShowSyllableLane
    {
        get => GetValue(ShowSyllableLaneProperty);
        set => SetValue(ShowSyllableLaneProperty, value);
    }

    public bool ShowKeyframeLane
    {
        get => GetValue(ShowKeyframeLaneProperty);
        set => SetValue(ShowKeyframeLaneProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowSyllableLaneProperty || change.Property == ShowKeyframeLaneProperty)
            BuildLanes();
        if (change.Property == DrumsProperty)
        {
            if (watchedDrums is not null)
            {
                watchedDrums.KitChanged -= OnKitChanged;
                watchedDrums.SelectionChanged -= OnDrumSelectionChanged;
            }
            watchedDrums = Drums;
            if (watchedDrums is not null)
            {
                watchedDrums.KitChanged += OnKitChanged;
                watchedDrums.SelectionChanged += OnDrumSelectionChanged;
            }
            BuildLanes();
        }
    }

    /// <summary>Below this height the timeline turns into a strip of waveform (with a little hysteresis on the way back).</summary>
    public const double CompactHeight = 140;
    private const double ExpandHeight = 160;

    /// <summary>
    /// Compact: the panel is too short for its lanes, so it shows only the mix's waveform filling the height, with no
    /// header, and clicking or dragging on it still moves the playhead.
    /// </summary>
    public bool IsCompact { get; private set; }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        bool compact = IsCompact ? e.NewSize.Height < ExpandHeight : e.NewSize.Height < CompactHeight;
        if (compact == IsCompact)
            return;
        IsCompact = compact;
        Header.IsVisible = !compact;
        Frame.Padding = compact ? new Thickness(2) : new Thickness(8);
        BuildLanes();
    }

    private void BuildLanes()
    {
        Timeline.Lanes.Clear();
        if (IsCompact)
        {
            Timeline.Lanes.Add(WaveformLane.Strip());
            return;
        }
        Timeline.Lanes.AddRange([new RulerLane(), new SectionLane(), new BeatMarkerLane()]);
        if (Drums is { } drums)
        {
            // A short strip of the mix to click or drag on to move the playhead, above the drum lanes.
            Timeline.Lanes.Add(WaveformLane.Compact());
            Timeline.Lanes.AddRange(drums.LaneOrder.Select(voice => new DrumLane(drums, voice)));
            Timeline.Lanes.Add(new ScrubLane()); // the space below the kit moves the playhead too
        }
        // Keyframes are off for now, so there is no keyframe lane; ShowKeyframeLane is kept for when they return.
        if (ShowSyllableLane)
            Timeline.Lanes.Add(new SyllableLane());
        // The Drums page has only its short mix strip (above), not the full-height waveforms.
        if (Drums is null)
            Timeline.Lanes.AddRange([new WaveformLane(), WaveformLane.ForStem(StemKind.Vocals), WaveformLane.ForStem(StemKind.Drums)]);
    }

    private void OnKitChanged(object? sender, EventArgs e) => BuildLanes();

    private void OnDrumSelectionChanged(object? sender, EventArgs e) => Timeline.RedrawAll();

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? HeaderTools
    {
        get => GetValue(HeaderToolsProperty);
        set => SetValue(HeaderToolsProperty, value);
    }

    private BeatGridViewModel? ViewModel => DataContext as BeatGridViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(ViewModel?.Workspace.Transport);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (TopLevel.GetTopLevel(this) is not null)
            Watch(ViewModel?.Workspace.Transport);
    }

    private void Watch(Transport? next)
    {
        if (transport is not null)
            transport.PropertyChanged -= OnTransportChanged;
        transport = next;
        if (transport is not null)
            transport.PropertyChanged += OnTransportChanged;
    }

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.PositionSeconds) && transport is { IsPlaying: true } && ViewModel is { } vm)
            vm.Viewport.Follow(transport.PositionSeconds, Timeline.TrackWidth);
        else if (e.PropertyName == nameof(Transport.DurationSeconds) && ViewModel is { } fitVm)
            fitVm.Viewport.Fit(fitVm.DurationSeconds, Timeline.TrackWidth);
    }

    private void OnFitClicked(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
            vm.Viewport.Fit(vm.DurationSeconds, Timeline.TrackWidth);
    }
}
