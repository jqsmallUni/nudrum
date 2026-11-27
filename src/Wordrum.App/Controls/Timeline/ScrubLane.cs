using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Wordrum.Core.Editing;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// Empty space that fills the timeline below the other lanes (on the Drums page, below the kit). Clicking or dragging
/// anywhere on it moves the playhead, as on the ruler.
/// </summary>
public sealed class ScrubLane : TimelineLane
{
    public override string Title => "";

    public override bool Fill => true;

    public override double MinimumFillHeight => 0;

    public override ChangeScope DependsOn => ChangeScope.None;

    public override void Render(DrawingContext context, TimelineLaneContext lane) =>
        context.FillRectangle(Brushes.Transparent, new Rect(lane.Size)); // so the whole area takes pointer presses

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
