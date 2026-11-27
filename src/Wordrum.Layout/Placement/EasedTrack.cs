using System.Collections.Immutable;

namespace Wordrum.Layout.Placement;

/// <summary>
/// A value that steps from one setting to the next over time, easing between them: the camera's left edge and its
/// active row are each one of these. Each step eases in over <see cref="Step.EaseStart"/>..<see cref="Step.Time"/>, so
/// the move finishes as the step's time arrives. Before the first step the value is the first step's. Seeking anywhere
/// is a binary search.
/// </summary>
public sealed class EasedTrack
{
    public static readonly EasedTrack Empty = new([]);

    /// <param name="Time">When <see cref="Value"/> is reached, in seconds.</param>
    /// <param name="EaseStart">When the move towards it starts.</param>
    public readonly record struct Step(double Time, double EaseStart, double Value);

    public EasedTrack(ImmutableArray<Step> steps)
    {
        for (int i = 1; i < steps.Length; i++)
        {
            if (steps[i].Time < steps[i - 1].Time)
                throw new ArgumentException("Steps must be in time order.", nameof(steps));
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
            return Steps[0].Value;
        if (reached == Steps.Length - 1)
            return Steps[reached].Value;

        Step from = Steps[reached], to = Steps[reached + 1];
        if (seconds <= to.EaseStart || to.Time <= to.EaseStart)
            return from.Value;
        double t = (seconds - to.EaseStart) / (to.Time - to.EaseStart);
        return from.Value + (to.Value - from.Value) * (t * t * (3 - 2 * t)); // smoothstep
    }
}
