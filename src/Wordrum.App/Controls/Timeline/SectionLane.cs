using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// Verse and other sections. Click to select, drag an edge to resize (snaps to bar lines), double-click empty
/// space to add an 8-bar section, right-click to delete.
/// </summary>
public sealed class SectionLane : TimelineLane
{
    private const double EdgeHitWidth = 5;
    private const int NewSectionBars = 8;

    private (SectionId Id, bool IsStart)? dragEdge;
    private Tick dragTick;

    public override string Title => "Verses";

    public override double Height => 34;

    public override ChangeScope DependsOn => ChangeScope.TempoMap | ChangeScope.Sections;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        if (lane.Host.Project is not { } project || !lane.HasBeatGrid)
            return;

        TempoMap map = lane.TempoMap!; // the preview grid while a beat is being dragged
        double height = lane.Size.Height;
        for (int i = 0; i < project.Song.Sections.Length; i++)
        {
            Section section = project.Song.Sections[i];
            Tick start = dragEdge is { IsStart: true } d && d.Id == section.Id ? dragTick : section.Start;
            Tick end = dragEdge is { IsStart: false } e && e.Id == section.Id ? dragTick : section.End;

            double x0 = lane.Viewport.ToX(map.SecondsAt(start));
            double x1 = lane.Viewport.ToX(map.SecondsAt(end));
            if (x1 < 0 || x0 > lane.Size.Width)
                continue;

            var rect = new Rect(x0, 14, Math.Max(1, x1 - x0), height - 16);
            bool selected = lane.Host.SelectedSection == section.Id;
            context.DrawRectangle(TimelinePalette.SectionFills[i % TimelinePalette.SectionFills.Length],
                selected ? TimelinePalette.SelectedSectionBorder : TimelinePalette.SectionBorder, rect, 3, 3);

            using (context.PushClip(rect))
                context.DrawText(TimelinePalette.Label(section.Name, 11), new Point(Math.Max(x0, 0) + 6, rect.Top + 2));
        }
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane) =>
        EdgeAt(position, lane) is null ? null : TimelinePalette.ResizeCursor;

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (lane.Host.Project is not { } project || !lane.HasBeatGrid)
            return false;

        PointerPointProperties buttons = e.GetCurrentPoint(lane.View).Properties;
        Section? under = SectionAt(position, lane);

        if (buttons.IsRightButtonPressed)
        {
            if (under is not null)
            {
                lane.Host.SelectedSection = under.Id;
                var delete = new MenuItem { Header = $"Delete \"{under.Name}\"" };
                delete.Click += (_, _) => lane.Host.Execute(ProjectCommands.DeleteSection(under.Id));
                new ContextMenu { ItemsSource = new[] { delete } }.Open(lane.View);
            }
            return false;
        }

        if (!buttons.IsLeftButtonPressed)
            return false;

        if (EdgeAt(position, lane) is { } edge)
        {
            Section section = project.Song.Sections.First(s => s.Id == edge.Id);
            dragEdge = edge;
            dragTick = edge.IsStart ? section.Start : section.End;
            lane.Host.SelectedSection = edge.Id;
            return true;
        }

        if (under is not null)
        {
            lane.Host.SelectedSection = under.Id;
        }
        else if (e.ClickCount == 2)
        {
            TempoMap map = project.Song.TempoMap;
            int bar = Math.Max(1, map.BarAt(map.TickAt(lane.Viewport.ToSeconds(position.X))).Bar);
            Tick start = Tick.FromBeats(map.FirstBeatOfBar(bar));
            Tick end = Tick.FromBeats(map.FirstBeatOfBar(bar + NewSectionBars));
            lane.Host.Execute(ProjectCommands.AddSection($"Section {project.Song.Sections.Length + 1}", start, end));
        }
        return false;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (!captured || dragEdge is null || lane.TempoMap is not { } map)
            return;

        dragTick = SnapToBar(map, lane.Viewport.ToSeconds(position.X));
        lane.Invalidate();
    }

    public override void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (dragEdge is { } edge)
        {
            Tick tick = dragTick;
            lane.Host.Execute(ProjectCommands.UpdateSection(edge.Id,
                s => edge.IsStart ? s with { Start = tick } : s with { End = tick },
                "Resize section"));
        }
        dragEdge = null;
        lane.Invalidate();
    }

    public override void OnCaptureLost(TimelineLaneContext lane)
    {
        dragEdge = null;
        lane.Invalidate();
    }

    private static Tick SnapToBar(TempoMap map, double seconds)
    {
        double beat = map.BeatAtSeconds(seconds);
        int bar = map.BarAt(Tick.FromBeats(Math.Floor(beat))).Bar;
        int thisBar = map.FirstBeatOfBar(bar), nextBar = map.FirstBeatOfBar(bar + 1);
        return Tick.FromBeats(beat - thisBar < nextBar - beat ? thisBar : nextBar);
    }

    private static Section? SectionAt(Point position, TimelineLaneContext lane)
    {
        if (lane.Host.Project is not { } project)
            return null;
        Tick tick = project.Song.TempoMap.TickAt(lane.Viewport.ToSeconds(position.X));
        return project.Song.Sections.FirstOrDefault(s => s.Start <= tick && tick < s.End);
    }

    private static (SectionId Id, bool IsStart)? EdgeAt(Point position, TimelineLaneContext lane)
    {
        if (lane.Host.Project is not { } project || !lane.HasBeatGrid)
            return null;

        TempoMap map = project.Song.TempoMap;
        foreach (Section section in project.Song.Sections)
        {
            if (Math.Abs(lane.Viewport.ToX(map.SecondsAt(section.Start)) - position.X) <= EdgeHitWidth)
                return (section.Id, true);
            if (Math.Abs(lane.Viewport.ToX(map.SecondsAt(section.End)) - position.X) <= EdgeHitWidth)
                return (section.Id, false);
        }
        return null;
    }
}
