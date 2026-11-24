using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The beats of every beat section. Within a section beats are evenly spaced, so dragging a beat re-times that section
/// with its downbeat fixed; dragging a section's downbeat (ringed) slides the section. Drags stop where they'd make
/// sections overlap. The whole timeline previews a drag live, and it becomes one undo step on release. Right-click a
/// bar's first beat to split the section there, or a section's downbeat to merge it with the previous one.
/// When beats are too close together to grab, only downbeats are drawn (and draggable).
/// </summary>
public sealed class BeatMarkerLane : TimelineLane
{
    private const double HitRadius = 6;
    private const double MinimumMarkerSpacing = 6;

    private int? dragBeat;
    private double dragSeconds;
    private int? hoverBeat;

    public override string Title => "Beats";

    public override double Height => 46;

    public override ChangeScope DependsOn => ChangeScope.TempoMap;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        if (lane.TempoMap is not { HasGrid: true } map)
        {
            context.DrawText(TimelinePalette.Label("No beat grid yet — tap along while it plays, or type a BPM and generate one from the playhead.", 11, TimelinePalette.MutedText), new Point(60, 16));
            return;
        }

        double height = lane.Size.Height;
        bool thinned = false;
        var sectionStarts = Enumerable.Range(0, map.Sections.Length).Select(map.StartBeat).ToHashSet();
        foreach ((int beat, bool isDownbeat, bool isThinned) in DrawnBeats(lane, map))
        {
            thinned = isThinned;
            double x = lane.Viewport.ToX(map.SecondsAtBeat(beat));
            bool active = beat == hoverBeat || beat == dragBeat;

            context.DrawLine(isDownbeat ? TimelinePalette.DownbeatMarker : TimelinePalette.Marker, new Point(x, 14), new Point(x, height));
            bool sectionStart = sectionStarts.Contains(beat);
            double radius = sectionStart ? 5.5 : active ? 5 : 3.5;
            context.DrawEllipse(isDownbeat ? TimelinePalette.Accent : TimelinePalette.Text, sectionStart ? TimelinePalette.FirstBeatRing : null, new Point(x, 14), radius, radius);
        }

        DrawLabels(context, lane, map, height);

        if (thinned)
        {
            FormattedText hint = TimelinePalette.Label("Zoom in to drag individual beats", 10, TimelinePalette.MutedText);
            context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size.Width - hint.Width - 12, 0, hint.Width + 12, 14));
            context.DrawText(hint, new Point(lane.Size.Width - hint.Width - 6, 1));
        }
    }

    /// <summary>"4/4 · 92 BPM" at each beat section's downbeat.</summary>
    private static void DrawLabels(DrawingContext context, TimelineLaneContext lane, TempoMap map, double height)
    {
        for (int i = 0; i < map.Sections.Length; i++)
        {
            BeatSection section = map.Sections[i];
            double x = lane.Viewport.ToX(section.DownbeatSeconds);
            if (x < -160 || x > lane.Size.Width)
                continue;
            string text = $"{section.Numerator}/{section.Denominator} · {section.Bpm:0.##} BPM";
            context.DrawText(TimelinePalette.Label(text, 10, TimelinePalette.Accent), new Point(x + 6, height - 15));
        }
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane)
    {
        int? beat = HitTest(position, lane);
        if (beat != hoverBeat)
        {
            hoverBeat = beat;
            lane.Invalidate();
        }
        return beat is null ? null : TimelinePalette.ResizeCursor;
    }

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        PointerPointProperties buttons = e.GetCurrentPoint(lane.View).Properties;
        if (HitTest(position, lane) is not { } beat)
            return false;

        if (buttons.IsRightButtonPressed)
        {
            ShowMenu(lane, beat);
            return false;
        }
        if (!buttons.IsLeftButtonPressed)
            return false;

        dragBeat = beat;
        dragSeconds = lane.TempoMap!.SecondsAtBeat(beat);
        return true;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (!captured || dragBeat is not { } beat || lane.Host.Project?.Song.TempoMap is not { } committed)
            return;

        dragSeconds = lane.Viewport.ToSeconds(position.X);
        lane.Timeline.PreviewTempoMap = committed.WithBeatAt(beat, dragSeconds);
        lane.Timeline.RedrawAll();
    }

    public override void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane)
    {
        int? beat = dragBeat;
        EndDrag(lane);
        if (beat is { } b && lane.Host.Project?.Song.TempoMap is { } committed && dragSeconds != committed.SecondsAtBeat(b))
            lane.Host.Execute(TempoMapCommands.MoveBeat(b, dragSeconds));
    }

    public override void OnCaptureLost(TimelineLaneContext lane) => EndDrag(lane);

    private void EndDrag(TimelineLaneContext lane)
    {
        dragBeat = null;
        lane.Timeline.PreviewTempoMap = null;
        lane.Timeline.RedrawAll();
    }

    /// <summary>
    /// The beats on screen. When beats are closer than <see cref="MinimumMarkerSpacing"/>, only downbeats of every
    /// 1st/2nd/4th… bar are included. Drawing and hit testing both use this, so what you see is what you can grab.
    /// </summary>
    private static IEnumerable<(int Beat, bool IsDownbeat, bool IsThinned)> DrawnBeats(TimelineLaneContext lane, TempoMap map)
    {
        if (TimelineGrid.BeatSpacing(map, lane) >= MinimumMarkerSpacing)
        {
            foreach (int beat in map.Beats(TimelineGrid.FirstVisibleBeat(map, lane), TimelineGrid.LastVisibleBeat(map, lane)))
                yield return (beat, map.BarAt(Tick.FromBeats(beat)).BeatInBar == 0, false);
            yield break;
        }

        foreach ((_, int firstBeat) in TimelineGrid.VisibleBars(map, lane, MinimumMarkerSpacing))
            yield return (firstBeat, true, true);
    }

    private static int? HitTest(Point position, TimelineLaneContext lane)
    {
        if (lane.TempoMap is not { HasGrid: true } map)
            return null;

        int? best = null;
        double bestDistance = HitRadius;
        foreach ((int beat, _, _) in DrawnBeats(lane, map))
        {
            double distance = Math.Abs(lane.Viewport.ToX(map.SecondsAtBeat(beat)) - position.X);
            if (distance <= bestDistance)
            {
                best = beat;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static void ShowMenu(TimelineLaneContext lane, int beat)
    {
        if (lane.TempoMap is not { } map)
            return;

        int section = map.SectionIndexAtBeat(beat);
        bool sectionStart = map.StartBeat(section) == beat;
        bool barStart = map.BarAt(Tick.FromBeats(beat)).BeatInBar == 0;

        var items = new List<MenuItem>();
        if (sectionStart && section > 0)
            items.Add(Item("Merge with the previous beat section", TempoMapCommands.MergeWithPrevious(section), lane));
        else if (barStart && !sectionStart)
            items.Add(Item("Start a new beat section at this bar", TempoMapCommands.SplitSectionAt(beat), lane));
        else
            items.Add(new MenuItem { Header = sectionStart ? "The first downbeat: drag to move the grid" : "Right-click a bar's first beat to split the beat section there", IsEnabled = false });

        new ContextMenu { ItemsSource = items }.Open(lane.View);
    }

    private static MenuItem Item(string header, IEditCommand command, TimelineLaneContext lane)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => lane.Host.Execute(command);
        return item;
    }
}
