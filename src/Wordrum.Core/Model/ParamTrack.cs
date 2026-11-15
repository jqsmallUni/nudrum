using System.Collections.Immutable;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

/// <summary>How a value moves from one keyframe to the next.</summary>
public enum Interp
{
    Step,
    Linear,
    EaseInOut
}

/// <summary><see cref="Interp"/> describes the move from this key to the next one.</summary>
public sealed record Keyframe<T>(Tick At, T Value, Interp Interp = Interp.Step);

/// <summary>A value that changes over the song. A single key at tick 0 means a constant. Keys are sorted by time.</summary>
public sealed record ParamTrack<T>
{
    public ImmutableArray<Keyframe<T>> Keys { get; init; } = [];

    public static ParamTrack<T> Constant(T value) => new() { Keys = [new Keyframe<T>(Tick.Zero, value)] };

    /// <summary>The last key at or before <paramref name="at"/>, or -1 when <paramref name="at"/> is before every key.</summary>
    public int KeyIndexAt(Tick at)
    {
        int lo = 0, hi = Keys.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Keys[mid].At <= at)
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

    /// <summary>The value without interpolation. Before the first key, the first key's value holds.</summary>
    public T StepValueAt(Tick at, T fallback)
    {
        if (Keys.IsDefaultOrEmpty)
            return fallback;
        return Keys[Math.Max(0, KeyIndexAt(at))].Value;
    }
}

public static class ParamTrackExtensions
{
    public static double ValueAt(this ParamTrack<double> track, Tick at, double fallback = 0)
    {
        if (track.Keys.IsDefaultOrEmpty)
            return fallback;

        int i = track.KeyIndexAt(at);
        if (i < 0)
            return track.Keys[0].Value;
        if (i == track.Keys.Length - 1)
            return track.Keys[i].Value;

        Keyframe<double> from = track.Keys[i], to = track.Keys[i + 1];
        double t = (double)(at.Value - from.At.Value) / (to.At.Value - from.At.Value);
        t = from.Interp switch
        {
            Interp.Step => 0,
            Interp.Linear => t,
            Interp.EaseInOut => t * t * (3 - 2 * t),
            _ => 0
        };
        return from.Value + (to.Value - from.Value) * t;
    }
}
