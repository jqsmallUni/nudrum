using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Wordrum.App.Stages.Drums;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// One drum voice's lane, piano-roll style: the quantise grid (with swing) behind, and the voice's hits as blocks in its
/// colour, brighter for harder hits. Click empty space to add a hit, snapped to the grid (Shift: not snapped); click a
/// hit to select it (Shift adds or removes it); drag selected hits to move them along the grid; right-click a hit to
/// remove it.
/// </summary>
public sealed class DrumLane(DrumsViewModel drums, DrumVoiceId voice) : TimelineLane
{
    private const double MinimumGridSpacing = 5;
    private static readonly IPen SelectedPen = new ImmutablePen(new ImmutableSolidColorBrush(Colors.White), 1.5);
    private static readonly IPen GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#1E1E1E")), 1);
    private static readonly IPen OffGridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919")), 1);

    private DrumHitId? pressed;
    private Tick pressTick;
    private Tick dragDelta;
    private bool dragging;

    public DrumVoiceId Voice => voice;

    public override string Title => drums.Voice(voice)?.Name ?? "Drum";

    public override double Height => 34;

    public override ChangeScope DependsOn => ChangeScope.Drums | ChangeScope.TempoMap;

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        if (lane.TempoMap is not { HasGrid: true } map)
        {
            context.DrawText(TimelinePalette.Label("Make a beat grid on the Beat map page to place drum hits.", 11, TimelinePalette.MutedText), new Point(60, 9));
            return;
        }

        DrawGrid(context, lane, map);

        Color colour = Color.TryParse(drums.Voice(voice)?.Colour, out Color c) ? c : Colors.White;
        QuantizeGrid grid = drums.Grid.ToQuantizeGrid();
        double stepSeconds = grid.StepTicks / (double)Tick.PerBeat * 60 / Math.Max(1, map.BpmAt(Tick.Zero));
        double width = Math.Max(5, Math.Min(stepSeconds * lane.Viewport.PixelsPerSecond * 0.8, 18));
        double height = lane.Size.Height;
        foreach (DrumHit hit in drums.HitsOf(voice))
        {
            bool isSelected = drums.Selected.Contains(hit.Id);
            Tick at = isSelected && dragging ? Tick.Max(Tick.Zero, hit.At + dragDelta) : hit.At;
            double x = lane.Viewport.ToX(map.SecondsAt(at));
            if (x < -width || x > lane.Size.Width)
                continue;
            byte alpha = (byte)(90 + 165 * Math.Clamp(hit.Velocity, 0, 1));
            var rect = new Rect(x, 5, width, height - 10);
            context.FillRectangle(new ImmutableSolidColorBrush(colour, alpha / 255.0), rect, 2);
            if (isSelected)
                context.DrawRectangle(null, SelectedPen, rect.Inflate(1), 3, 3);
        }
    }

    /// <summary>The quantise grid's positions (with swing) when they're far enough apart, and every beat.</summary>
    private void DrawGrid(DrawingContext context, TimelineLaneContext lane, TempoMap map)
    {
        QuantizeGrid grid = drums.Grid.ToQuantizeGrid();
        double first = TimelineGrid.FirstVisibleBeat(map, lane), last = TimelineGrid.LastVisibleBeat(map, lane);
        double pixelsPerStep = TimelineGrid.BeatSpacing(map, lane) * grid.StepTicks / Tick.PerBeat;
        if (pixelsPerStep >= MinimumGridSpacing)
        {
            long pair = 2 * grid.StepTicks;
            for (long start = (long)Math.Floor(first * Tick.PerBeat / pair) * pair; start <= last * Tick.PerBeat; start += pair)
            {
                foreach (long t in (ReadOnlySpan<long>)[start, start + grid.StepTicks + grid.SwingDelayTicks])
                {
                    double x = lane.Viewport.ToX(map.SecondsAt(new Tick(t)));
                    context.DrawLine(OffGridPen, new Point(x, 0), new Point(x, lane.Size.Height));
                }
            }
        }
        foreach (int beat in map.Beats((int)first, last))
        {
            double x = lane.Viewport.ToX(map.SecondsAtBeat(beat));
            context.DrawLine(map.BarAt(Tick.FromBeats(beat)).BeatInBar == 0 ? TimelinePalette.BarLine : GridPen, new Point(x, 0), new Point(x, lane.Size.Height));
        }
    }

    private DrumHit? HitAt(Point position, TimelineLaneContext lane)
    {
        if (lane.TempoMap is not { HasGrid: true } map)
            return null;
        DrumHit? best = null;
        double bestDistance = double.MaxValue;
        foreach (DrumHit hit in drums.HitsOf(voice))
        {
            double x = lane.Viewport.ToX(map.SecondsAt(hit.At));
            double distance = position.X < x ? x - position.X : Math.Max(0, position.X - (x + 12));
            if (distance <= 4 && distance < bestDistance)
            {
                best = hit;
                bestDistance = distance;
            }
        }
        return best;
    }

    private Tick TickAt(double x, TimelineLaneContext lane) => lane.TempoMap!.TickAt(lane.Viewport.ToSeconds(x));

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (lane.TempoMap is not { HasGrid: true })
            return false;
        PointerPointProperties buttons = e.GetCurrentPoint(lane.View).Properties;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        DrumHit? hit = HitAt(position, lane);

        if (buttons.IsRightButtonPressed)
        {
            if (hit is not null)
                drums.Execute(DrumCommands.RemoveHits([hit.Id]));
            return false;
        }
        if (!buttons.IsLeftButtonPressed)
            return false;

        if (hit is null)
        {
            drums.AddHitAt(voice, TickAt(position.X, lane), snap: !shift);
            return false;
        }

        if (shift || !drums.Selected.Contains(hit.Id))
            drums.Select(hit.Id, extend: shift);
        if (!drums.Selected.Contains(hit.Id))
            return false; // Shift+click took it out of the selection
        pressed = hit.Id;
        pressTick = TickAt(position.X, lane);
        dragDelta = Tick.Zero;
        dragging = false;
        return true;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (!captured || pressed is null || lane.TempoMap is null)
            return;
        // Move by whole grid steps: the snapped pointer's offset from the snapped press position.
        Tick now = TickAt(position.X, lane);
        Tick delta = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? now - pressTick : drums.Snap(now) - drums.Snap(pressTick);
        dragging = true;
        if (delta != dragDelta)
        {
            dragDelta = delta;
            lane.Timeline.RedrawAll();
        }
    }

    public override void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane)
    {
        Tick delta = dragDelta;
        bool moved = dragging && delta != Tick.Zero;
        EndDrag(lane);
        if (moved)
            drums.Execute(DrumCommands.MoveHits([.. drums.Selected], delta));
    }

    public override void OnCaptureLost(TimelineLaneContext lane) => EndDrag(lane);

    private void EndDrag(TimelineLaneContext lane)
    {
        pressed = null;
        dragging = false;
        dragDelta = Tick.Zero;
        lane.Timeline.RedrawAll();
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane) =>
        HitAt(position, lane) is null ? null : TimelinePalette.ResizeCursor;
}
