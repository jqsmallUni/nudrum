using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class KeyframeCommandsTests
{
    private static readonly Tick Bar5 = Tick.FromBeats(16);
    private static readonly Tick Bar9 = Tick.FromBeats(32);

    private static double ScreenAt(Project p, Tick at) => KeyframeCommands.ValueAt(p.Visualisation.Layout.Ruler, RulerParam.ScreenWidth, at);

    [Fact]
    public void A_new_key_holds_the_value_already_there_until_it_is_edited()
    {
        Project p = KeyframeCommands.SetValueAt(RulerParam.ScreenWidth, Tick.Zero, 6).Apply(new Project());
        p = KeyframeCommands.AddKey(RulerParam.ScreenWidth, Bar5).Apply(p);
        Assert.Equal(2, p.Visualisation.Layout.Ruler.ScreenWidth.Keys.Length);
        Assert.Equal(6, ScreenAt(p, Bar5));

        p = KeyframeCommands.SetValueAt(RulerParam.ScreenWidth, Bar9, 8).Apply(p);   // edits the stretch from bar 5
        Assert.Equal(6, ScreenAt(p, Tick.Zero));
        Assert.Equal(8, ScreenAt(p, Bar5));
        Assert.Equal(8, ScreenAt(p, Bar9));
    }

    [Fact]
    public void Keys_move_and_delete_but_the_first_one_stays()
    {
        Project p = KeyframeCommands.AddKey(RulerParam.LoopWidth, Bar5).Apply(new Project());
        p = KeyframeCommands.SetValueAt(RulerParam.LoopWidth, Bar5, 2).Apply(p);

        p = KeyframeCommands.MoveKey(RulerParam.LoopWidth, Bar5, Bar9).Apply(p);
        Assert.Equal([Tick.Zero, Bar9], p.Visualisation.Layout.Ruler.LoopWidth.Keys.Select(k => k.At));
        Assert.Equal(2, p.Visualisation.Layout.Ruler.LoopWidth.Keys[1].Value);

        Assert.Same(p, KeyframeCommands.MoveKey(RulerParam.LoopWidth, Tick.Zero, Bar5).Apply(p));    // the first key stays at 0

        p = KeyframeCommands.DeleteKey(RulerParam.LoopWidth, Bar9).Apply(p);
        Assert.Single(p.Visualisation.Layout.Ruler.LoopWidth.Keys);
        Assert.Same(p, KeyframeCommands.DeleteKey(RulerParam.LoopWidth, Tick.Zero).Apply(p));        // and the last key can't go
        Assert.Equal(RulerSettings.DefaultLoopWidth, KeyframeCommands.ValueAt(p.Visualisation.Layout.Ruler, RulerParam.LoopWidth, Bar9));
    }

    [Fact]
    public void Adding_a_key_where_one_is_changes_nothing()
    {
        Project p = KeyframeCommands.AddKey(RulerParam.Downbeat, Bar5).Apply(new Project());
        Assert.Same(p, KeyframeCommands.AddKey(RulerParam.Downbeat, Bar5).Apply(p));
    }
}
