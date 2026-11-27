using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Workspace;
using Wordrum.Core.Model;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The timeline as a panel: a title, optional page tools, a Fit button, and the lanes (ruler, sections, beats, waveform).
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

    private Transport? transport;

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
    }

    private void BuildLanes()
    {
        Timeline.Lanes.Clear();
        Timeline.Lanes.AddRange([new RulerLane(), new SectionLane(), new BeatMarkerLane()]);
        // Keyframes are off for now, so there is no keyframe lane; ShowKeyframeLane is kept for when they return.
        if (ShowSyllableLane)
            Timeline.Lanes.Add(new SyllableLane());
        Timeline.Lanes.AddRange([new WaveformLane(), WaveformLane.ForStem(StemKind.Vocals), WaveformLane.ForStem(StemKind.Drums)]);
    }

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
