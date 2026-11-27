using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

// Keyframes are switched off for now (nothing in the app keys a value). These generic track edits stay so they can
// come back without rewriting them.

/// <summary>Edits to <see cref="ParamTrack{T}"/> keys. Tracks stay sorted and hold at most one key per tick.</summary>
public static class ParamTrackEditing
{
    /// <summary>The key exactly at <paramref name="at"/>, if any.</summary>
    public static Keyframe<T>? KeyAt<T>(this ParamTrack<T> track, Tick at) =>
        track.Keys.IsDefaultOrEmpty ? null : track.Keys.FirstOrDefault(k => k.At == at);

    /// <summary>Adds a key, or replaces the value of the key already at that tick.</summary>
    public static ParamTrack<T> WithKey<T>(this ParamTrack<T> track, Tick at, T value)
    {
        var keys = track.Keys.IsDefault ? [] : track.Keys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].At == at)
                return track with { Keys = keys.SetItem(i, keys[i] with { Value = value }) };
        }
        return track with { Keys = [.. keys.Add(new Keyframe<T>(at, value)).OrderBy(k => k.At)] };
    }

    /// <summary>Removes the key at that tick. The last key is never removed, so the track keeps a value.</summary>
    public static ParamTrack<T> WithoutKey<T>(this ParamTrack<T> track, Tick at)
    {
        if (track.Keys.IsDefaultOrEmpty || track.Keys.Length == 1)
            return track;
        var keys = track.Keys.RemoveAll(k => k.At == at);
        if (keys.Length == track.Keys.Length)
            return track;
        // The first key holds from the start of the song, so whatever comes first now starts at tick 0.
        return track with { Keys = keys.SetItem(0, keys[0] with { At = Tick.Zero }) };
    }

    /// <summary>
    /// Changes the value in force at <paramref name="at"/>: the key at or before it (or the first key), so the edit applies
    /// until the next key. An empty track becomes a constant.
    /// </summary>
    public static ParamTrack<T> WithValueAt<T>(this ParamTrack<T> track, Tick at, T value)
    {
        if (track.Keys.IsDefaultOrEmpty)
            return ParamTrack<T>.Constant(value);
        int i = Math.Max(0, track.KeyIndexAt(at));
        return track with { Keys = track.Keys.SetItem(i, track.Keys[i] with { Value = value }) };
    }

    /// <summary>Moves a key. A key moved onto another replaces it; the first key stays at tick 0.</summary>
    public static ParamTrack<T> WithKeyMoved<T>(this ParamTrack<T> track, Tick from, Tick to)
    {
        if (from == to || track.KeyAt(from) is not { } key || key.At == Tick.Zero && track.Keys[0] == key)
            return track;
        var keys = track.Keys.Remove(key).RemoveAll(k => k.At == to).Add(key with { At = to });
        return track with { Keys = [.. keys.OrderBy(k => k.At)] };
    }
}
