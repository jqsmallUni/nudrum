using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.Core.Tests.Editing;

public class RhymeSuggestionCommandsTests
{
    private static readonly SyllableId A = new(1), B = new(2), C = new(3), D = new(4);

    private static Project WithRhymes(params RhymeGroup[] groups) => Project.CreateNew("Song") with
    {
        Song = new Song { Rhymes = [.. groups] },
        Visualisation = new Visualisation
        {
            Look = new VisualLook
            {
                Typography = new Typography { RhymeStyles = [.. groups.Select((g, i) => new RhymeStyle { Group = g.Id, Colour = VerseCommands.Palette[i] })] }
            }
        }
    };

    [Fact]
    public void Suggestions_become_automatic_groups_with_new_colours()
    {
        Project after = VerseCommands.ApplyRhymeSuggestions([new("EH rhyme", [A, B])]).Apply(WithRhymes());

        RhymeGroup group = Assert.Single(after.Song.Rhymes);
        Assert.Equal("EH rhyme", group.Name);
        Assert.All(group.Members, m => Assert.Equal(Source.Auto, m.Source));
        Assert.Single(after.Visualisation.Look.Typography.RhymeStyles, s => s.Group == group.Id);
    }

    [Fact]
    public void Manual_members_stay_and_overlapping_suggestions_join_their_group()
    {
        var mine = new RhymeGroup { Id = new RhymeGroupId(50), Name = "Mine", Members = [new RhymeMember(A)] };

        Project after = VerseCommands.ApplyRhymeSuggestions([new("EH rhyme", [A, B, C])]).Apply(WithRhymes(mine));

        RhymeGroup group = Assert.Single(after.Song.Rhymes);
        Assert.Equal("Mine", group.Name);
        Assert.Equal([(A, Source.Manual), (B, Source.Auto), (C, Source.Auto)], group.Members.Select(m => (m.SyllableId, m.Source)));
    }

    [Fact]
    public void Rerunning_replaces_earlier_suggestions_and_keeps_their_colour()
    {
        Project first = VerseCommands.ApplyRhymeSuggestions([new("EH rhyme", [A, B])]).Apply(WithRhymes());
        string colour = first.Visualisation.Look.Typography.RhymeStyles.Single().Colour;

        Project second = VerseCommands.ApplyRhymeSuggestions([new("EH rhyme", [C, D])]).Apply(first);

        RhymeGroup group = Assert.Single(second.Song.Rhymes);
        Assert.Equal([C, D], group.Members.Select(m => m.SyllableId));
        Assert.Equal(colour, second.Visualisation.Look.Typography.RhymeStyles.Single().Colour);
    }

    [Fact]
    public void Clearing_suggestions_keeps_manual_members()
    {
        var mixed = new RhymeGroup { Id = new RhymeGroupId(50), Name = "Mixed", Members = [new RhymeMember(A), new RhymeMember(B, Source.Auto)] };
        var auto = new RhymeGroup { Id = new RhymeGroupId(51), Name = "Auto", Members = [new RhymeMember(C, Source.Auto)] };

        Project after = VerseCommands.ClearSuggestedRhymes().Apply(WithRhymes(mixed, auto));

        RhymeGroup group = Assert.Single(after.Song.Rhymes);
        Assert.Equal([A], group.Members.Select(m => m.SyllableId));
        Assert.Single(after.Visualisation.Look.Typography.RhymeStyles);
    }
}
