using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

/// <summary>Keyframes are off in the app for now; the generic track edits stay tested for when they return.</summary>
public class ParamTrackEditingTests
{
    private static readonly Tick Bar5 = Tick.FromBeats(16);
    private static readonly Tick Bar9 = Tick.FromBeats(32);

    [Fact]
    public void A_value_edit_applies_from_the_key_in_force_until_the_next()
    {
        ParamTrack<double> track = ParamTrack<double>.Constant(6).WithKey(Bar5, 6);
        Assert.Equal(2, track.Keys.Length);

        track = track.WithValueAt(Bar9, 8); // edits the stretch from bar 5
        Assert.Equal(6, track.StepValueAt(Tick.Zero, 0));
        Assert.Equal(8, track.StepValueAt(Bar5, 0));
        Assert.Equal(8, track.StepValueAt(Bar9, 0));
    }

    [Fact]
    public void Keys_move_and_delete_but_the_first_one_stays()
    {
        ParamTrack<double> track = ParamTrack<double>.Constant(4).WithKey(Bar5, 2).WithKeyMoved(Bar5, Bar9);
        Assert.Equal([Tick.Zero, Bar9], track.Keys.Select(k => k.At));
        Assert.Same(track, track.WithKeyMoved(Tick.Zero, Bar5)); // the first key stays at 0

        track = track.WithoutKey(Bar9);
        Assert.Single(track.Keys);
        Assert.Same(track, track.WithoutKey(Tick.Zero)); // and the last key can't go
    }

    [Fact]
    public void Adding_a_key_where_one_is_replaces_its_value()
    {
        ParamTrack<double> track = ParamTrack<double>.Constant(1).WithKey(Bar5, 2).WithKey(Bar5, 3);
        Assert.Equal(2, track.Keys.Length);
        Assert.Equal(3, track.KeyAt(Bar5)!.Value);
    }
}
