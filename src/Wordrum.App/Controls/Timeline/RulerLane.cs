using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>Time labels on top, bar numbers below (once there's a beat grid). Click or drag to move the playhead.</summary>
public sealed class RulerLane : TimelineLane
{
    private static readonly double[] TimeSteps = [0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120];
    private const double MinimumLabelSpacing = 70;
    private const double MinimumBarLabelSpacing = 28;

    public override string Title => "Time · bar";

    public override double Height => 36;

    public override ChangeScope DependsOn => ChangeScope.TempoMap;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        DrawTimeLabels(context, lane);
        if (lane.TempoMap is { HasGrid: true } map)
            DrawBarNumbers(context, lane, map);
    }

    private static void DrawTimeLabels(DrawingContext context, TimelineLaneContext lane)
    {
        double pps = lane.Viewport.PixelsPerSecond;
        double step = TimeSteps.FirstOrDefault(s => s * pps >= MinimumLabelSpacing, TimeSteps[^1]);
        double first = Math.Floor(lane.VisibleStartSeconds / step) * step;
        string format = step < 1 ? @"m\:ss\.ff" : @"m\:ss";

        for (double t = first; t <= lane.VisibleEndSeconds; t += step)
        {
            double x = lane.Viewport.ToX(t);
            context.DrawLine(TimelinePalette.Tick, new Point(x, 0), new Point(x, 6));
            context.DrawText(TimelinePalette.Label(TimeSpan.FromSeconds(t).ToString(format), 10, TimelinePalette.MutedText), new Point(x + 3, 2));
        }
    }

    private static void DrawBarNumbers(DrawingContext context, TimelineLaneContext lane, TempoMap map)
    {
        foreach ((int bar, int firstBeat) in TimelineGrid.VisibleBars(map, lane, MinimumBarLabelSpacing))
        {
            double x = lane.Viewport.ToX(map.SecondsAtBeat(firstBeat));
            context.DrawLine(TimelinePalette.Tick, new Point(x, 20), new Point(x, lane.Size.Height));
            context.DrawText(TimelinePalette.Label(bar.ToString(), 11), new Point(x + 3, 19));
        }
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
