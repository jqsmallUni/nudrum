using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Ruler;

namespace Wordrum.Layout.Tests;

public class RulerGeometryTests
{
    [Fact]
    public void The_downbeat_stays_between_the_screen_edges()
    {
        var ruler = new RulerSettings
        {
            ScreenWidth = ParamTrack<double>.Constant(5),
            LoopWidth = ParamTrack<double>.Constant(4),
            Downbeat = ParamTrack<double>.Constant(2)
        };
        Assert.Equal(2.0 / 5, RulerGeometry.BuildRows(ruler, 0, 4)[0].Placement, 9);
        Assert.Equal(1, RulerGeometry.BuildRows(ruler with { Downbeat = ParamTrack<double>.Constant(7) }, 0, 4)[0].Placement, 9);
        Assert.Equal(0, RulerGeometry.BuildRows(ruler with { Downbeat = ParamTrack<double>.Constant(-1) }, 0, 4)[0].Placement, 9);
    }

    [Fact]
    public void Rows_step_by_the_loop_width_until_the_end()
    {
        var rows = RulerGeometry.BuildRows(TestSongs.RulerOf(8, 4, 0.25), startBeat: 4, endBeat: 16);

        Assert.Equal([4.0, 8.0, 12.0], rows.Select(r => r.OriginBeat));
        Assert.Equal([0, 1, 2], rows.Select(r => r.K));
        Assert.Equal(2, rows[0].VisibleStart, 9);   // o − P·S
        Assert.Equal(10, rows[0].VisibleEnd, 9);    // o + (1 − P)·S
    }

    [Fact]
    public void There_is_always_one_row()
    {
        var rows = RulerGeometry.BuildRows(new RulerSettings(), 10, 10);
        Assert.Single(rows);
    }

    [Fact]
    public void Loop_width_is_read_at_each_origin()
    {
        var ruler = new RulerSettings
        {
            LoopWidth = new ParamTrack<double> { Keys = [new(Tick.Zero, 4), new(Tick.FromBeats(8), 2)] }
        };

        var rows = RulerGeometry.BuildRows(ruler, 0, 14);

        Assert.Equal([0.0, 4.0, 8.0, 10.0, 12.0], rows.Select(r => r.OriginBeat));
    }

    [Fact]
    public void X_follows_the_ruler_formula()
    {
        var row = new RowFrame(0, OriginBeat: 8, ScreenWidth: 8, LoopWidth: 4, Placement: 0.25);

        Assert.Equal(480, row.X(8, 1920), 6);                 // the origin sits on the placement line
        Assert.Equal(480 + 240 * 2, row.X(10, 1920), 6);      // 240 px per beat
        Assert.Equal(-240, row.OffsetX(7, 1920), 6);
    }

    [Fact]
    public void Candidate_rows_match_the_plan_example()
    {
        // Docs/PLAN.md §6.3: S = 8, L = 4, placement 0, so row k shows beats [4k, 4k + 8).
        var rows = RulerGeometry.BuildRows(TestSongs.RulerOf(8, 4, 0), 0, 16);

        Assert.Equal((0, 1), RulerGeometry.CandidateRows(rows, 4.0, 4.5));    // "Back"
        Assert.Equal((0, 1), RulerGeometry.CandidateRows(rows, 5.5, 6.5));    // "block"
        Assert.Equal((1, 2), RulerGeometry.CandidateRows(rows, 8.0, 8.5));    // "with"
        Assert.Equal((1, 2), RulerGeometry.CandidateRows(rows, 10.0, 11.0));  // "crew"
    }

    [Fact]
    public void A_span_wider_than_the_screen_has_no_candidates()
    {
        var rows = RulerGeometry.BuildRows(TestSongs.RulerOf(4, 4, 0), 0, 16);
        Assert.Null(RulerGeometry.CandidateRows(rows, 1, 6));
    }

    [Fact]
    public void RowAt_finds_the_loop_holding_a_beat()
    {
        var rows = RulerGeometry.BuildRows(TestSongs.RulerOf(8, 4, 0), 0, 16);

        Assert.Equal(0, RulerGeometry.RowAt(rows, -1));
        Assert.Equal(0, RulerGeometry.RowAt(rows, 3.99));
        Assert.Equal(1, RulerGeometry.RowAt(rows, 4));
        Assert.Equal(3, RulerGeometry.RowAt(rows, 100));
    }
}
