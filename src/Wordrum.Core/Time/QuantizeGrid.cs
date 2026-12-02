namespace Wordrum.Core.Time;

public enum GridDivision
{
    Quarter,
    Eighth,
    Sixteenth,
    ThirtySecond,
    EighthTriplet,
    SixteenthTriplet,
    ThirtySecondTriplet
}

/// <summary>
/// A snapping grid. <see cref="Swing"/> delays every second step by <c>Swing × step / 2</c>:
/// 0 is straight, about 0.67 gives a triplet feel, 1 gives a dotted feel.
/// </summary>
public readonly record struct QuantizeGrid(GridDivision Division, double Swing = 0)
{
    public long StepTicks => Division switch
    {
        GridDivision.Quarter => Tick.PerBeat,
        GridDivision.Eighth => Tick.PerBeat / 2,
        GridDivision.Sixteenth => Tick.PerBeat / 4,
        GridDivision.ThirtySecond => Tick.PerBeat / 8,
        GridDivision.EighthTriplet => Tick.PerBeat / 3,
        GridDivision.SixteenthTriplet => Tick.PerBeat / 6,
        GridDivision.ThirtySecondTriplet => Tick.PerBeat / 12,
        _ => throw new ArgumentOutOfRangeException(nameof(Division), Division, null)
    };

    public long SwingDelayTicks => (long)Math.Round(Math.Clamp(Swing, 0, 1) * StepTicks / 2);

    /// <summary>The grid position at or before a tick: the start of the grid step the tick is in.</summary>
    public Tick Floor(Tick tick)
    {
        long pair = 2 * StepTicks;
        long pairStart = tick.Value >= 0 ? tick.Value / pair * pair : -((-tick.Value + pair - 1) / pair) * pair;
        long offBeat = pairStart + StepTicks + SwingDelayTicks;
        return new Tick(tick.Value >= offBeat ? offBeat : pairStart);
    }

    /// <summary>The nearest grid position; ties go to the earlier one.</summary>
    public Tick Quantize(Tick tick)
    {
        long step = StepTicks;
        long pair = 2 * step;
        long pairStart = tick.Value >= 0 ? tick.Value / pair * pair : -((-tick.Value + pair - 1) / pair) * pair;

        long best = pairStart;
        foreach (long candidate in (ReadOnlySpan<long>)[pairStart + step + SwingDelayTicks, pairStart + pair])
        {
            if (Math.Abs(candidate - tick.Value) < Math.Abs(best - tick.Value))
                best = candidate;
        }

        return new Tick(best);
    }
}
