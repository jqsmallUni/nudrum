using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Layout.Ruler;

/// <summary>
/// One row of the ruler (Docs/PLAN.md §5.2). <see cref="OriginBeat"/> is the beat drawn at the placement x; the row
/// shows beats <c>[VisibleStart, VisibleEnd)</c>. All values are read once, at the row's origin.
/// </summary>
/// <param name="K">The row's index within its section.</param>
/// <param name="ScreenWidth">S: beats across the screen.</param>
/// <param name="LoopWidth">L: beats from this row's origin to the next row's.</param>
/// <param name="Placement">P: the screen x of the origin, as a fraction of the width.</param>
public readonly record struct RowFrame(int K, double OriginBeat, double ScreenWidth, double LoopWidth, double Placement)
{
    /// <summary>Allowance for rounding when a word ends exactly on the screen edge.</summary>
    public const double Epsilon = 1e-6;

    public double VisibleStart => OriginBeat - Placement * ScreenWidth;

    public double VisibleEnd => OriginBeat + (1 - Placement) * ScreenWidth;

    public double BeatWidth(double canvasWidth) => canvasWidth / ScreenWidth;

    /// <summary>Screen x of <paramref name="beat"/> on this row: <c>P·W + (b − o)·W/S</c>.</summary>
    public double X(double beat, double canvasWidth) => Placement * canvasWidth + (beat - OriginBeat) * canvasWidth / ScreenWidth;

    /// <summary>X relative to the placement line, so a row can be drawn at another row's placement.</summary>
    public double OffsetX(double beat, double canvasWidth) => (beat - OriginBeat) * canvasWidth / ScreenWidth;

    /// <summary>True when the span <c>[start, end)</c> fits on this row entirely.</summary>
    public bool Fits(double start, double end) => start >= VisibleStart - Epsilon && end <= VisibleEnd + Epsilon;

    /// <summary>True when any part of the span <c>[start, end)</c> is on screen on this row.</summary>
    public bool Shows(double start, double end) => start < VisibleEnd - Epsilon && end > VisibleStart + Epsilon;
}

/// <summary>Builds the row grid from the ruler tracks and finds which rows a word can sit on.</summary>
public static class RulerGeometry
{
    public const double MinimumWidth = 0.25;

    /// <summary>
    /// The rows of a section starting at <paramref name="startBeat"/>: <c>o_0 = startBeat</c>,
    /// <c>o_(k+1) = o_k + L_k</c>, with S, L and P read at each origin. Rows are added until one starts at or after
    /// <paramref name="endBeat"/>; there is always at least one.
    /// </summary>
    public static ImmutableArray<RowFrame> BuildRows(RulerSettings ruler, double startBeat, double endBeat)
    {
        var rows = ImmutableArray.CreateBuilder<RowFrame>();
        double origin = startBeat;
        do
        {
            Tick at = Tick.FromBeats(origin);
            double screen = Math.Max(MinimumWidth, ruler.ScreenWidth.StepValueAt(at, RulerSettings.DefaultScreenWidth));
            double loop = Math.Max(MinimumWidth, ruler.LoopWidth.StepValueAt(at, RulerSettings.DefaultLoopWidth));
            // The downbeat is in beat-widths from the left edge, between 0 and S; as a fraction of the width it is downbeat / S.
            double placement = Math.Clamp(ruler.Downbeat.StepValueAt(at, RulerSettings.DefaultDownbeat) / screen, 0, 1);
            rows.Add(new RowFrame(rows.Count, origin, screen, loop, placement));
            origin += loop;
        }
        while (origin < endBeat);
        return rows.ToImmutable();
    }

    /// <summary>
    /// The rows a span fits on, as a range of row indexes (<c>First..Last</c>), or null when it fits on none.
    /// Rows only move forward in time, so the rows that fit are consecutive.
    /// </summary>
    public static (int First, int Last)? CandidateRows(IReadOnlyList<RowFrame> rows, double start, double end)
    {
        int first = -1, last = -1;
        for (int k = 0; k < rows.Count; k++)
        {
            if (rows[k].Fits(start, end))
            {
                if (first < 0)
                    first = k;
                last = k;
            }
            else if (first >= 0)
            {
                break;
            }
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>
    /// The rows a span is at least partly visible on (cut off at the screen's edge), as a range of row indexes, or null.
    /// A loop-mode word is drawn on all of them; a pinned row may be any of them.
    /// </summary>
    public static (int First, int Last)? VisibleRows(IReadOnlyList<RowFrame> rows, double start, double end)
    {
        int first = -1, last = -1;
        for (int k = 0; k < rows.Count; k++)
        {
            if (rows[k].Shows(start, end))
            {
                if (first < 0)
                    first = k;
                last = k;
            }
            else if (first >= 0)
            {
                break;
            }
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>The row whose loop holds <paramref name="beat"/>: the last row starting at or before it (0 before the first).</summary>
    public static int RowAt(IReadOnlyList<RowFrame> rows, double beat)
    {
        int lo = 0, hi = rows.Count - 1, found = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (rows[mid].OriginBeat <= beat + RowFrame.Epsilon)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return found;
    }
}
