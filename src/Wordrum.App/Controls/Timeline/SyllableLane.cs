using System.Collections.Immutable;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// The lyrics on the timeline: one block per placed syllable at its sung time (grid position + slide). A small tick
/// marks the grid position when the two differ. Dragging a block sideways sets its slide against the audio, keeping
/// the written rhythm (Docs/PLAN.md §8, Alignment).
/// </summary>
public sealed class SyllableLane : TimelineLane
{
    private static readonly IBrush Block = new ImmutableSolidColorBrush(Color.Parse("#2B3A55"));
    private static readonly IBrush ActiveBlock = new ImmutableSolidColorBrush(Color.Parse("#3D5A8C"));
    private static readonly IPen GridTick = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#F5C542")), 1);

    private (int Note, Tick Onset, Tick Original, double StartX)? drag;
    private Tick dragSlide;

    public override string Title => "Syllables";

    public override double Height => 34;

    public override ChangeScope DependsOn => ChangeScope.Lyrics | ChangeScope.TempoMap;

    /// <summary>Each placed syllable with the index of the rhythm note it fills (a rhythm is built from the timing if there is none).</summary>
    public static IEnumerable<(Syllable Syllable, int Note)> Placed(Project project)
    {
        ImmutableArray<RhythmNote> rhythm = RhythmCommands.Effective(project);
        int[] sung = [.. Enumerable.Range(0, rhythm.Length).Where(i => !rhythm[i].IsRest)];
        int k = 0;
        foreach (Syllable syllable in project.Song.Lyrics.AllSyllables())
        {
            if (syllable.IsPlaced && k < sung.Length)
                yield return (syllable, sung[k]);
            k++;
        }
    }

    public override void Render(DrawingContext context, TimelineLaneContext lane)
    {
        context.FillRectangle(TimelinePalette.LaneBackground, new Rect(lane.Size));
        if (lane.Host.Project is not { } project || lane.TempoMap is not { } map)
            return;

        double height = lane.Size.Height;
        bool any = false;
        foreach ((Syllable syllable, int note) in Placed(project))
        {
            any = true;
            Tick slide = drag is { } d && d.Note == note ? dragSlide : syllable.Slide;
            double x0 = lane.Viewport.ToX(map.SecondsAt(syllable.Onset + slide));
            double x1 = lane.Viewport.ToX(map.SecondsAt(syllable.End + slide));
            if (x1 < 0 || x0 > lane.Size.Width)
                continue;

            var rect = new Rect(x0, 4, Math.Max(2, x1 - x0 - 1), height - 8);
            context.FillRectangle(drag is { } active && active.Note == note ? ActiveBlock : Block, rect, 3);
            if (rect.Width > 12)
            {
                using (context.PushClip(rect))
                    context.DrawText(TimelinePalette.Label(syllable.Text, 11), new Point(x0 + 3, 9));
            }
            if (slide != Tick.Zero)
            {
                double grid = lane.Viewport.ToX(map.SecondsAt(syllable.Onset));
                context.DrawLine(GridTick, new Point(grid, height - 7), new Point(grid, height - 1));
            }
        }

        if (!any)
            context.DrawText(TimelinePalette.Label("No timed syllables yet — type the lyrics and build the rhythm on the Syllables page.", 11, TimelinePalette.MutedText), new Point(60, 10));
    }

    public override Cursor? CursorAt(Point position, TimelineLaneContext lane) =>
        HitTest(position, lane) is not null ? TimelinePalette.ResizeCursor : null;

    public override bool OnPressed(PointerPressedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (!e.GetCurrentPoint(lane.View).Properties.IsLeftButtonPressed || HitTest(position, lane) is not { } hit)
            return false;
        drag = (hit.Note, hit.Syllable.Onset, hit.Syllable.Slide, position.X);
        dragSlide = hit.Syllable.Slide;
        return true;
    }

    public override void OnMoved(PointerEventArgs e, Point position, TimelineLaneContext lane, bool captured)
    {
        if (!captured || drag is not { } d || lane.TempoMap is not { } map)
            return;
        double sung = map.SecondsAt(d.Onset + d.Original) + (position.X - d.StartX) / lane.Viewport.PixelsPerSecond;
        dragSlide = map.TickAt(sung) - d.Onset;
        lane.Invalidate();
    }

    public override void OnReleased(PointerReleasedEventArgs e, Point position, TimelineLaneContext lane)
    {
        if (drag is { } d && dragSlide != d.Original)
            lane.Host.Execute(RhythmCommands.SetSlide(d.Note, d.Note, dragSlide));
        drag = null;
        lane.Invalidate();
    }

    public override void OnCaptureLost(TimelineLaneContext lane)
    {
        drag = null;
        lane.Invalidate();
    }

    private static (Syllable Syllable, int Note)? HitTest(Point position, TimelineLaneContext lane)
    {
        if (lane.Host.Project is not { } project || lane.TempoMap is not { } map)
            return null;
        foreach ((Syllable syllable, int note) in Placed(project))
        {
            double x0 = lane.Viewport.ToX(map.SecondsAt(syllable.SungOnset));
            double x1 = lane.Viewport.ToX(map.SecondsAt(syllable.End + syllable.Slide));
            if (position.X >= x0 && position.X < Math.Max(x0 + 4, x1))
                return (syllable, note);
        }
        return null;
    }
}
