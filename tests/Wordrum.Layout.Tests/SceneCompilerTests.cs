using SkiaSharp;
using System.Collections.Immutable;
using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Scene;
using static Wordrum.Layout.Tests.TestSongs;

namespace Wordrum.Layout.Tests;

public class SceneCompilerTests : IDisposable
{
    private readonly SceneCompiler compiler = new();

    // Rows 4 beats wide, each starting where the last one did (shift 4), a camera 4 beats wide without padding:
    // row k holds beats [4k, 4k + 4), all at x 0–4, and a beat is 1920 / 4 = 480 px.
    private static Project PlanExample(StandardRegimeSettings? regime = null) => Build(
        [
            [W("Back", 4.0, 0.5), W("on", 4.5, 0.5), W("the", 5.0, 0.25), W("block", 5.5, 1)],
            [W("with", 8.0, 0.5), W("the", 8.5, 0.25), W("same", 9.0, 0.5), W("old", 9.5, 0.5), W("crew", 10.0, 1)]
        ],
        regime ?? Regime(4, 4, 4, 0),
        sections: [(0, 16, DisplayBreak.Continue)]);

    private static Project WithPins(Project project, params (WordId Word, int Row)[] pins) => project with
    {
        Visualisation = project.Visualisation with
        {
            Layout = project.Visualisation.Layout with
            {
                WordRows = pins.Aggregate(ImmutableDictionary<WordId, WordRow>.Empty, (rows, pin) => rows.Add(pin.Word, new WordRow { RowChoice = pin.Row }))
            }
        }
    };

    [Fact]
    public void Every_syllable_gets_one_run_and_its_times()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        Assert.Equal(9, scene.Runs.Length);
        Assert.Equal(9, scene.Timing.Length);
        Assert.All(scene.Runs, run => Assert.True(run.IsPrimary));

        // 120 BPM: "Back" at beat 4 = 2 s, the default 0.2-beat lead-in before it, half a beat long.
        SyllableTiming back = scene.Timing[0];
        Assert.Equal(2.0, back.Onset, 9);
        Assert.Equal(1.9, back.LeadInStart, 9);
        Assert.Equal(2.25, back.End, 9);
    }

    [Fact]
    public void A_phrase_stays_on_its_row_while_it_fits()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        // "Back on the block" is in row 1's beats (4–8); "with the same old crew" in row 2's.
        Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 2], scene.Runs.Select(run => run.Row));
    }

    [Fact]
    public void Slots_sit_at_their_beats_x_on_the_row()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        // Row 1 starts at beat 4 at x 0, so "on" (beat 4.5) is at x 0.5: 240 px.
        Assert.Equal(480, scene.BeatWidth, 3);
        GlyphRun on = scene.Runs[1];
        Assert.Equal(240, on.X, 3);
        Assert.Equal(480 * (0.5 - new LyricDisplay().WordGapBeats), on.SlotWidth, 3);  // a word's last syllable leaves the word gap
    }

    [Fact]
    public void Punctuation_ends_a_line_within_a_phrase()
    {
        // One phrase, no rest: "crew," at beats 2–4 then "clock" at beat 4, which still reaches row 0 with a beat of padding.
        Project project = Build([[W("same", 0, 1), W("old", 1, 1), W("crew", 2, 2), W("clock", 4, 1)]], Regime(4, 4, 4, 1),
            sections: [(0, 16, DisplayBreak.Continue)]);
        Assert.Equal([0, 0, 0, 0], compiler.Compile(project).Runs.Select(run => run.Row));

        var phrase = project.Song.Lyrics.Phrases[0];
        var withComma = phrase with { Words = phrase.Words.SetItem(2, phrase.Words[2] with { Punctuation = "," }) };
        project = project with { Song = project.Song with { Lyrics = new Lyrics { Phrases = [withComma] } } };

        Assert.Equal([0, 0, 0, 1], compiler.Compile(project).Runs.Select(run => run.Row));
    }

    [Fact]
    public void A_pinned_row_wins()
    {
        // With 4 beats of padding a row reaches 4 beats either side, so the rest of the phrase can follow the pin.
        Project project = PlanExample(Regime(4, 4, 4, 4));
        project = WithPins(project, (project.Song.Lyrics.Phrases[1].Words[0].Id, 1));

        CompiledScene scene = compiler.Compile(project);

        // "with" is pinned to row 1, and the rest of its phrase continues there.
        Assert.Equal([1, 1, 1, 1, 1, 1, 1, 1, 1], scene.Runs.Select(run => run.Row));
    }

    [Fact]
    public void In_loop_mode_a_word_is_drawn_on_every_row_it_reaches()
    {
        // Padding 2: row k reaches beats [4k − 2, 4k + 6), so "Back" (4–4.44) reaches rows 0 and 1.
        Project project = PlanExample(Regime(4, 4, 4, 2, RowMode.Loop));
        WordId back = project.Song.Lyrics.Phrases[0].Words[0].Id;

        CompiledScene scene = compiler.Compile(project);

        GlyphRun[] copies = [.. scene.Runs.Where(run => run.Word == back)];
        Assert.Equal([0, 1], copies.Select(run => run.Row));
        Assert.Equal([false, true], copies.Select(run => run.IsPrimary));
        Assert.Equal(4 * scene.BeatWidth, copies[0].X, 3); // beat 4 on row 0 is x 4
        Assert.Equal(0, copies[1].X, 3);                   // and x 0 on row 1
    }

    [Fact]
    public void A_word_can_be_pinned_to_a_row_out_of_its_reach()
    {
        // "far" at beat 1 belongs on row 0; pinned to row 3 (beats 12–16) its beat sits 11 beats left of the row.
        Project project = Build([[W("far", 1, 1)], [W("next", 13, 1)]], Regime(4, 4, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);
        WordId far = project.Song.Lyrics.Phrases[0].Words[0].Id;

        CompiledScene scene = compiler.Compile(WithPins(project, (far, 3)));

        GlyphRun run = scene.Runs.First(r => r.Word == far);
        Assert.Equal(3, run.Row);
        Assert.Equal(-11 * scene.BeatWidth, run.X, 3);
    }

    [Fact]
    public void Moving_words_between_rows_never_moves_the_camera()
    {
        // Rows that don't line up (width 3, shift 2), so the camera does move sideways, but only with the rows.
        Project project = PlanExample(new StandardRegimeSettings { Rows = [new RowPattern { Width = 3, Shift = 2 }], CameraWidth = 3, CameraPaddingLeft = 0, CameraPaddingRight = 0 });
        CompiledScene before = compiler.Compile(project);
        Phrase second = project.Song.Lyrics.Phrases[1];
        CompiledScene after = compiler.Compile(WithPins(project, (second.Words[0].Id, 0), (second.Words[4].Id, 4)));

        Assert.NotEqual(before.Runs.Select(r => r.Row), after.Runs.Select(r => r.Row));
        Assert.True(before.Camera.Left.Steps.SequenceEqual(after.Camera.Left.Steps));
        Assert.True(before.Camera.ActiveRow.Steps.SequenceEqual(after.Camera.ActiveRow.Steps));
        Assert.True(before.Camera.Left.Steps.Length > 1, "the camera does move sideways with these rows");
        Assert.Equal(before.Rows.Select(r => r.ActiveFrom), after.Rows.Select(r => r.ActiveFrom));
    }

    [Fact(Skip = "Phase styles are switched off (Wordrum.Core.Features.PhaseStyles); unskip when they return.")]
    public void A_style_while_sung_is_fitted_in_the_same_slot_and_shown_only_then()
    {
        Project project = Build([[W("block", 4, 1)]]);
        project = Wordrum.Core.Editing.StyleCommands.AddStyle("Sung").Apply(project);
        StyleId sung = project.Visualisation.Look.Typography.Styles[1].Id;
        project = Wordrum.Core.Editing.StyleCommands.UpdateStyle(sung, s => s with { Fill = "#FF0000", Size = 0.12 }).Apply(project);
        project = Wordrum.Core.Editing.StyleCommands.SetPhaseStyle(SyllablePhase.Active, sung).Apply(project);

        CompiledScene scene = compiler.Compile(project);

        GlyphRun run = Assert.Single(scene.Runs);
        Assert.Null(run.Entering);
        Assert.NotNull(run.Sung);
        Assert.Equal(new SKColor(255, 0, 0), run.Sung!.Fill);
        Assert.Equal(SKColors.White, run.Fill);
        SyllableTiming timing = scene.Timing[run.Timing];
        Assert.Same(run.Sung, run.LookAt((timing.Onset + timing.End) / 2, timing));
        Assert.Equal(run.Fill, run.LookAt(timing.End + 1, timing).Fill);
        Assert.True(run.Sung.Text.AdvanceWidth <= run.SlotWidth * 1.31f);   // same slot, whatever the size
    }

    [Fact]
    public void Show_slide_draws_a_syllable_where_it_is_sung()
    {
        Project project = Build([[W("late", 4, 1)]]);
        project = project with
        {
            Song = project.Song with
            {
                Lyrics = project.Song.Lyrics with
                {
                    Phrases = [.. project.Song.Lyrics.Phrases.Select(p => p with { Words = [.. p.Words.Select(w => w with { Syllables = [.. w.Syllables.Select(s => s with { Slide = Tick.FromBeats(0.25) })] })] })]
                }
            }
        };
        GlyphRun onGrid = Assert.Single(compiler.Compile(project).Runs);

        project = project with { Visualisation = project.Visualisation with { Look = project.Visualisation.Look with { LyricDisplay = project.Visualisation.Look.LyricDisplay with { ShowSlide = true } } } };
        CompiledScene scene = compiler.Compile(project);

        Assert.Equal(onGrid.X + 0.25f * scene.BeatWidth, Assert.Single(scene.Runs).X, 2);
        Assert.Equal(onGrid.Row, scene.Runs[0].Row);   // still on the row the grid gives it
    }

    [Fact]
    public void Rows_become_active_as_their_beats_come_and_the_camera_scrolls_to_them()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        // Each row is active a lead-in (0.2 beats) before its first beat, whatever words are on it.
        Assert.Equal([-0.1, 1.9, 3.9, 5.9], scene.Rows.Select(r => Math.Round(r.ActiveFrom, 9)));
        Assert.Equal([0.0, 1, 2, 3], scene.Camera.ActiveRow.Steps.Select(step => step.Value));
        Assert.Equal(0, scene.Camera.ActiveRowAt(0));
        Assert.Equal(1, scene.Camera.ActiveRowAt(1.9));
        Assert.Equal(2, scene.Camera.ActiveRowAt(3.9));
        Assert.Equal(scene.RowSpacing * 2, scene.Rows[2].BaselineY, 3);
    }

    [Fact]
    public void The_ruler_moves_to_a_row_only_as_its_first_syllable_enters()
    {
        // Row 1 (beats 4–8) has "one" at beat 4; row 2 (beats 8–12) starts with "two" at beat 9.5. At 120 BPM with a
        // 0.2-beat lead-in, the camera is on row 2 from 3.9 s, but "two" only starts entering at 4.65 s.
        Project project = Build([[W("one", 4, 1)], [W("two", 9.5, 1)]], Regime(4, 4, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        Assert.Equal(2, scene.Camera.ActiveRowAt(4.0));
        Assert.Equal(1, scene.RulerRowAt(4.0, -1));          // still the row being sung
        Assert.Equal(1, scene.RulerRowAt(4.64, -1));
        Assert.Equal(2, scene.RulerRowAt(4.65, -1));         // "two" starts entering
        Assert.Equal(1, scene.RulerRowAt(0, -1));            // before anything: the first syllable's row
    }

    [Fact]
    public void A_word_pinned_far_down_doesnt_drag_the_words_after_it()
    {
        // "far" is pinned 3 rows below its own; "next" and "on" (same phrase, but out of reach of row 3) keep their rows.
        Project project = Build([[W("far", 1, 1), W("next", 2, 1), W("on", 5, 1)]], Regime(4, 4, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);
        WordId far = project.Song.Lyrics.Phrases[0].Words[0].Id;

        CompiledScene scene = compiler.Compile(WithPins(project, (far, 3)));

        Assert.Equal([3, 0, 1], scene.Runs.Select(r => r.Row));
    }

    [Fact]
    public void A_word_longer_than_its_row_is_reported()
    {
        Project project = Build([[W("loooong", 0, 12)]], Regime(4, 4, 4, 0));

        CompiledScene scene = compiler.Compile(project);

        Assert.Contains(scene.Issues, issue => issue.Message.Contains("loooong"));
        Assert.Single(scene.Runs);
    }

    [Fact]
    public void Words_outside_every_section_are_left_out_and_reported()
    {
        Project project = Build([[W("in", 1, 1), W("out", 20, 1)]], sections: [(0, 16, DisplayBreak.Continue)]);

        CompiledScene scene = compiler.Compile(project);

        Assert.Single(scene.Runs);
        Assert.Contains(scene.Issues, issue => issue.Message.Contains("outside every section"));
    }

    [Fact]
    public void A_clear_section_hides_the_rows_before_it()
    {
        Project project = Build(
            [[W("one", 1, 1)], [W("two", 17, 1)]],
            Regime(4, 4, 4, 0),
            sections: [(0, 16, DisplayBreak.Continue), (16, 32, DisplayBreak.Clear)]);

        CompiledScene scene = compiler.Compile(project);

        CompiledRow first = scene.Rows[scene.Runs[0].Row];
        CompiledRow second = scene.Rows[scene.Runs[1].Row];
        Assert.Equal(second.ActiveFrom, first.HiddenFrom, 9);
        Assert.True(double.IsPositiveInfinity(second.HiddenFrom));
        Assert.Equal(0, second.IndexInSection); // each section's rows start again
    }

    [Fact]
    public void Rhymed_syllables_get_bands_that_share_a_row_top()
    {
        const string json = """
            { "notes": [
                ["Back", 0, 1, 1, 2, false, "white"],
                ["block", 1, 1, 1, 1, false, "#FF0000"],
                ["clock", 2, 1, 1, 1, false, "#FF0000"]
            ] }
            """;
        Project project = LegacyJsonImporter.Import(json);

        CompiledScene scene = compiler.Compile(project);

        Assert.Equal(2, scene.Bands.Length);
        Assert.Equal(scene.Bands[0].Rect.Top, scene.Bands[1].Rect.Top);
        Assert.True(scene.Bands[0].Rect.Bottom > 0, "padding below the baseline");
        Assert.Equal(SkiaSharp.SKColors.Red, scene.Bands[0].Colour);
        Assert.Equal(2, scene.Rows[scene.Runs[1].Row].Bands.Length);
    }

    [Fact]
    public void Recompiling_reuses_fitted_text()
    {
        Project project = PlanExample();
        CompiledScene a = compiler.Compile(project);
        CompiledScene b = compiler.Compile(project);

        Assert.Same(a.Runs[0].Text, b.Runs[0].Text);
        Assert.Equal(a.Runs.Select(r => (r.Row, r.X, r.SlotWidth)), b.Runs.Select(r => (r.Row, r.X, r.SlotWidth)));
    }

    [Fact]
    public void An_empty_project_compiles()
    {
        CompiledScene scene = compiler.Compile(new Project());

        Assert.Empty(scene.Runs);
        Assert.Single(scene.Rows);
        Assert.Equal(0, scene.Camera.ActiveRowAt(5));
    }

    public void Dispose() => compiler.Dispose();
}
