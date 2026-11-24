using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Time;

public class TempoMapTests
{
    private const double Precision = 1e-9;

    // 10 bars of 4/4 at 120 BPM from 1 s (ends at 21 s), then a 1 s gap, then 6 bars of 3/4 at 60 BPM from 22 s.
    private static readonly TempoMap TwoSections = new()
    {
        Sections =
        [
            BeatSection.FromBpm(1.0, 120, 4, 4, 10),
            BeatSection.FromBpm(22.0, 60, 3, 4, 6)
        ]
    };

    [Fact]
    public void Constant_tempo_converts_both_ways()
    {
        TempoMap map = TempoMap.Constant(120, downbeatSeconds: 1.0, bars: 4);

        Assert.True(map.HasGrid);
        Assert.Equal(16, map.TotalBeats);
        Assert.Equal(1.0, map.SecondsAt(Tick.Zero), Precision);
        Assert.Equal(1.5, map.SecondsAt(new Tick(960)), Precision);
        Assert.Equal(new Tick(480), map.TickAt(1.25));
        Assert.Null(map.FindProblem());
    }

    [Fact]
    public void Beats_and_bars_are_numbered_straight_through_the_sections()
    {
        Assert.Equal(58, TwoSections.TotalBeats);     // 40 + 18
        Assert.Equal(40, TwoSections.StartBeat(1));
        Assert.Equal(11, TwoSections.StartBar(1));
        Assert.Equal(22.0, TwoSections.SecondsAtBeat(40), Precision);
        Assert.Equal(23.0, TwoSections.SecondsAtBeat(41), Precision);

        BarPosition bar11 = TwoSections.BarAt(Tick.FromBeats(40));
        Assert.Equal((11, 0, 3, 1), (bar11.Bar, bar11.BeatInBar, bar11.Numerator, bar11.SectionIndex));
        Assert.Equal(3, TwoSections.BarAt(Tick.FromBeats(45)).BeatInBar + 1); // bar 12, beat 3
        Assert.Equal(43, TwoSections.FirstBeatOfBar(12));
        Assert.Equal(36, TwoSections.FirstBeatOfBar(10));
    }

    [Fact]
    public void A_verse_can_span_two_sections()
    {
        // The example: a verse from bar 8 lasting 5 bars covers bars 8–10 (4/4) and 11–12 (3/4).
        int start = TwoSections.FirstBeatOfBar(8), end = TwoSections.FirstBeatOfBar(13);

        Assert.Equal(28, start);
        Assert.Equal(46, end);
        Assert.Equal(0, TwoSections.BarAt(Tick.FromBeats(start)).SectionIndex);
        Assert.Equal(1, TwoSections.BarAt(Tick.FromBeats(end - 1)).SectionIndex);
    }

    [Fact]
    public void Times_in_a_gap_map_to_the_next_downbeat_and_outside_extrapolate()
    {
        Assert.Equal(40, TwoSections.BeatAtSeconds(21.5), Precision);
        Assert.Equal(-1, TwoSections.SectionIndexAtSeconds(21.5));
        Assert.Equal(-2, TwoSections.BeatAtSeconds(0.0), Precision); // before: the first tempo backwards
        Assert.Equal(59, TwoSections.BeatAtSeconds(41.0), Precision); // after: the last tempo forwards
        Assert.Equal(1, TwoSections.NearestSectionIndex(21.9));
    }

    [Fact]
    public void Beats_only_exist_inside_the_grid()
    {
        Assert.Equal([0, 1, 2, 3], TempoMap.Constant(120, bars: 1).Beats(-5, 99));
        Assert.Empty(new TempoMap().Beats(0, 10));
    }

    [Fact]
    public void Overlapping_sections_are_a_problem()
    {
        TempoMap overlapping = TwoSections.WithSection(0, TwoSections.Sections[0] with { Bars = 11 }); // would end at 23 s

        Assert.Contains("overlap", overlapping.FindProblem());
        Assert.Null(TwoSections.FindProblem());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Bad_values_are_a_problem(int bars)
    {
        Assert.NotNull(TempoMap.Constant(120).WithSection(0, BeatSection.FromBpm(0, 120, 4, 4, bars)).FindProblem());
        Assert.NotNull(TempoMap.Constant(120).WithSection(0, BeatSection.FromBpm(0, 500, 4, 4, 4)).FindProblem());
        Assert.NotNull(TempoMap.Constant(120).WithSection(0, BeatSection.FromBpm(0, 120, 4, 3, 4)).FindProblem());
    }

    [Fact]
    public void Moving_a_beat_retimes_its_section_and_keeps_the_downbeat()
    {
        TempoMap moved = TempoMap.Constant(120, downbeatSeconds: 1.0).WithBeatAt(4, 4.0);

        Assert.Equal(1.0, moved.Sections[0].DownbeatSeconds, Precision);
        Assert.Equal(80, moved.Sections[0].Bpm, Precision);
    }

    [Fact]
    public void Moving_a_downbeat_slides_its_section_but_not_into_a_neighbour()
    {
        TempoMap slid = TwoSections.WithBeatAt(40, 23.0);
        TempoMap blocked = TwoSections.WithBeatAt(40, 15.0);

        Assert.Equal(23.0, slid.Sections[1].DownbeatSeconds, Precision);
        Assert.Equal(21.0, blocked.Sections[1].DownbeatSeconds, Precision); // stops at section 1's end
        Assert.Null(blocked.FindProblem());
    }

    [Fact]
    public void Slowing_a_section_stops_before_it_reaches_the_next_one()
    {
        TempoMap slowed = TwoSections.WithBeatAt(4, 30.0); // would need 7.25 s beats

        Assert.True(slowed.Sections[0].EndSeconds <= 22.0 + 1e-9);
        Assert.Null(slowed.FindProblem());
    }

    [Fact]
    public void Bars_to_cover_rounds_up()
    {
        Assert.Equal(3, TempoMap.BarsToCover(0, 120, 4, 5.0));  // 2 s bars
        Assert.Equal(2, TempoMap.BarsToCover(0, 120, 4, 4.0));
        Assert.Equal(1, TempoMap.BarsToCover(10, 120, 4, 4.0));
    }
}
