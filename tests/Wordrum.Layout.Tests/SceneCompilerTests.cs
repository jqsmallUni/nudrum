using System.Collections.Immutable;
using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Layout.Scene;
using static Wordrum.Layout.Tests.TestSongs;

namespace Wordrum.Layout.Tests;

public class SceneCompilerTests : IDisposable
{
    private readonly SceneCompiler compiler = new();

    // The plan's example (§6.3) with S = 8, L = 4, placement 0: row k shows beats [4k, 4k + 8).
    private static Project PlanExample(RulerSettings? ruler = null) => Build(
        [
            [W("Back", 4.0, 0.5), W("on", 4.5, 0.5), W("the", 5.0, 0.25), W("block", 5.5, 1)],
            [W("with", 8.0, 0.5), W("the", 8.5, 0.25), W("same", 9.0, 0.5), W("old", 9.5, 0.5), W("crew", 10.0, 1)]
        ],
        ruler ?? RulerOf(8, 4, 0),
        sections: [(0, 16, DisplayBreak.Continue)]);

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

        // "Back on the block" starts in row 1's loop (beats 4–8); "with the same old crew" in row 2's.
        int[] rows = [.. scene.Runs.Select(run => run.Row)];
        Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 2], rows);
    }

    [Fact]
    public void Slots_sit_on_the_ruler()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        // Row 1's origin is beat 4 and a beat is 1920 / 8 = 240 px, so "on" (beat 4.5) starts 120 px past the line.
        GlyphRun on = scene.Runs[1];
        Assert.Equal(120, on.OffsetX, 3);
        Assert.Equal(240 * (0.5 - new LyricDisplay().WordGapBeats), on.SlotWidth, 3);  // one-syllable word: its only syllable leaves the gap
        GlyphRun block = scene.Runs[3]; // a word's last syllable leaves the word gap
        Assert.Equal(240 * (1 - new LyricDisplay().WordGapBeats), block.SlotWidth, 3);
    }

    [Fact]
    public void Punctuation_ends_a_line_within_a_phrase()
    {
        // One phrase, no rest: "crew," at beats 2–4 then "clock" at beat 4, which would still fit on row 0.
        Project project = Build([[W("same", 0, 1), W("old", 1, 1), W("crew", 2, 2), W("clock", 4, 1)]], RulerOf(8, 4, 0.25),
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
        Project project = PlanExample();
        WordId with = project.Song.Lyrics.Phrases[1].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(with, new WordRow { RowChoice = 1 })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        // "with" is pinned to row 1, and the rest of its phrase continues there.
        Assert.Equal([1, 1, 1, 1, 1, 1, 1, 1, 1], scene.Runs.Select(run => run.Row));
    }

    [Fact]
    public void A_loop_word_is_drawn_on_every_row_it_fits()
    {
        Project project = PlanExample();
        WordId back = project.Song.Lyrics.Phrases[0].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(back, new WordRow { Mode = RowMode.Loop })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        GlyphRun[] copies = [.. scene.Runs.Where(run => run.Word == back)];
        Assert.Equal([0, 1], copies.Select(run => run.Row));
        Assert.Equal([false, true], copies.Select(run => run.IsPrimary));
        Assert.Equal(240 * 4, copies[0].OffsetX, 3); // beat 4 on row 0 (origin 0)
    }

    [Fact]
    public void The_songs_row_mode_applies_to_words_without_their_own()
    {
        Project project = PlanExample();
        WordId back = project.Song.Lyrics.Phrases[0].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Look = project.Visualisation.Look with { LyricDisplay = project.Visualisation.Look.LyricDisplay with { RowMode = RowMode.Loop } },
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(back, new WordRow { Mode = RowMode.Simple })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        Assert.Single(scene.Runs, r => r.Word == back);                               // its own Simple wins
        WordId on = project.Song.Lyrics.Phrases[0].Words[1].Id;
        Assert.Equal(2, scene.Runs.Count(r => r.Word == on));                         // the rest loop: rows 0 and 1
    }

    [Fact]
    public void Loop_words_also_show_on_rows_where_they_are_partly_off_screen()
    {
        Project project = Build([[W("edge", 7.5, 1)]], RulerOf(8, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);
        WordId edge = project.Song.Lyrics.Phrases[0].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(edge, new WordRow { Mode = RowMode.Loop })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        // 7.5–8.44 fits whole on row 1 ([4, 12)) and is cut off on row 0 ([0, 8)) and row 2 ([8, 16)).
        Assert.Equal([0, 1, 2], scene.Runs.Select(r => r.Row));
        Assert.Equal([false, true, false], scene.Runs.Select(r => r.IsPrimary));
    }

    [Fact]
    public void A_row_can_be_pinned_where_the_word_is_partly_off_screen()
    {
        Project project = Build([[W("edge", 7.5, 1)]], RulerOf(8, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);
        WordId edge = project.Song.Lyrics.Phrases[0].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(edge, new WordRow { RowChoice = 0 })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        Assert.Equal(0, Assert.Single(scene.Runs).Row);
        Assert.Empty(scene.Issues);
    }

    [Fact]
    public void A_word_can_be_pinned_to_a_row_where_it_is_off_screen_without_making_that_row_active()
    {
        // "far" at beat 1 is on row 0 only (S 8, L 4, downbeat at the left edge); pinned to row 3 it's off screen there.
        Project project = Build([[W("far", 1, 1)], [W("next", 13, 1)]], RulerOf(8, 4, 0), sections: [(0, 16, DisplayBreak.Continue)]);
        WordId far = project.Song.Lyrics.Phrases[0].Words[0].Id;
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Layout = project.Visualisation.Layout with
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(far, new WordRow { RowChoice = 3 })
                }
            }
        };

        CompiledScene scene = compiler.Compile(project);

        GlyphRun run = scene.Runs.First(r => r.Word == far);
        Assert.Equal(3, run.Row);
        Assert.True(run.OffsetX < 0, "drawn left of the screen");
        Assert.Equal(6.4, scene.Rows[3].ActiveFrom, 6);              // made active by "next" (beat 13, less its lead-in), not by "far"
    }

    [Fact]
    public void Rows_become_active_in_order_and_scroll_to_them()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        Assert.True(double.IsNaN(scene.Rows[0].ActiveFrom), "row 0 has no lyrics");
        Assert.Equal(1.9, scene.Rows[1].ActiveFrom, 9);
        Assert.Equal(3.9, scene.Rows[2].ActiveFrom, 9);
        Assert.Equal([1, 2], scene.Scroll.Steps.Select(step => step.Row));
        Assert.Equal(1, scene.Scroll.ValueAt(0));
        Assert.Equal(2, scene.Scroll.ValueAt(3.9));
        Assert.Equal(scene.RowSpacing * 2, scene.Rows[2].BaselineY, 3);
    }

    [Fact]
    public void A_word_wider_than_the_screen_is_reported()
    {
        Project project = Build([[W("loooong", 0, 12)]], RulerOf(8, 4, 0));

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
            RulerOf(8, 4, 0),
            sections: [(0, 16, DisplayBreak.Continue), (16, 32, DisplayBreak.Clear)]);

        CompiledScene scene = compiler.Compile(project);

        CompiledRow first = scene.Rows[scene.Runs[0].Row];
        CompiledRow second = scene.Rows[scene.Runs[1].Row];
        Assert.Equal(second.ActiveFrom, first.HiddenFrom, 9);
        Assert.True(double.IsPositiveInfinity(second.HiddenFrom));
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
        Assert.Equal(a.Runs.Select(r => (r.Row, r.OffsetX, r.SlotWidth)), b.Runs.Select(r => (r.Row, r.OffsetX, r.SlotWidth)));
    }

    [Fact]
    public void Ruler_marks_cover_the_visible_beats()
    {
        CompiledScene scene = compiler.Compile(PlanExample());

        CompiledRow row = scene.Rows[1];
        Assert.Equal(8, row.Marks.Length); // beats 4..11
        Assert.True(row.Marks[0].IsBar);   // beat 4 starts bar 2
        Assert.False(row.Marks[1].IsBar);
    }

    [Fact]
    public void An_empty_project_compiles()
    {
        CompiledScene scene = compiler.Compile(new Project());

        Assert.Empty(scene.Runs);
        Assert.Single(scene.Rows);
        Assert.Equal(0, scene.Scroll.ValueAt(5));
    }

    public void Dispose() => compiler.Dispose();
}
