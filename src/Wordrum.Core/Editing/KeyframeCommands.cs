using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>The ruler values that can change across the song.</summary>
public enum RulerParam
{
    ScreenWidth,
    LoopWidth,
    Downbeat,
    VerticalPosition
}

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

/// <summary>Keyframe edits on the ruler. Each is one undoable command.</summary>
public static class KeyframeCommands
{
    public static ParamTrack<double> Track(RulerSettings ruler, RulerParam param) => param switch
    {
        RulerParam.ScreenWidth => ruler.ScreenWidth,
        RulerParam.LoopWidth => ruler.LoopWidth,
        RulerParam.Downbeat => ruler.Downbeat,
        _ => ruler.VerticalPosition
    };

    public static double Default(RulerParam param) => param switch
    {
        RulerParam.ScreenWidth => RulerSettings.DefaultScreenWidth,
        RulerParam.LoopWidth => RulerSettings.DefaultLoopWidth,
        RulerParam.Downbeat => RulerSettings.DefaultDownbeat,
        _ => RulerSettings.DefaultVerticalPosition
    };

    public static string Name(RulerParam param) => param switch
    {
        RulerParam.ScreenWidth => "Screen",
        RulerParam.LoopWidth => "Loop",
        RulerParam.Downbeat => "Downbeat",
        _ => "Height"
    };

    public static RulerSettings With(RulerSettings ruler, RulerParam param, ParamTrack<double> track) => param switch
    {
        RulerParam.ScreenWidth => ruler with { ScreenWidth = track },
        RulerParam.LoopWidth => ruler with { LoopWidth = track },
        RulerParam.Downbeat => ruler with { Downbeat = track },
        _ => ruler with { VerticalPosition = track }
    };

    /// <summary>The value in force at a tick.</summary>
    public static double ValueAt(RulerSettings ruler, RulerParam param, Tick at) => Track(ruler, param).StepValueAt(at, Default(param));

    /// <summary>Sets the value in force at <paramref name="at"/> (until the next key).</summary>
    public static IEditCommand SetValueAt(RulerParam param, Tick at, double value) =>
        Edit($"Set {Name(param).ToLowerInvariant()}", param, track => track.WithValueAt(at, value));

    /// <summary>Adds a key at <paramref name="at"/> holding the value already in force there, so nothing changes until it's edited.</summary>
    public static IEditCommand AddKey(RulerParam param, Tick at) => new EditCommand(
        $"Add {Name(param).ToLowerInvariant()} key",
        ChangeScope.Layout,
        project =>
        {
            RulerSettings ruler = project.Visualisation.Layout.Ruler;
            ParamTrack<double> track = Track(ruler, param);
            if (track.Keys.IsDefaultOrEmpty)
                track = ParamTrack<double>.Constant(Default(param));
            if (track.KeyAt(at) is not null)
                return project;
            return WithRuler(project, With(ruler, param, track.WithKey(at, ValueAt(ruler, param, at))));
        });

    public static IEditCommand DeleteKey(RulerParam param, Tick at) =>
        Edit($"Delete {Name(param).ToLowerInvariant()} key", param, track => track.WithoutKey(at));

    public static IEditCommand MoveKey(RulerParam param, Tick from, Tick to) =>
        Edit($"Move {Name(param).ToLowerInvariant()} key", param, track => track.WithKeyMoved(from, to));

    private static IEditCommand Edit(string name, RulerParam param, Func<ParamTrack<double>, ParamTrack<double>> change) => new EditCommand(
        name,
        ChangeScope.Layout,
        project =>
        {
            RulerSettings ruler = project.Visualisation.Layout.Ruler;
            ParamTrack<double> before = Track(ruler, param);
            ParamTrack<double> after = change(before);
            return after == before || after.Keys.SequenceEqual(before.Keys.IsDefault ? [] : before.Keys)
                ? project
                : WithRuler(project, With(ruler, param, after));
        });

    private static Project WithRuler(Project project, RulerSettings ruler) => project with
    {
        Visualisation = project.Visualisation with { Layout = project.Visualisation.Layout with { Ruler = ruler } }
    };
}
