using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.Core.Tests.Editing;

public class StyleCommandsTests
{
    private static readonly SyllableId S = new(500);

    private static (Project Project, StyleId Base, StyleId Loud, StyleId Gold) ThreeStyles()
    {
        Project p = StyleCommands.AddStyle("Loud").Apply(new Project());
        p = StyleCommands.AddStyle("Gold").Apply(p);
        var styles = p.Visualisation.Look.Typography.Styles;
        return (p, styles[0].Id, styles[1].Id, styles[2].Id);
    }

    [Fact]
    public void Adding_a_style_creates_the_base_style_first()
    {
        var (p, _, _, _) = ThreeStyles();
        Assert.Equal(["Base", "Loud", "Gold"], p.Visualisation.Look.Typography.Styles.Select(s => s.Name));
        Assert.Equal(3, p.Visualisation.Look.Typography.Styles.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void With_phase_styles_off_a_syllable_has_one_style_its_own_then_stressed()
    {
        var (p, _, loud, gold) = ThreeStyles();
        p = StyleCommands.SetStressedStyle(loud).Apply(p);
        p = StyleCommands.SetPhaseStyle(SyllablePhase.Active, gold).Apply(p);   // kept in the project, but not used
        LyricDisplay d = p.Visualisation.Look.LyricDisplay;
        foreach (SyllablePhase phase in Enum.GetValues<SyllablePhase>())
        {
            Assert.Equal(loud, StyleResolver.Resolve(d, S, stressed: true, phase));
            Assert.Null(StyleResolver.Resolve(d, S, stressed: false, phase));
        }

        p = StyleCommands.SetSyllableStyles([S], s => s with { Style = gold }).Apply(p);
        Assert.Equal(gold, StyleResolver.Resolve(p.Visualisation.Look.LyricDisplay, S, stressed: true, SyllablePhase.Pre));
    }

    [Fact(Skip = "Phase styles are switched off (Wordrum.Core.Features.PhaseStyles); unskip when they return.")]
    public void Own_phase_style_beats_own_style_beats_song_phase_beats_stressed()
    {
        var (p, _, loud, gold) = ThreeStyles();
        p = StyleCommands.SetStressedStyle(loud).Apply(p);
        LyricDisplay d() => p.Visualisation.Look.LyricDisplay;

        Assert.Equal(loud, StyleResolver.Resolve(d(), S, stressed: true, SyllablePhase.Post));
        Assert.Null(StyleResolver.Resolve(d(), S, stressed: false, SyllablePhase.Post));

        p = StyleCommands.SetPhaseStyle(SyllablePhase.Active, gold).Apply(p);
        Assert.Equal(gold, StyleResolver.Resolve(d(), S, stressed: true, SyllablePhase.Active));
        Assert.Equal(loud, StyleResolver.Resolve(d(), S, stressed: true, SyllablePhase.Post));

        p = StyleCommands.SetSyllableStyles([S], o => o with { Style = loud }).Apply(p);
        Assert.Equal(loud, StyleResolver.Resolve(d(), S, stressed: false, SyllablePhase.Active));

        p = StyleCommands.SetSyllableStyles([S], o => o with { ActiveStyle = gold }).Apply(p);
        Assert.Equal(gold, StyleResolver.Resolve(d(), S, stressed: false, SyllablePhase.Active));

        p = StyleCommands.SetSyllableStyles([S], _ => new SyllableDisplay()).Apply(p);
        Assert.Empty(d().SyllableOverrides);
    }

    [Fact]
    public void Deleting_a_style_clears_everything_that_used_it_but_the_base_style_stays()
    {
        var (p, @base, loud, gold) = ThreeStyles();
        p = StyleCommands.SetPhaseStyle(SyllablePhase.Active, loud).Apply(p);
        p = StyleCommands.SetSyllableStyles([S], o => o with { Style = loud, PostStyle = gold }).Apply(p);

        p = StyleCommands.DeleteStyle(loud).Apply(p);

        Assert.Null(p.Visualisation.Look.LyricDisplay.ActiveStyle);
        Assert.Equal(new SyllableDisplay { PostStyle = gold }, p.Visualisation.Look.LyricDisplay.SyllableOverrides[S]);
        Assert.Same(p, StyleCommands.DeleteStyle(@base).Apply(p));
    }

    [Fact]
    public void A_font_is_added_once_and_shared_by_styles()
    {
        var (p, @base, loud, _) = ThreeStyles();
        p = StyleCommands.SetFont(@base, "Impact").Apply(p);
        p = StyleCommands.SetFont(loud, "impact").Apply(p);
        Typography t = p.Visualisation.Look.Typography;
        Assert.Single(t.Fonts);
        Assert.Equal(t.Fonts[0].Id, t.Styles[0].Font);
        Assert.Equal(t.Fonts[0].Id, t.Styles[1].Font);

        p = StyleCommands.SetFont(loud, null).Apply(p);
        Assert.Null(p.Visualisation.Look.Typography.Styles[1].Font);
    }
}
