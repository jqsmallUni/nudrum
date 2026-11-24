using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class TempoMapCommandsTests
{
    private const double Precision = 1e-9;

    private static Project WithGrid(TempoMap map) => Project.CreateNew("A") with { Song = new Song { TempoMap = map } };

    private static TempoMap Apply(IEditCommand command, TempoMap map) => command.Apply(WithGrid(map)).Song.TempoMap;

    [Fact]
    public void Generate_covers_the_song_and_keeps_the_time_signature()
    {
        TempoMap before = TempoMap.Constant(120, numerator: 3);

        TempoMap after = Apply(TempoMapCommands.Generate(90, downbeatSeconds: 1.25, durationSeconds: 30), before);

        BeatSection section = after.Sections.Single();
        Assert.Equal(1.25, section.DownbeatSeconds, Precision);
        Assert.Equal(90, section.Bpm, Precision);
        Assert.Equal(3, section.Numerator);
        Assert.True(section.EndSeconds >= 30);
    }

    [Fact]
    public void A_new_section_starts_where_the_last_one_ends()
    {
        TempoMap map = TempoMap.Constant(120, downbeatSeconds: 1, bars: 10);

        TempoMap added = Apply(TempoMapCommands.AddSection(6), map);

        Assert.Equal(2, added.Sections.Length);
        Assert.Equal(21.0, added.Sections[1].DownbeatSeconds, Precision);
        Assert.Equal(6, added.Sections[1].Bars);
        Assert.Equal(120, added.Sections[1].Bpm, Precision);
    }

    [Fact]
    public void Edits_that_would_overlap_are_rejected()
    {
        TempoMap map = Apply(TempoMapCommands.AddSection(), TempoMap.Constant(120, bars: 10));
        Project project = WithGrid(map);

        Assert.Same(project, TempoMapCommands.UpdateSection(0, s => s with { Bars = 11 }).Apply(project));
        Assert.Same(project, TempoMapCommands.UpdateSection(0, s => s with { BeatSeconds = 0.6 }).Apply(project));
        Assert.Same(project, TempoMapCommands.UpdateSection(1, s => s with { DownbeatSeconds = 19 }).Apply(project));
        Assert.NotNull(TempoMapCommands.Check(map, m => m.WithSection(0, m.Sections[0] with { Bars = 11 })));

        // Shorter, faster or later is fine: it just leaves a gap.
        Assert.Equal(9, Apply(TempoMapCommands.UpdateSection(0, s => s with { Bars = 9 }), map).Sections[0].Bars);
        Assert.Equal(25, Apply(TempoMapCommands.UpdateSection(1, s => s with { DownbeatSeconds = 25 }), map).Sections[1].DownbeatSeconds);
    }

    [Fact]
    public void Splitting_at_a_bar_changes_no_audio_times()
    {
        TempoMap map = TempoMap.Constant(120, bars: 10);

        TempoMap split = Apply(TempoMapCommands.SplitSectionAt(16), map); // bar 5

        Assert.Equal([4, 6], split.Sections.Select(s => s.Bars));
        Assert.Equal(8.0, split.Sections[1].DownbeatSeconds, Precision);
        Assert.Equal(map.SecondsAtBeat(23), split.SecondsAtBeat(23), Precision);
        Assert.Same(WithGrid(map).Song.TempoMap.GetType(), split.GetType());
        Assert.Single(Apply(TempoMapCommands.SplitSectionAt(17), map).Sections); // not a bar start
    }

    [Fact]
    public void Merging_gives_the_bars_to_the_previous_section()
    {
        TempoMap split = Apply(TempoMapCommands.SplitSectionAt(16), TempoMap.Constant(120, bars: 10));

        TempoMap merged = Apply(TempoMapCommands.MergeWithPrevious(1), split);

        Assert.Equal(10, merged.Sections.Single().Bars);
    }

    [Fact]
    public void The_last_section_cannot_be_removed()
    {
        Project project = WithGrid(TempoMap.Constant(120));

        Assert.Same(project, TempoMapCommands.RemoveSection(0).Apply(project));
    }

    [Fact]
    public void MoveBeat_retimes_and_marks_manual()
    {
        TempoMap map = new() { Sections = [BeatSection.FromBpm(0, 120, 4, 4, 8) with { Source = Source.Auto }] };

        TempoMap moved = Apply(TempoMapCommands.MoveBeat(2, 1.2), map);

        Assert.Equal(0.6, moved.Sections[0].BeatSeconds, Precision);
        Assert.Equal(Source.Manual, moved.Sections[0].Source);
    }

    [Fact]
    public void Commands_that_change_nothing_return_the_same_project()
    {
        Project project = WithGrid(TempoMap.Constant(120));

        Assert.Same(project, TempoMapCommands.MoveBeat(0, 0).Apply(project));
        Assert.Same(project, TempoMapCommands.UpdateSection(0, s => s).Apply(project));
        Assert.Same(project, TempoMapCommands.MergeWithPrevious(0).Apply(project));
        Assert.Same(project, TempoMapCommands.UpdateSection(5, s => s with { Bars = 2 }).Apply(project));
    }
}
