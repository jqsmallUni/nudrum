using System.Collections.Immutable;

namespace Wordrum.Layout.Scene;

/// <summary>
/// Which row is active at a given time, as a fractional row index: between two rows while the display scrolls
/// from one to the next. Each step eases in over <see cref="Step.EaseStart"/>..<see cref="Step.Time"/>, so the
/// scroll finishes as the new row's first lead-in starts. Seeking anywhere is a binary search.
/// </summary>
public sealed class ScrollCurve
{
    public static readonly ScrollCurve Empty = new([]);

    /// <param name="Time">When <see cref="Row"/> is fully active, in seconds.</param>
    /// <param name="EaseStart">When the scroll towards it starts.</param>
    public readonly record struct Step(double Time, double EaseStart, int Row);

    public ScrollCurve(ImmutableArray<Step> steps)
    {
        for (int i = 1; i < steps.Length; i++)
        {
            if (steps[i].Time < steps[i - 1].Time)
                throw new ArgumentException("Scroll steps must be in time order.", nameof(steps));
        }
        Steps = steps;
    }

    public ImmutableArray<Step> Steps { get; }

    public double ValueAt(double seconds)
    {
        if (Steps.IsDefaultOrEmpty)
            return 0;

        // The last step already reached, and the one after it.
        int lo = 0, hi = Steps.Length - 1, reached = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Steps[mid].Time <= seconds)
            {
                reached = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (reached < 0)
            return Steps[0].Row;
        if (reached == Steps.Length - 1)
            return Steps[reached].Row;

        Step from = Steps[reached], to = Steps[reached + 1];
        if (seconds <= to.EaseStart || to.Time <= to.EaseStart)
            return from.Row;
        double t = (seconds - to.EaseStart) / (to.Time - to.EaseStart);
        return from.Row + (to.Row - from.Row) * (t * t * (3 - 2 * t));
    }
}
