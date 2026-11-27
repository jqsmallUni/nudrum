using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.Core.Tests.Editing;

public class VerseCommandsTests
{
    private static readonly SyllableId A = new(1), B = new(2), C = new(3);

    private static Project WithGroups() => new()
    {
        Meta = new ProjectMeta { NextId = 100 },
        Song = new Song
        {
            Rhymes =
            [
                new RhymeGroup { Id = new RhymeGroupId(10), Name = "one", Members = [new RhymeMember(A), new RhymeMember(B)] },
                new RhymeGroup { Id = new RhymeGroupId(11), Name = "two", Members = [new RhymeMember(C)] }
            ]
        },
        Visualisation = new Visualisation
        {
            Look = new VisualLook
            {
                Typography = new Typography
                {
                    RhymeStyles = [new RhymeStyle { Group = new RhymeGroupId(10), Colour = "#E07A5F" }, new RhymeStyle { Group = new RhymeGroupId(11), Colour = "#3D9BE9" }]
                }
            }
        }
    };

    [Fact]
    public void Word_rows_only_list_pinned_words()
    {
        var word = new WordId(5);
        Project pinned = VerseCommands.SetWordRows([word], 2).Apply(new Project());
        Assert.Equal(2, pinned.Visualisation.Layout.WordRows[word].RowChoice);

        Project back = VerseCommands.SetWordRows([word], null).Apply(pinned); // unpinned: the row choice decides again
        Assert.Empty(back.Visualisation.Layout.WordRows);
    }

    [Fact]
    public void Moving_words_pins_each_to_its_own_row()
    {
        Project p = VerseCommands.SetWordRowChoices(new Dictionary<WordId, int> { [new WordId(5)] = 3, [new WordId(6)] = 1 }).Apply(new Project());

        Assert.Equal(new WordRow { RowChoice = 3 }, p.Visualisation.Layout.WordRows[new WordId(5)]);
        Assert.Equal(new WordRow { RowChoice = 1 }, p.Visualisation.Layout.WordRows[new WordId(6)]);
    }

    [Fact]
    public void Unpinning_all_words_clears_every_pin()
    {
        Project p = VerseCommands.SetWordRows([new WordId(5), new WordId(6)], 2).Apply(new Project());

        p = VerseCommands.ClearPins().Apply(p);

        Assert.Empty(p.Visualisation.Layout.WordRows);
        Assert.Same(p, VerseCommands.ClearPins().Apply(p));
    }

    [Fact]
    public void Moving_syllables_between_groups_removes_groups_left_empty()
    {
        Project project = VerseCommands.SetRhymeGroup([C], new RhymeGroupId(10)).Apply(WithGroups());

        RhymeGroup group = Assert.Single(project.Song.Rhymes);
        Assert.Equal(3, group.Members.Length);
        Assert.Single(project.Visualisation.Look.Typography.RhymeStyles);   // group two's style went with it
    }

    [Fact]
    public void A_new_group_gets_an_unused_colour()
    {
        Project project = VerseCommands.NewRhymeGroup([A]).Apply(WithGroups());

        Assert.Equal(3, project.Song.Rhymes.Length);
        RhymeStyle style = project.Visualisation.Look.Typography.RhymeStyles[^1];
        Assert.DoesNotContain(style.Colour, new[] { "#E07A5F", "#3D9BE9" });
        Assert.DoesNotContain(project.Song.Rhymes[0].Members, m => m.SyllableId == A); // taken out of its old group
    }

    [Fact]
    public void Styles_rename_merge_and_delete()
    {
        Project p = VerseCommands.SetRhymeStyle(new RhymeGroupId(11), s => s with { Mode = HighlightMode.Individual, Visible = false }).Apply(WithGroups());
        Assert.Equal(HighlightMode.Individual, p.Visualisation.Look.Typography.RhymeStyles[1].Mode);

        p = VerseCommands.RenameRhymeGroup(new RhymeGroupId(10), "-ock").Apply(p);
        Assert.Equal("-ock", p.Song.Rhymes[0].Name);

        p = VerseCommands.MergeRhymeGroups(new RhymeGroupId(11), new RhymeGroupId(10)).Apply(p);
        Assert.Equal(3, Assert.Single(p.Song.Rhymes).Members.Length);

        p = VerseCommands.DeleteRhymeGroup(new RhymeGroupId(10)).Apply(p);
        Assert.Empty(p.Song.Rhymes);
        Assert.Empty(p.Visualisation.Look.Typography.RhymeStyles);
    }
}
