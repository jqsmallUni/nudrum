using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The ruler's keys: one thin row each for screen, loop, downbeat and height, with a diamond per key and its value.
/// Click a key to move the playhead to it; drag to move it (snaps to beats); right-click to delete it.
/// The key at the start of the song holds the starting value and can't be moved or deleted.
/// </summary>
public sealed class KeyframeLane : TimelineLane
{
    private const double RowHeight = 15;
    private const double Top = 2;
    private const double HitRadius = 6;

    private static readonly RulerParam[] Params = Enum.GetValues<RulerParam>();
    private static readonly IBrush KeyFill = new SolidColorBrush(Color.Parse("#F2B84B"));
    private static readonly IBrush FirstKeyFill = new SolidColorBrush(Color.Parse("#7A6A48"));
    private static readonly IPen KeyOutline = new Pen(new SolidColorBrush(Color.Parse("#141414")), 1);
    private static readonly IPen HoldLine = new Pen(new SolidColorBrush(Color.Parse("#3A3326")), 1);

    private (RulerParam Param, Tick From)? drag;
    private Tick dragTick;
    private bool dragMoved;

    public override string Title => "Ruler keys";

    public override double Height => Top * 2 + RowHeight * Params.Length;

    public override ChangeScope DependsOn => ChangeScope.Layout | ChangeScope.TempoMap;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        if (lane.Host.Project is not { } project || lane.TempoMap is not { HasGrid: true } map)
            return;
        RulerSettings ruler = project.Visualisation.Layout.Ruler;

        for (int row = 0; row < Params.Length; row++)
        {
            RulerParam param = Params[row];
            double y = Top + row * RowHeight + RowHeight / 2;
            context.DrawText(TimelinePalette.Label(KeyframeCommands.Name(param), 9, TimelinePalette.MutedText), new Point(4, y - 6));
            context.DrawLine(HoldLine, new Point(0, y), new Point(lane.Size.Width, y));

            var keys = KeyframeCommands.Track(ruler, param).Keys;
            if (keys.IsDefaultOrEmpty)
                continue;
            for (int i = 0; i < keys.Length; i++)
            {
                Tick at = drag is { } d && d.Param == param && d.From == keys[i].At ? dragTick : keys[i].At;
                double x = lane.Viewport.ToX(map.SecondsAt(at));
                if (x < -40 || x > lane.Size.Width + 40)
                    continue;
                DrawDiamond(context, new Point(x, y), i == 0 ? FirstKeyFill : KeyFill);
                context.DrawText(TimelinePalette.Label(Format(param, keys[i].Value), 9), new Point(x + 6, y - 6));
            }
        }
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane) =>
        KeyAt(position, lane) is { } hit && hit.At > Tick.Zero ? TimelinePalette.ResizeCursor : null;

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (KeyAt(position, lane) is not { } hit || lane.TempoMap is not { } map)
            return false;
        PointerPointProperties buttons = e.GetCurrentPoint(lane.View).Properties;

        if (buttons.IsRightButtonPressed)
        {
            if (hit.At == Tick.Zero)
                return false;
            BarPosition where = map.BarAt(hit.At);
            var delete = new MenuItem { Header = $"Delete {KeyframeCommands.Name(hit.Param).ToLowerInvariant()} key at bar {where.Bar}, beat {where.BeatInBar + 1}" };
            delete.Click += (_, _) => lane.Host.Execute(KeyframeCommands.DeleteKey(hit.Param, hit.At));
            new ContextMenu { ItemsSource = new[] { delete } }.Open(lane.View);
            return false;
        }
        if (!buttons.IsLeftButtonPressed)
            return false;

        lane.Host.Seek(map.SecondsAt(hit.At));
        if (hit.At == Tick.Zero)
            return false;
        drag = (hit.Param, hit.At);
        dragTick = hit.At;
        dragMoved = false;
        return true;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (!captured || drag is null || lane.TempoMap is not { } map)
            return;
        Tick snapped = Tick.FromBeats(Math.Round(map.BeatAtSeconds(lane.Viewport.ToSeconds(position.X))));
        if (snapped <= Tick.Zero)
            return;
        dragMoved |= snapped != dragTick;
        dragTick = snapped;
        lane.Invalidate();
    }

    public override void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (drag is { } d && dragMoved && dragTick != d.From)
        {
            lane.Host.Execute(KeyframeCommands.MoveKey(d.Param, d.From, dragTick));
            if (lane.TempoMap is { } map)
                lane.Host.Seek(map.SecondsAt(dragTick));
        }
        drag = null;
        lane.Invalidate();
    }

    public override void OnCaptureLost(TimelineLaneContext lane)
    {
        drag = null;
        lane.Invalidate();
    }

    private static void DrawDiamond(DrawingContext context, Point centre, IBrush fill)
    {
        const double r = 4.5;
        var geometry = new StreamGeometry();
        using (StreamGeometryContext g = geometry.Open())
        {
            g.BeginFigure(new Point(centre.X, centre.Y - r), true);
            g.LineTo(new Point(centre.X + r, centre.Y));
            g.LineTo(new Point(centre.X, centre.Y + r));
            g.LineTo(new Point(centre.X - r, centre.Y));
            g.EndFigure(true);
        }
        context.DrawGeometry(fill, KeyOutline, geometry);
    }

    private static string Format(RulerParam param, double value) =>
        param == RulerParam.VerticalPosition ? $"{value * 100:0.#}%" : $"{value:0.###}";

    private static (RulerParam Param, Tick At)? KeyAt(Point position, TimelineLaneContext lane)
    {
        if (lane.Host.Project is not { } project || lane.TempoMap is not { HasGrid: true } map)
            return null;
        int row = (int)Math.Floor((position.Y - Top) / RowHeight);
        if (row < 0 || row >= Params.Length)
            return null;
        RulerParam param = Params[row];
        var keys = KeyframeCommands.Track(project.Visualisation.Layout.Ruler, param).Keys;
        if (keys.IsDefaultOrEmpty)
            return null;
        Keyframe<double>? best = null;
        double bestDistance = HitRadius;
        foreach (Keyframe<double> key in keys)
        {
            double distance = Math.Abs(lane.Viewport.ToX(map.SecondsAt(key.At)) - position.X);
            if (distance <= bestDistance)
            {
                best = key;
                bestDistance = distance;
            }
        }
        return best is null ? null : (param, best.At);
    }

}
