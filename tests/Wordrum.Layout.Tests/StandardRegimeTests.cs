using Wordrum.Core.Model;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Scene;
using static Wordrum.Layout.Tests.TestSongs;

namespace Wordrum.Layout.Tests;

/// <summary>The standard regime's rows and camera, with the examples from Docs/placement algorithm.txt.</summary>
public class StandardRegimeTests : IDisposable
{
    private readonly SceneCompiler compiler = new();

    // 120 BPM: a beat is 0.5 s, and the default lead-in is 0.2 beats (0.1 s).
    private static double Seconds(double beat) => beat * 0.5;

    private static StandardRegimeSettings Rows(double camera, double padding, params (int Width, int Shift, int Repeat)[] rows) => new()
    {
        Rows = [.. rows.Select(r => new RowPattern { Width = r.Width, Shift = r.Shift, Repeat = r.Repeat })],
        CameraWidth = camera,
        CameraPaddingLeft = padding,
        CameraPaddingRight = padding
    };

    private static PlacementPlan Place(StandardRegimeSettings settings, double endBeat) =>
        new StandardRegime(settings).Place(new PlacementInput(
            [new PlacementSection(new Section { Start = default, End = Wordrum.Core.Time.Tick.FromBeats(endBeat) }, [])],
            new Dictionary<SyllableId, SyllableTiming>(),
            new Dictionary<WordId, WordRow>(),
            new LyricDisplay(),
            Wordrum.Core.Time.TempoMap.Constant(120, 0, 64),
            CameraRows: 11));

    [Fact]
    public void Rows_start_where_their_width_and_shift_put_them()
    {
        // The document's example: widths 3, 2, 2, 3, 2 with a shift of 2 throughout.
        PlacementPlan plan = Place(Rows(4, 0, (3, 2, 1), (2, 2, 2), (3, 2, 1), (2, 2, 1)), endBeat: 12);

        Assert.Equal([0.0, 3, 5, 7, 10], plan.Rows.Select(r => r.StartBeat));
        Assert.Equal([0.0, 1, 1, 1, 2], plan.Rows.Select(r => r.StartX));
        Assert.Equal([3.0, 2, 2, 3, 2], plan.Rows.Select(r => r.Width));
        Assert.Equal([0.0, 1, 2, 3, 4], plan.Rows.Select(r => r.Y));
    }

    [Fact]
    public void Row_widths_and_shifts_can_be_fractions_of_a_beat()
    {
        // Rows 3.5 beats wide, each starting 2.5 beats left of where the last ended (1 beat further right each time).
        PlacementPlan plan = new StandardRegime(new StandardRegimeSettings
        {
            Rows = [new RowPattern { Width = 3.5, Shift = 2.5 }],
            CameraWidth = 4,
            CameraPaddingLeft = 0,
            CameraPaddingRight = 0
        }).Place(new PlacementInput(
            [new PlacementSection(new Section { Start = default, End = Wordrum.Core.Time.Tick.FromBeats(10) }, [])],
            new Dictionary<SyllableId, SyllableTiming>(), new Dictionary<WordId, WordRow>(), new LyricDisplay(),
            Wordrum.Core.Time.TempoMap.Constant(120, 0, 64), CameraRows: 11));

        Assert.Equal([0.0, 3.5, 7.0], plan.Rows.Select(r => r.StartBeat));
        Assert.Equal([0.0, 1.0, 2.0], plan.Rows.Select(r => r.StartX));
        Assert.Equal([3.5, 3.5, 3.5], plan.Rows.Select(r => r.Width));
    }

    [Fact]
    public void Past_the_end_of_the_list_the_last_row_layout_repeats()
    {
        PlacementPlan plan = Place(Rows(4, 0, (2, 2, 1), (3, 2, 1)), endBeat: 14);

        Assert.Equal([2.0, 3, 3, 3, 3], plan.Rows.Select(r => r.Width));
        Assert.Equal([0.0, 0, 1, 2, 3], plan.Rows.Select(r => r.StartX));   // each 3-beat row starts 1 further right
    }

    [Fact]
    public void A_row_down_shows_the_same_beat_shift_beats_further_left()
    {
        // Beat 3 is the last beat of row 0 (x 3) and the first of row 1, shifted 2 to x 1.
        Project project = Build([[W("a", 2.5, 0.5)]], Rows(4, 2, (3, 2, 1), (2, 2, 1)), sections: [(0, 8, DisplayBreak.Continue)]);
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    Placement = project.Visualisation.Layout.Placement with
                    {
                        Standard = project.Visualisation.Layout.Placement.Standard with { RowMode = RowMode.Loop }
                    }
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        // Beat 2.5 is x 2.5 on row 0, x 0.5 on row 1 and x −1.5 on row 2; with 2 beats of padding the camera shows all
        // three (loop mode draws it on each).
        Assert.Equal([2.5, 0.5, -1.5], scene.Runs.Select(r => (double)(r.X / scene.BeatWidth)).Select(x => Math.Round(x, 3)));
    }

    [Fact]
    public void In_loop_mode_a_word_also_shows_on_rows_the_camera_only_reaches_after_shifting()
    {
        // Rows {2, 2} then {3, 2}, a camera 2 beats wide: row 0 shows x 0–2 until the camera moves right a beat for row
        // 1's last beat, while row 0 is still on screen above. "b" (beat 2.5, x 0.5 on row 1) is at x 2.5 on row 0,
        // out of view at first but in view after the shift, so loop mode draws it on row 0 too.
        Project project = Build(
            [[W("a", 0, 1)], [W("b", 2.5, 0.4), W("e", 4, 1)]],
            new StandardRegimeSettings
            {
                Rows = [new RowPattern { Width = 2, Shift = 2 }, new RowPattern { Width = 3, Shift = 2 }],
                CameraWidth = 2,
                CameraPaddingLeft = 0,
                CameraPaddingRight = 0,
                RowMode = RowMode.Loop
            },
            sections: [(0, 5, DisplayBreak.Continue)]);
        WordId b = project.Song.Lyrics.Phrases[1].Words[0].Id;

        CompiledScene scene = compiler.Compile(project);

        GlyphRun[] copies = [.. scene.Runs.Where(r => r.Word == b)];
        Assert.Equal([0, 1], copies.Select(r => r.Row));
        Assert.Equal([false, true], copies.Select(r => r.IsPrimary));
        Assert.Equal(2.5, copies[0].X / scene.BeatWidth, 3);
    }

    [Fact]
    public void When_every_row_lines_up_the_camera_never_moves_sideways()
    {
        Project project = Build(
            [[W("one", 0.5, 1), W("two", 3, 0.5)], [W("three", 4.5, 1), W("four", 7.5, 0.5)], [W("five", 9, 1)]],
            Regime(4, 4, 4, 0.5),
            sections: [(0, 16, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        Assert.Equal([-0.5], scene.Camera.Left.Steps.Select(s => s.Value).Distinct());
        Assert.Equal(5, scene.Camera.Width);   // 4 beats plus half a beat either side
    }

    [Fact]
    public void A_longer_row_moves_the_camera_right_for_its_extra_beat()
    {
        // Rows {2, 2} then {3, 2}: row 1 holds beats 2–5 at x 0–3. With a camera 2 beats wide, the syllable on its last
        // beat (x 2–3) is out of view, so the camera moves right by a beat as that beat comes.
        Project project = Build(
            [[W("a", 0, 1), W("b", 1, 1)], [W("c", 2, 1), W("d", 3, 1), W("e", 4, 1)]],
            Rows(2, 0, (2, 2, 1), (3, 2, 1)),
            sections: [(0, 5, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        const double moved = 1;
        Assert.Equal(0, scene.Camera.Left.ValueAt(Seconds(2.5)), 6);   // before the move eases in (a beat before the lead-in)
        Assert.Equal(moved, scene.Camera.Left.ValueAt(Seconds(4)), 6);
        Assert.Equal(moved, scene.Camera.At(Seconds(4.5)).X, 6);
    }

    [Fact]
    public void A_row_starting_further_left_moves_the_camera_left_before_it_starts()
    {
        // Rows {3, 4} then {4, 4}: row 1 starts at x −1. The camera (3 beats wide) moves left just before that row's
        // first beat.
        Project project = Build(
            [[W("a", 0, 1), W("b", 2, 1)], [W("c", 3, 1)]],
            Rows(3, 0, (3, 4, 1), (4, 4, 1)),
            sections: [(0, 7, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        double leadIn = scene.Timing[2].LeadInStart;
        Assert.Equal(0, scene.Camera.Left.ValueAt(Seconds(1.5)), 6);   // before the move eases in
        Assert.Equal(-1, scene.Camera.Left.ValueAt(leadIn), 6);
        Assert.True(leadIn < scene.Timing[2].Onset, "moved before the syllable is sung");
    }

    [Fact]
    public void Left_and_right_padding_each_widen_their_own_side()
    {
        var settings = new StandardRegimeSettings { Rows = [new RowPattern { Width = 4, Shift = 4 }], CameraWidth = 4, CameraPaddingLeft = 1, CameraPaddingRight = 2 };
        Project project = Build([[W("a", 1, 1)]], settings, sections: [(0, 8, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        GridRect camera = scene.Camera.At(1);
        Assert.Equal(-1, camera.X, 6);           // the downbeat a beat in from the left edge
        Assert.Equal(7, camera.Width, 6);        // 1 + 4 + 2 beats
        Assert.Equal(1920 / 7f, scene.BeatWidth, 3);

        // A word may spill a beat before its row and two after it: "c" (5–5.94) reaches row 0 (beats 0–4, reach to 6)
        // only through the right padding, so it stays with its phrase there; with 1 beat of right padding it can't.
        Project spill = Build([[W("a", 3, 1), W("b", 4, 1), W("c", 5, 1)]], settings, sections: [(0, 8, DisplayBreak.Continue)]);
        Assert.Equal([0, 0, 0], compiler.Compile(spill).Runs.Select(r => r.Row));
        Project tight = Build([[W("a", 3, 1), W("b", 4, 1), W("c", 5, 1)]], settings with { CameraPaddingRight = 1 }, sections: [(0, 8, DisplayBreak.Continue)]);
        Assert.Equal([0, 0, 1], compiler.Compile(tight).Runs.Select(r => r.Row));
    }

    [Fact]
    public void The_active_row_sits_at_its_height_on_screen()
    {
        CompiledScene scene = compiler.Compile(Build([[W("a", 1, 1)]], Regime(4, 4, 4, 0)));

        GridRect camera = scene.Camera.At(10);
        double rowOnScreen = (scene.Camera.ActiveRowAt(10) - camera.Y) / camera.Height;
        Assert.Equal(StandardRegimeSettings.DefaultActiveRowPosition, rowOnScreen, 6);
        Assert.Equal(1 / new LyricDisplay().RowSpacing, camera.Height, 3);   // as many rows as fit the screen
    }

    public void Dispose() => compiler.Dispose();
}
