using SkiaSharp;
using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering.Tests;

public class TransitionTests
{
    // Lead-in 1–2 s, sung 2–3 s.
    private static readonly SyllableTiming Timing = new(new SyllableId(1), 1, 2, 3);

    [Fact]
    public void Nothing_is_drawn_before_the_span_starts()
    {
        Assert.Null(Transitions.Evaluate(Timing, TransitionKind.Fade, TransitionSpan.LeadIn, 0.99));
        Assert.Null(Transitions.Evaluate(Timing, TransitionKind.Fade, TransitionSpan.Duration, 1.5));
    }

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(1.5, 0.5)]
    [InlineData(2.0, 1.0)]
    [InlineData(9.0, 1.0)]
    public void Fade_runs_across_the_lead_in(double seconds, float alpha)
    {
        SyllableVisual visual = Transitions.Evaluate(Timing, TransitionKind.Fade, TransitionSpan.LeadIn, seconds)!.Value;
        Assert.Equal(alpha, visual.Alpha, 5);
        Assert.Equal(1, visual.Scale);
    }

    [Fact]
    public void Wipe_reveals_over_the_duration()
    {
        SyllableVisual visual = Transitions.Evaluate(Timing, TransitionKind.Wipe, TransitionSpan.Duration, 2.25)!.Value;
        Assert.Equal(0.25f, visual.Reveal, 5);
        Assert.Equal(1, visual.Alpha);
    }

    [Fact]
    public void Pop_overshoots_then_settles_at_full_size()
    {
        float[] scales = [.. Enumerable.Range(0, 11).Select(i =>
            Transitions.Evaluate(Timing, TransitionKind.Pop, TransitionSpan.LeadIn, 1 + i / 10.0)!.Value.Scale)];

        Assert.True(scales[0] < 0.5f);
        Assert.True(scales.Max() > 1f, "overshoots");
        Assert.Equal(1f, scales[^1], 5);
    }

    [Fact]
    public void Stretch_widens_from_narrow_to_full()
    {
        float start = Transitions.Evaluate(Timing, TransitionKind.Stretch, TransitionSpan.Duration, 2.0)!.Value.WidthScale;
        float half = Transitions.Evaluate(Timing, TransitionKind.Stretch, TransitionSpan.Duration, 2.5)!.Value.WidthScale;
        float end = Transitions.Evaluate(Timing, TransitionKind.Stretch, TransitionSpan.Duration, 3.0)!.Value.WidthScale;

        Assert.True(start < 0.3f && start < half && half < end);
        Assert.Equal(1f, end, 5);
    }

    [Fact]
    public void Typewriter_types_across_the_span()
    {
        Assert.Equal(0.25f, Transitions.Evaluate(Timing, TransitionKind.Typewriter, TransitionSpan.Duration, 2.25)!.Value.Typed!.Value, 5);
        Assert.Null(Transitions.Evaluate(Timing, TransitionKind.Fade, TransitionSpan.Duration, 2.25)!.Value.Typed);
    }

    [Fact]
    public void A_zero_length_span_shows_the_end_state()
    {
        var instant = new SyllableTiming(new SyllableId(1), 2, 2, 2);
        Assert.Equal(1f, Transitions.Evaluate(instant, TransitionKind.Fade, TransitionSpan.LeadIn, 2)!.Value.Alpha);
    }
}

public class FrameEvaluatorTests : IDisposable
{
    // At the importer's 90 BPM a beat is 2/3 s. Two four-beat phrases; "block" and "clock" rhyme.
    private const string Json = """
        { "notes": [
            ["Back",  0, 1, 1, 2, false, "white"],
            ["on",    1, 2, 1, 2, false, "white"],
            ["the",   1, 1, 1, 2, false, "white"],
            ["block", 3, 2, 1, 1, false, "#FF0000"],
            ["round", 8, 1, 1, 2, false, "white"],
            ["the",  17, 2, 1, 2, false, "white"],
            ["clock",  9, 1, 1, 1, false, "#FF0000"]
        ] }
        """;

    private const double Beat = 60.0 / 90;
    private readonly SceneCompiler compiler = new();

    private CompiledScene Compile(Func<Project, Project>? change = null)
    {
        Project project = LegacyJsonImporter.Import(Json);
        project = project with
        {
            Visualisation = project.Visualisation with
            {
                Look = project.Visualisation.Look with
                {
                    LyricDisplay = new LyricDisplay { Transition = TransitionKind.Fade, DefaultLeadInBeats = 0.5, RowSpacing = 0.11 }
                },
                Layout = project.Visualisation.Layout with
                {
                    // Rows of 4 beats that line up, a camera 4 beats wide with 2 beats of padding either side (8 beats
                    // across, 240 px each, the downbeat 2 beats in), and the active row half way down.
                    Placement = new PlacementSettings
                    {
                        Standard = new StandardRegimeSettings
                        {
                            Rows = [new RowPattern { Width = 4, Shift = 4 }],
                            CameraWidth = 4,
                            CameraPaddingLeft = 2,
                            CameraPaddingRight = 2,
                            ActiveRowPosition = 0.5,
                            Ruler = new BeatRulerSettings { Look = RulerLook.Strip }
                        }
                    }
                }
            }
        };
        return compiler.Compile(change?.Invoke(project) ?? project);
    }

    [Fact]
    public void Syllables_appear_as_their_lead_in_starts()
    {
        CompiledScene scene = Compile();

        Assert.Empty(FrameEvaluator.Evaluate(scene, -1).Glyphs);
        FrameDescription atOnset = FrameEvaluator.Evaluate(scene, 0);              // "Back" sung; "on" (beat 0.5) starts its lead-in
        Assert.Single(atOnset.Glyphs);
        Assert.Equal(1f, atOnset.Glyphs[0].Alpha, 5);
        FrameDescription leadingIn = FrameEvaluator.Evaluate(scene, 0.25 * Beat); // half way through "on"'s lead-in
        Assert.Equal(2, leadingIn.Glyphs.Count);
        Assert.Equal(0.5f, leadingIn.Glyphs[1].Alpha, 3);
        Assert.Equal(4, FrameEvaluator.Evaluate(scene, 3 * Beat).Glyphs.Count);    // all of row 0
    }

    [Fact]
    public void Drum_symbols_sit_on_their_beat_against_its_row_and_move_with_it()
    {
        CompiledScene lyrics = Compile();
        GlyphRun round = lyrics.Runs[4];                                           // "round", on row 2
        double onset = lyrics.Timing[round.Timing].Onset;
        CompiledScene scene = Compile(p =>
        {
            p = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(p);
            Wordrum.Core.Time.Tick at = p.Song.TempoMap.TickAt(onset);
            p = Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[0].Id, at).Apply(p);   // kick
            return Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[1].Id, at).Apply(p); // snare
        });

        // Once in place (after the entrance) and later, with the display moved on: always on the syllable's beat, the
        // kick 0.04 text sizes below its baseline and the snare 0.72 above.
        foreach (double seconds in (double[])[onset + 0.5 * Beat, onset + 2.9 * Beat])
        {
            FrameDescription frame = FrameEvaluator.Evaluate(scene, seconds);
            GlyphItem glyph = frame.Glyphs.Single(g => g.Syllable == round.Syllable);
            SymbolItem kick = frame.Symbols.Single(s => s.Shape == DrumSymbolShape.Dot);
            SymbolItem snare = frame.Symbols.Single(s => s.Shape == DrumSymbolShape.Cog);
            Assert.All([kick, snare], s => Assert.Equal(glyph.X, s.Centre.X, 2));
            Assert.Equal(glyph.Y + 0.04f * scene.Drums!.TextSize, kick.Centre.Y, 2);
            Assert.Equal(glyph.Y - 0.72f * scene.Drums!.TextSize, snare.Centre.Y, 2);
        }
        // "round" is on the last row, so nothing makes them leave early: they stay for their 16-beat lifetime.
        Assert.Equal(2, FrameEvaluator.Evaluate(scene, onset + 10 * Beat).Symbols.Count);

        // A hit on the first row leaves with it: gone just after the next row starts.
        GlyphRun back = lyrics.Runs[0];
        CompiledScene early = Compile(p =>
        {
            p = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(p);
            return Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[0].Id, p.Song.TempoMap.TickAt(lyrics.Timing[back.Timing].Onset)).Apply(p);
        });
        double next = early.Rows[back.Row + 1].ActiveFrom;
        Assert.NotEmpty(FrameEvaluator.Evaluate(early, next - 0.01).Symbols);
        Assert.Empty(FrameEvaluator.Evaluate(early, next + 0.25).Symbols);
    }

    [Fact]
    public void The_active_row_sits_at_its_height_and_older_rows_move_up()
    {
        CompiledScene scene = Compile();

        FrameDescription first = FrameEvaluator.Evaluate(scene, 0);
        Assert.Equal(540, first.Glyphs[0].Y, 3);                                   // vertical position 0.5 of 1080

        FrameDescription later = FrameEvaluator.Evaluate(scene, 8 * Beat + 0.01);  // "round" (row 2) is active
        GlyphItem back = later.Glyphs.Single(g => g.Syllable == scene.Runs[0].Syllable);
        GlyphItem round = later.Glyphs.Single(g => g.Syllable == scene.Runs[4].Syllable);
        Assert.Equal(540, round.Y, 3);
        Assert.Equal(540 - 2 * scene.RowSpacing, back.Y, 3);                       // two rows up
        Assert.Equal(2 * 240 + scene.Runs[0].X, back.X, 3);                       // the camera's left edge is 2 beats before x 0
    }

    [Fact]
    public void Beat_lines_mark_every_beat_the_camera_shows()
    {
        CompiledScene scene = Compile();

        // The camera shows 8 beats (4 plus 2 either side), from x −2: lines at x −2 … 6, 240 px apart.
        FrameDescription frame = FrameEvaluator.Evaluate(scene, 3 * Beat);
        // Only within the camera's own 4 beats (x 480–1440); none in the 2 beats of padding either side.
        Assert.Equal([480f, 720, 960, 1200, 1440], frame.Lines.Select(l => l.X));

        // Each bar's 1 gets the bolder downbeat line; the other beats the plain one.
        CompiledRow row = scene.Rows[scene.RulerRowAt(3 * Beat, 0)];
        foreach (LineItem drawn in frame.Lines)
        {
            double beat = row.BeatAt(drawn.X / scene.BeatWidth + frame.Camera.X);
            bool downbeat = scene.TempoMap.BarAt(Wordrum.Core.Time.Tick.FromBeats(Math.Round(beat))).BeatInBar == 0;
            Assert.Equal(downbeat ? StandardRegimeSettings.DefaultBarLineThickness : StandardRegimeSettings.DefaultBeatLineThickness, drawn.Thickness);
        }
        Assert.Contains(frame.Lines, l => l.Thickness == StandardRegimeSettings.DefaultBarLineThickness);

        CompiledScene thick = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Layout = p.Visualisation.Layout with
                {
                    Placement = p.Visualisation.Layout.Placement with
                    {
                        Standard = p.Visualisation.Layout.Placement.Standard with { BeatLineColour = "#FF0000", BeatLineThickness = 5, BarLineThickness = 0 }
                    }
                }
            }
        });
        LineItem line = FrameEvaluator.Evaluate(thick, 3 * Beat).Lines[0];
        Assert.Equal((SKColors.Red, 5f), (line.Colour, line.Thickness));

        CompiledScene none = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Layout = p.Visualisation.Layout with
                {
                    Placement = p.Visualisation.Layout.Placement with
                    {
                        Standard = p.Visualisation.Layout.Placement.Standard with { BeatLineThickness = 0, BarLineThickness = 0 }
                    }
                }
            }
        });
        Assert.Empty(FrameEvaluator.Evaluate(none, 3 * Beat).Lines);
    }

    [Fact]
    public void The_beat_ruler_numbers_the_active_rows_beats_and_marks_its_syllables()
    {
        CompiledScene scene = Compile();
        double seconds = 3 * Beat;
        FrameDescription frame = FrameEvaluator.Evaluate(scene, seconds);
        RulerFrame ruler = Assert.IsType<RulerFrame>(frame.Ruler);
        Assert.Equal(1080 * (1 - 0.03f), ruler.Strip.Bottom, 2);

        // Read through the active row: its first beat sits at x 0 on the grid, 2 beats (480 px) in from the left.
        CompiledRow row = scene.Rows[scene.RulerRowAt(seconds, (int)Math.Round(frame.Scroll))];
        float ScreenX(double beat) => (float)((row.XOf(beat) - frame.Camera.X) * scene.BeatWidth);
        Assert.Equal(480, ScreenX(row.StartBeat), 2);

        // Each beat is numbered by its place in the bar, a bar line by its bar.
        string[] expected = [.. Enumerable.Range(0, 4).Select(k =>
        {
            var where = scene.TempoMap.BarAt(Wordrum.Core.Time.Tick.FromBeats(row.StartBeat + k));
            return (where.BeatInBar + 1).ToString();   // a downbeat is labelled 1 unless bar numbers are on
        })];
        float s = ruler.Strip.Height / 70;
        LabelItem[] labels = [.. ruler.Labels.Where(l => l.X > 480 && l.X < 480 + 4 * 240)];
        Assert.Equal(expected, labels.Select(l => l.Text));
        Assert.Equal(ScreenX(scene.TempoMap.BeatAtSeconds(seconds)), ruler.Playhead!.Value.X, 2);
        Assert.Equal(row.Runs.Length, ruler.Ticks.Count(t => t.Rect.Bottom == ruler.Strip.Bottom && t.Rect.Top > ruler.Strip.Top));   // a tick per syllable on the row

        CompiledScene hidden = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Layout = p.Visualisation.Layout with
                {
                    Placement = p.Visualisation.Layout.Placement with
                    {
                        Standard = p.Visualisation.Layout.Placement.Standard with { Ruler = new BeatRulerSettings { Visible = false } }
                    }
                }
            }
        });
        Assert.Null(FrameEvaluator.Evaluate(hidden, 3 * Beat).Ruler);
    }

    [Fact]
    public void Rows_beyond_the_history_fade_out()
    {
        CompiledScene scene = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Look = p.Visualisation.Look with { LyricDisplay = p.Visualisation.Look.LyricDisplay with { HistoryRows = 1 } }
            }
        });

        FrameDescription frame = FrameEvaluator.Evaluate(scene, 9 * Beat);
        Assert.DoesNotContain(frame.Glyphs, g => g.Syllable == scene.Runs[0].Syllable);
    }

    [Fact]
    public void Rhyme_bands_follow_their_syllables()
    {
        CompiledScene scene = Compile();

        Assert.Empty(FrameEvaluator.Evaluate(scene, 0.9 * Beat).Bands);            // "block" (beat 1.5) leads in from beat 1
        FrameDescription frame = FrameEvaluator.Evaluate(scene, 1.5 * Beat);
        Assert.Single(frame.Bands);
        Assert.Equal(SKColors.Red, frame.Bands[0].Colour);
    }

    [Fact]
    public void Evaluate_is_a_pure_function_of_time()
    {
        CompiledScene scene = Compile();
        foreach (double t in new[] { 0.3, 2.1, 5.55, 7.0 })
        {
            FrameDescription a = FrameEvaluator.Evaluate(scene, t), b = FrameEvaluator.Evaluate(scene, t);
            Assert.Equal(a.Glyphs, b.Glyphs);
            Assert.Equal(a.Bands, b.Bands);
            Assert.Equal(a.Camera, b.Camera);
            Assert.Equal(a.Lines, b.Lines);
        }
    }

    [Fact]
    public void Painting_the_same_frame_twice_gives_the_same_pixels()
    {
        CompiledScene scene = Compile();
        byte[] first = Render(scene, 3 * Beat), second = Render(scene, 3 * Beat);

        Assert.Equal(first, second);
        Assert.Contains(first, b => b > 128); // the white text drew something on the black background
    }

    private static byte[] Render(CompiledScene scene, double seconds)
    {
        var info = new SKImageInfo(480, 270, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKSurface surface = SKSurface.Create(info);
        FramePainter.PaintFitted(surface.Canvas, FrameEvaluator.Evaluate(scene, seconds), info.Rect);
        using SKImage image = surface.Snapshot();
        using SKPixmap pixels = image.PeekPixels();
        return pixels.GetPixelSpan().ToArray();
    }

    [Fact]
    public void A_typewriter_reveals_whole_letters_with_a_cursor_over_the_next()
    {
        CompiledScene scene = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Look = p.Visualisation.Look with
                {
                    LyricDisplay = new LyricDisplay { Transition = TransitionKind.Typewriter, TransitionSpan = TransitionSpan.Duration, RowSpacing = 0.11 }
                }
            }
        });

        // "block" (beat 1.5, a beat long) half typed: a clip and a cursor in the rhyme's red.
        FrameDescription frame = FrameEvaluator.Evaluate(scene, 2.0 * Beat);
        GlyphItem block = frame.Glyphs.Single(g => g.Syllable == scene.Runs[3].Syllable);
        Assert.NotNull(block.Clip);
        BandItem cursor = Assert.Single(frame.Overlays);
        Assert.Equal(SKColors.Red, cursor.Colour);
        Assert.Equal(block.Clip!.Value.Right, cursor.Rect.Left, 3);
    }

    public void Dispose() => compiler.Dispose();

    [Fact]
    public void A_drum_symbol_moved_a_row_earlier_shows_its_beat_further_right_on_that_row()
    {
        Wordrum.Core.Time.Tick at = Wordrum.Core.Time.Tick.FromBeats(4);         // row 1's first beat
        Project With(Project p, int rows)
        {
            p = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(p);
            p = Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[1].Id, at).Apply(p);
            return Wordrum.Core.Editing.DrumCommands.MoveHitRows([p.Song.Drums.Hits[0].Id], rows).Apply(p);
        }
        CompiledScene left = Compile(p => With(p, 0)), right = Compile(p => With(p, -1));
        double seconds = left.TempoMap.SecondsAt(at) + Beat;

        SymbolItem start = FrameEvaluator.Evaluate(left, seconds).Symbols.Single();
        SymbolItem end = FrameEvaluator.Evaluate(right, seconds).Symbols.Single();
        Assert.Equal(start.Centre.X + 4 * 240, end.Centre.X, 2);                // the end of the row before: 4 beats right
        Assert.Equal(start.Centre.Y - right.RowSpacing, end.Centre.Y, 2);       // and a row up
    }

    [Fact]
    public void The_grid_ruler_draws_faded_lines_behind_the_row_numbers_and_springing_syllable_marks()
    {
        CompiledScene scene = Compile(p => p with
        {
            Visualisation = p.Visualisation with
            {
                Layout = p.Visualisation.Layout with
                {
                    Placement = p.Visualisation.Layout.Placement with
                    {
                        Standard = p.Visualisation.Layout.Placement.Standard with { Ruler = new BeatRulerSettings { Look = RulerLook.Grid } }
                    }
                }
            }
        });
        FrameDescription frame = FrameEvaluator.Evaluate(scene, 3 * Beat);
        GridFrame grid = Assert.IsType<GridFrame>(frame.Grid);
        Assert.Null(frame.Ruler);
        Assert.Empty(frame.Lines);                                                // the grid replaces the beat lines

        // 240 px a beat: 16ths are 60 px apart, so every 16th has a line; the downbeat's is the longest and brightest.
        Assert.Equal(60, grid.Lines[1].X - grid.Lines[0].X, 2);
        GridLineItem bar = grid.Lines.First(l => Math.Abs(l.X - 480) < 0.01);    // x 480: the first downbeat
        Assert.All(grid.Lines, l => Assert.True(l.Bottom - l.Top <= bar.Bottom - bar.Top + 0.01 && l.Colour.Alpha <= bar.Colour.Alpha));
        Assert.Contains(grid.Labels, l => l.Text == "1" && Math.Abs(l.X - 480) < 20);
        float baseline = frame.Glyphs[0].Y;
        Assert.All(grid.Labels, l => Assert.True(l.Y > baseline));               // numbers below the words

        // Every syllable sung so far on the row has a mark below the words; one just starting is still springing up.
        Assert.Equal(4, grid.Marks.Count);
        Assert.All(grid.Marks, m => Assert.True(m.Y > baseline));
        double onset = scene.Timing[scene.Runs[1].Timing].Onset;
        MarkItem springing = FrameEvaluator.Evaluate(scene, onset + 0.01).Grid!.Marks[1];
        Assert.True(springing.Height < grid.Marks[1].Height);
    }

    [Fact]
    public void Rhymes_can_colour_the_words_instead_of_blocks_and_hi_hats_take_the_word_colour()
    {
        Project Look(Project p, RhymeLook look) => p with
        {
            Visualisation = p.Visualisation with
            {
                Look = p.Visualisation.Look with { LyricDisplay = p.Visualisation.Look.LyricDisplay with { RhymeLook = look } }
            }
        };
        CompiledScene blocks = Compile(p => Look(p, RhymeLook.Blocks));
        GlyphRun block = blocks.Runs[3];                                          // "block", rhymed red
        double seconds = blocks.Timing[block.Timing].Onset + 0.1;
        SKColor red = blocks.Bands.First(b => b.Run == block.Index).Colour;

        FrameDescription withBlocks = FrameEvaluator.Evaluate(blocks, seconds);
        Assert.NotEmpty(withBlocks.Bands);
        Assert.NotEqual(red, withBlocks.Glyphs.Single(g => g.Syllable == block.Syllable).Colour);

        CompiledScene text = Compile(p =>
        {
            p = Look(p, RhymeLook.Text);
            p = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(p);
            return Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[2].Id, p.Song.TempoMap.TickAt(seconds - 0.05)).Apply(p);   // a hi-hat in "block"
        });
        FrameDescription coloured = FrameEvaluator.Evaluate(text, seconds);
        Assert.Empty(coloured.Bands);
        Assert.Equal(red, coloured.Glyphs.Single(g => g.Syllable == block.Syllable).Colour);
        Assert.Equal(red, coloured.Symbols.Single().Colour);                      // the hi-hat takes the word's rhyme colour
    }

    [Fact]
    public void In_loop_mode_a_drum_symbol_also_shows_on_the_rows_that_show_its_beat()
    {
        Wordrum.Core.Time.Tick at = Wordrum.Core.Time.Tick.FromBeats(4);         // row 1's first beat
        CompiledScene Scene(bool loop) => Compile(p =>
        {
            p = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(p);
            p = Wordrum.Core.Editing.DrumCommands.SetOverlayLoop(loop).Apply(p);
            return Wordrum.Core.Editing.DrumCommands.AddHit(p.Song.Drums.Kit[0].Id, at).Apply(p);   // a kick
        });
        CompiledScene single = Scene(false), looped = Scene(true);
        double seconds = single.TempoMap.SecondsAt(at) + Beat;

        SymbolItem own = Assert.Single(FrameEvaluator.Evaluate(single, seconds).Symbols);
        List<SymbolItem> both = [.. FrameEvaluator.Evaluate(looped, seconds).Symbols.OrderBy(s => s.Centre.Y)];
        Assert.Equal(2, both.Count);
        Assert.Equal(own.Centre, both[1].Centre);                                 // its own row, as before
        Assert.Equal(own.Centre.X + 4 * 240, both[0].Centre.X, 2);                // and the row above, 4 beats on, in its right padding
        Assert.Equal(own.Centre.Y - looped.RowSpacing, both[0].Centre.Y, 2);
    }
}
