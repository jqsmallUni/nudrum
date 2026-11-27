using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.App.Workspace;
using Wordrum.Audio;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>What lanes read and edit. The stage's view model provides it.</summary>
public interface ITimelineHost
{
    Project? Project { get; }

    DecodedAudio? Audio { get; }

    PeakPyramid? Peaks { get; }

    /// <summary>A loaded stem with its peaks and offset against the mix, or null.</summary>
    LoadedStem? Stem(StemKind kind);

    double DurationSeconds { get; }

    SectionId? SelectedSection { get; set; }

    /// <summary>Raised when something lanes draw may have changed. The scope says what, so only affected lanes redraw.</summary>
    event EventHandler<ChangeScope>? Changed;

    bool Execute(IEditCommand command);

    void Seek(double seconds);
}

/// <param name="View">The lane's own control: use it for pointer positions, context menus and redraws.</param>
/// <param name="Size">The lane's size. Lanes draw and receive pointer positions in their own coordinates, so x is timeline x.</param>
/// <param name="Timeline">The whole timeline, for previews that every lane should draw.</param>
public sealed record TimelineLaneContext(Control View, Size Size, TimelineViewport Viewport, ITimelineHost Host, TimelineView Timeline)
{
    /// <summary>The grid to draw: a preview while a beat is being dragged, otherwise the project's.</summary>
    public TempoMap? TempoMap => Timeline.PreviewTempoMap ?? Host.Project?.Song.TempoMap;

    public bool HasBeatGrid => TempoMap is { HasGrid: true };

    public double VisibleStartSeconds => Viewport.StartSeconds;

    public double VisibleEndSeconds => Viewport.ToSeconds(Size.Width);

    /// <summary>Redraws this lane only.</summary>
    public void Invalidate() => View.InvalidateVisual();
}

/// <summary>
/// One horizontal strip of the timeline. Lanes are pluggable so later stages can add their own
/// (syllables, drums, keyframes) to the same control (Docs/PLAN.md §8). Each lane gets its own control,
/// so it redraws only when its <see cref="DependsOn"/> scope changes, the view scrolls, or it asks to.
/// </summary>
public abstract class TimelineLane
{
    public abstract string Title { get; }

    /// <summary>Fixed height. Ignored when <see cref="Fill"/> is true.</summary>
    public virtual double Height => 40;

    /// <summary>When true the lane shares the leftover height with other filling lanes.</summary>
    public virtual bool Fill => false;

    /// <summary>The least height a filling lane gets; below that the timeline scrolls.</summary>
    public virtual double MinimumFillHeight => TimelineView.MinimumFillHeight;

    /// <summary>Project changes that make this lane redraw.</summary>
    public virtual ChangeScope DependsOn => ChangeScope.All;

    public abstract void Render(DrawingContext context, TimelineLaneContext lane);

    /// <summary>Return true to capture the pointer, so the following moves and the release come to this lane.</summary>
    public virtual bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane) => false;

    public virtual void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured) { }

    public virtual void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane) { }

    public virtual void OnCaptureLost(TimelineLaneContext lane) { }

    public virtual Cursor? CursorAt(Point position, TimelineLaneContext lane) => null;
}
