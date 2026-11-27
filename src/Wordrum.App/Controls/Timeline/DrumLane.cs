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
/// colour, brighter for harder hits. Click empty space to add a hit, snapped to the grid (Shift: not snapped), or drag
/// from it to select every hit in that time range on every lane (Shift adds to the selection); click a hit to select it
/// (Shift adds or removes it); drag selected hits to move them along the grid; right-click a hit to remove it.
/// </summary>
public sealed class DrumLane(DrumsViewModel drums, DrumVoiceId voice) : TimelineLane
{
    private const double MinimumGridSpacing = 5;

    /// <summary>How far the pointer must move from empty space before a click becomes a range selection.</summary>
    private const double RangeDragThreshold = 4;

    private static readonly IBrush RangeBrush = new ImmutableSolidColorBrush(Colors.White, 0.12);
    private static readonly IPen SelectedPen = new ImmutablePen(new ImmutableSolidColorBrush(Colors.White), 1.5);
    private static readonly IPen GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#1E1E1E")), 1);
    private static readonly IPen OffGridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919")), 1);

    private DrumHitId? pressed;
    private Tick pressTick;
    private Tick dragDelta;
    private bool dragging;

    /// <summary>Set while the pointer is down on empty space: where it was pressed, and whether it has become a range drag.</summary>
    private Point? emptyPress;
    private bool rangeDragging;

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

        if (drums.RangePreview is { } range)
        {
            double x0 = lane.Viewport.ToX(map.SecondsAt(Tick.Min(range.From, range.To)));
            double x1 = lane.Viewport.ToX(map.SecondsAt(Tick.Max(range.From, range.To)));
            context.FillRectangle(RangeBrush, new Rect(x0, 0, Math.Max(1, x1 - x0), lane.Size.Height));
        }

        Color colour = Color.TryParse(drums.Voice(voice)?.Colour, out Color c) ? c : Colors.White;
        double height = lane.Size.Height;
        foreach ((DrumHit hit, double x, double width) in Blocks(lane, map))
        {
            if (x + width < 0 || x > lane.Size.Width)
                continue;
            byte alpha = (byte)(90 + 165 * Math.Clamp(hit.Velocity, 0, 1));
            var rect = new Rect(x, 5, width, height - 10);
            context.FillRectangle(new ImmutableSolidColorBrush(colour, alpha / 255.0), rect, (float)Math.Min(2, width / 2));
            if (drums.Selected.Contains(hit.Id))
                context.DrawRectangle(null, SelectedPen, rect.Inflate(1), 3, 3);
        }
    }

    /// <summary>
    /// Where each hit's block is drawn, in time order (selected hits where a drag would put them). A block is as wide as
    /// a grid step allows (at most 18 px), but never reaches the next block on the lane: hits closer together than the
    /// grid, such as 16ths seen on a quarter-note grid, get narrower blocks rather than overlapping ones.
    /// </summary>
    private List<(DrumHit Hit, double X, double Width)> Blocks(TimelineLaneContext lane, TempoMap map)
    {
        QuantizeGrid grid = drums.Grid.ToQuantizeGrid();
        double stepSeconds = grid.StepTicks / (double)Tick.PerBeat * 60 / Math.Max(1, map.BpmAt(Tick.Zero));
        double fullWidth = Math.Max(5, Math.Min(stepSeconds * lane.Viewport.PixelsPerSecond * 0.8, 18));
        var blocks = drums.HitsOf(voice)
            .Select(hit =>
            {
                Tick at = dragging && drums.Selected.Contains(hit.Id) ? Tick.Max(Tick.Zero, hit.At + dragDelta) : hit.At;
                return (Hit: hit, X: lane.Viewport.ToX(map.SecondsAt(at)), Width: fullWidth);
            })
            .OrderBy(b => b.X)
            .ToList();
        for (int i = 0; i + 1 < blocks.Count; i++)
        {
            double room = blocks[i + 1].X - blocks[i].X - 3; // a gap that a selection outline doesn't cross
            if (room < blocks[i].Width)
                blocks[i] = blocks[i] with { Width = Math.Max(1, room) };
        }
        return blocks;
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

    /// <summary>The hit whose block is under (or within 4 px of) the pointer, the nearest one when several are.</summary>
    private DrumHit? HitAt(Point position, TimelineLaneContext lane)
    {
        if (lane.TempoMap is not { HasGrid: true } map)
            return null;
        DrumHit? best = null;
        double bestDistance = double.MaxValue;
        foreach ((DrumHit hit, double x, double width) in Blocks(lane, map))
        {
            double distance = position.X < x ? x - position.X : Math.Max(0, position.X - (x + width));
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
            // A click adds a hit and a drag selects a range; which one is decided by how far the pointer moves.
            emptyPress = position;
            rangeDragging = false;
            return true;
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
        if (captured && emptyPress is { } start && lane.TempoMap is not null)
        {
            rangeDragging |= Math.Abs(position.X - start.X) >= RangeDragThreshold;
            if (rangeDragging)
            {
                drums.RangePreview = (TickAt(start.X, lane), TickAt(position.X, lane));
                lane.Timeline.RedrawAll();
            }
            return;
        }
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
        if (emptyPress is { } start)
        {
            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool wasRange = rangeDragging;
            EndDrag(lane);
            if (lane.TempoMap is null)
                return;
            if (wasRange)
                drums.SelectRange(TickAt(start.X, lane), TickAt(position.X, lane), extend: shift);
            else
                drums.AddHitAt(voice, TickAt(start.X, lane), snap: !shift);
            return;
        }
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
        emptyPress = null;
        rangeDragging = false;
        drums.RangePreview = null;
        dragDelta = Tick.Zero;
        lane.Timeline.RedrawAll();
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane) =>
        HitAt(position, lane) is null ? null : TimelinePalette.ResizeCursor;
}
