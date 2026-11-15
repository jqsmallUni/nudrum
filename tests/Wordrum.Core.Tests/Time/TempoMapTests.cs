using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Time;

public class TempoMapTests
{
    private const double Precision = 1e-9;

    [Fact]
    public void Constant_tempo_converts_both_ways()
    {
        TempoMap map = TempoMap.Constant(bpm: 120, beatCount: 16, firstBeatSeconds: 1.0);

        Assert.Equal(1.0, map.SecondsAt(Tick.Zero), Precision);
        Assert.Equal(1.5, map.SecondsAt(new Tick(960)), Precision);
        Assert.Equal(1.25, map.SecondsAt(new Tick(480)), Precision);
        Assert.Equal(new Tick(480), map.TickAt(1.25));
        Assert.Equal(120, map.BpmAt(new Tick(960 * 3)), Precision);
        Assert.Empty(map.Validate());
    }

    [Fact]
    public void Interpolates_between_uneven_markers_and_extrapolates_at_the_ends()
    {
        // 120 bpm for two beats, then 60 bpm.
        var map = new TempoMap
        {
            BeatMarkers = [new BeatMarker(0, 0.0), new BeatMarker(1, 0.5), new BeatMarker(2, 1.0), new BeatMarker(3, 2.0)]
        };

        Assert.Equal(1.5, map.SecondsAtBeat(2.5), Precision);
        Assert.Equal(60, map.BpmAt(Tick.FromBeats(2.5)), Precision);
        Assert.Equal(3.0, map.SecondsAtBeat(4), Precision);   // past the end: last tempo continues
        Assert.Equal(-0.5, map.SecondsAtBeat(-1), Precision); // before the start: first tempo continues
        Assert.Equal(2.5, map.BeatAtSeconds(1.5), Precision);
    }

    [Fact]
    public void Sparse_marker_indexes_are_interpolated()
    {
        var map = new TempoMap { BeatMarkers = [new BeatMarker(0, 0.0), new BeatMarker(4, 2.0)] };

        Assert.Equal(1.0, map.SecondsAtBeat(2), Precision);
    }

    [Fact]
    public void Missing_markers_fall_back_to_the_default_tempo()
    {
        Assert.Equal(0.5, new TempoMap().SecondsAtBeat(1), Precision);
        Assert.Equal(10.5, new TempoMap { BeatMarkers = [new BeatMarker(0, 10.0)] }.SecondsAtBeat(1), Precision);
    }

    [Fact]
    public void Validate_reports_out_of_order_markers_and_bad_meters()
    {
        var map = new TempoMap
        {
            BeatMarkers = [new BeatMarker(0, 1.0), new BeatMarker(1, 0.5)],
            Meters = [new MeterChange(0, 4, 3)]
        };

        Assert.Equal(2, map.Validate().Count);
    }

    [Fact]
    public void Bars_follow_meter_changes()
    {
        // Four bars of 4/4, then 3/4 from beat 16.
        var map = new TempoMap { Meters = [new MeterChange(0, 4, 4), new MeterChange(16, 3, 4)] };

        Assert.Equal(new BarAndBeat(1, 0), Describe(map, 0));
        Assert.Equal(new BarAndBeat(4, 3), Describe(map, 15));
        Assert.Equal(new BarAndBeat(5, 0), Describe(map, 16));
        Assert.Equal(new BarAndBeat(6, 0), Describe(map, 19));
        Assert.Equal(3, map.BarAt(Tick.FromBeats(19)).BeatsInBar);
        Assert.Equal(19, map.FirstBeatOfBar(6));
        Assert.Equal(12, map.FirstBeatOfBar(4));
    }

    [Fact]
    public void An_anchor_off_the_bar_line_makes_a_short_bar()
    {
        // 4/4 from beat 0, re-anchored at beat 14: bar 4 has only beats 12–13.
        var map = new TempoMap { Meters = [new MeterChange(0, 4, 4), new MeterChange(14, 4, 4)] };

        BarPosition shortBar = map.BarAt(Tick.FromBeats(13));
        Assert.Equal(4, shortBar.Bar);
        Assert.Equal(2, shortBar.BeatsInBar);
        Assert.True(shortBar.IsShortBar);
        Assert.Equal(new BarAndBeat(5, 0), Describe(map, 14));
        Assert.Equal([(4, 2)], map.ShortBars());
    }

    [Fact]
    public void Beats_before_the_first_anchor_are_a_pickup_bar()
    {
        var map = new TempoMap { Meters = [new MeterChange(1, 4, 4)] };

        Assert.Equal(new BarAndBeat(0, 3), Describe(map, 0)); // beat 4 of bar 0
        Assert.Equal(new BarAndBeat(1, 0), Describe(map, 1));
        Assert.Equal(-3, map.FirstBeatOfBar(0));
    }

    [Fact]
    public void Tick_within_beat_is_reported()
    {
        BarPosition position = new TempoMap().BarAt(new Tick(960 + 240));

        Assert.Equal(1, position.BeatInBar);
        Assert.Equal(240, position.TickInBeat);
    }

    private readonly record struct BarAndBeat(int Bar, int BeatInBar);

    private static BarAndBeat Describe(TempoMap map, int beat)
    {
        BarPosition position = map.BarAt(Tick.FromBeats(beat));
        return new BarAndBeat(position.Bar, position.BeatInBar);
    }
}
