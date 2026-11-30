using Avalonia.Platform.Storage;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Core.Persistence;
using Wordrum.Layout.Scene;
using Wordrum.Rendering;

namespace Wordrum.App.Tests;

public class DisplayTests
{
    // A Transcriber verse file: first beat at 2 s, 8 beats to 6 s (120 BPM). Two lines; "block" and "clock" rhyme by
    // colour, "the block" / "the clock" by grouping. Note 1 is a rest.
    private const string Verse = """
        {
          "name": "Test verse",
          "paths": ["C:/old/place/test.txt", "C:/old/place/test.mp3"],
          "timing": [2.0, 6.0, 8],
          "syllables": [["Back", "on", "the", "block,"], ["round", "the", "clock"]],
          "notes": [
            ["Back",   0, 1, 1, 2, false, "white", 0, []],
            ["",       1, 2, 1, 2, false, "white", 0, []],
            ["on",     1, 1, 1, 2, false, "white", 0, []],
            ["the",    3, 2, 1, 2, false, "white", 0, []],
            ["block,", 2, 1, 1, 1, true,  "#FF0000", 0, []],
            ["round",  4, 1, 1, 2, false, "white", 0, ["adlib"]],
            ["the",    9, 2, 1, 2, false, "white", 0, []],
            ["clock",  5, 1, 1, 1, true,  "#ff0000", 0, []]
          ],
          "groupings": [["1a", 3, 4, "#008080"], ["1a", 6, 7, "#008080"]]
        }
        """;

    private sealed class FakeUi : IWorkspaceUi
    {
        public IStorageProvider StorageProvider => null!;

        public Task<SaveChoice> AskToSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Discard);
    }

    private static async Task<(MainViewModel ViewModel, FakePlatform Platform)> OpenVerseAsync()
    {
        var platform = new FakePlatform(new InMemoryVerseStorage(Verse));
        var viewModel = new MainViewModel(platform);
        viewModel.Workspace.AttachUi(new FakeUi());
        await viewModel.Workspace.OpenStartupProjectAsync();
        await viewModel.Display.Idle;
        return (viewModel, platform);
    }

    [Fact]
    public async Task Opening_a_verse_file_gives_its_grid_lyrics_rhymes_and_audio()
    {
        var (vm, platform) = await OpenVerseAsync();

        Project project = vm.Workspace.Project!;
        Assert.Equal("Test verse", project.Meta.Name);
        Assert.Equal(2.0, project.Song.TempoMap.Sections[0].DownbeatSeconds, 9);
        Assert.Equal(120, project.Song.TempoMap.Sections[0].Bpm, 6);
        Assert.Equal(2, project.Song.Lyrics.Phrases.Length);   // the file's two lines
        Assert.Equal(7, project.Song.Lyrics.AllSyllables().Count());
        Assert.Equal(2, project.Song.Rhymes.Length);           // the colour, then grouping "1a"
        Assert.Equal("C:/old/place/test.mp3", project.Song.Audio!.Path);
        Assert.NotNull(platform.Output.Loaded);                 // decoded through the verse storage
        Assert.Contains("Save to make it a Wordrum project", vm.Workspace.Status);

        CompiledScene scene = vm.Display.Scene;
        Assert.Equal(7, scene.Runs.Length);
        Assert.Equal(2.0, scene.Timing[0].Onset, 9);           // beat 0 is the first beat at 2 s
    }

    [Fact]
    public async Task The_frame_at_the_playhead_shows_the_sung_syllables()
    {
        var (vm, _) = await OpenVerseAsync();

        // "block," (beat 2) is sung at 3 s; by 3.1 s the whole first line is up, with its highlights: "block" by its
        // colour and "the" by grouping 1a.
        FrameDescription frame = FrameEvaluator.Evaluate(vm.Display.Scene, 3.1);

        Assert.Equal(4, frame.Glyphs.Count);
        Assert.Equal(2, frame.Bands.Count);
    }

    [Fact]
    public async Task Saving_a_verse_creates_a_project_package_with_the_audio_copied_in()
    {
        var (vm, platform) = await OpenVerseAsync();
        var package = new InMemoryProjectStorage(new Project());
        platform.NewProjectTarget = package;

        await vm.Workspace.SaveAsync();

        Assert.Same(package, vm.Workspace.Storage);
        Assert.False(vm.Workspace.Session!.IsDirty);
        Project saved = ProjectSerializer.Deserialize(package.SavedJson!);
        Assert.Equal("audio/test.mp3", saved.Song.Audio!.Path);
        Assert.Equal([9, 9, 9], package.Files["audio/test.mp3"]);
        Assert.Equal(7, saved.Song.Lyrics.AllSyllables().Count());
    }

    [Fact]
    public async Task Cancelling_save_as_leaves_the_verse_open()
    {
        var (vm, _) = await OpenVerseAsync();

        await vm.Workspace.SaveAsync();

        Assert.IsType<InMemoryVerseStorage>(vm.Workspace.Storage);
    }

    [Fact]
    public async Task Inspector_settings_are_undoable_commands_that_recompile()
    {
        var (vm, _) = await OpenVerseAsync();

        vm.DisplaySettings.CameraWidth = 16;
        vm.DisplaySettings.Transition = TransitionKind.Wipe;
        vm.DisplaySettings.SizePercent = 8;
        vm.DisplaySettings.PortraitCommand.Execute(null);
        await vm.Display.Idle;

        CompiledScene scene = vm.Display.Scene;
        Assert.Equal(16 + 2 * StandardRegimeSettings.DefaultCameraPadding, scene.Camera.Width);
        Assert.Equal(TransitionKind.Wipe, scene.Display.Transition);
        Assert.Equal(1080, scene.Width);
        Assert.Equal(0.08 * 1920, scene.Runs[0].Text.Size, 3);
        Assert.Equal("PREVIEW · 9:16 · 1080×1920", vm.DisplaySettings.CanvasCaption);

        vm.Workspace.Undo(); // the canvas
        Assert.Equal(1920, vm.DisplaySettings.CanvasWidth);
    }

    [Fact]
    public async Task A_bad_colour_is_reported_and_ignored()
    {
        var (vm, _) = await OpenVerseAsync();

        vm.DisplaySettings.BackgroundColour = "not a colour";
        Assert.Equal("#000000", vm.DisplaySettings.BackgroundColour);
        Assert.Contains("isn't a colour", vm.Workspace.Status);

        vm.DisplaySettings.BackgroundColour = "#172320";
        Assert.Equal("#172320", vm.DisplaySettings.BackgroundColour);
    }

    [Fact]
    public async Task Export_offers_the_verse_and_writes_every_frame_with_its_audio()
    {
        var (vm, platform) = await OpenVerseAsync();
        Stages.Export.ExportViewModel export = vm.Export;

        Assert.Equal(["Test verse", "Whole song"], export.Ranges.Select(r => r.Name));
        Assert.Equal(2.0m, export.StartSeconds);                 // the verse: bar 1 at 2 s…
        Assert.Equal(6.0m, export.EndSeconds);                   // …to the end of its 2 bars
        Assert.Equal(1080, export.SelectedSize!.ShortSide);
        Assert.Equal("0:04.0 long · 120 frames", export.RangeSummary);

        export.SelectedSize = export.Sizes[0];                   // 720p keeps the test quick
        await export.ExportCommand.ExecuteAsync(null);

        CountingEncoder encoder = platform.FakeExport.LastEncoder!;
        Assert.Equal(120, encoder.Frames);
        Assert.True(encoder.Finished);
        Assert.Equal((1280, 720), (encoder.Settings!.Width, encoder.Settings.Height));
        Assert.NotNull(encoder.Settings.Audio);
        Assert.Equal(2.0, encoder.Settings.AudioStartSeconds, 9);
        Assert.Contains("Exported", vm.Workspace.Status);
        Assert.False(export.IsExporting);
    }

    [Fact]
    public async Task The_selection_sets_rows_and_rhyme_groups()
    {
        var (vm, _) = await OpenVerseAsync();
        Project project = vm.Workspace.Project!;
        Syllable round = project.Song.Lyrics.Phrases[1].Words[0].Syllables[0];
        Syllable back = project.Song.Lyrics.Phrases[0].Words[0].Syllables[0];
        Wordrum.App.Stages.Visualise.VerseSelectionViewModel selected = vm.Selected;

        vm.Selection.Set([round.Id]);
        Assert.Contains("round", selected.SelectionText);
        Assert.Contains("chosen automatically", selected.RowSummary);

        selected.PinRow = true;                                   // pins the row it's on now
        await vm.Display.Idle;
        Assert.Contains("pinned", selected.RowSummary);

        vm.Selection.Set([round.Id, back.Id]);
        selected.NewGroupCommand.Execute(null);
        Assert.Equal(3, vm.Workspace.Project!.Song.Rhymes.Length);
        Assert.Equal(3, selected.Groups.Count);
        Assert.Equal("In \"Rhyme 3\".", selected.SelectionRhyme);

        selected.Groups[^1].Colour = "not a colour";              // ignored
        selected.Groups[^1].Colour = "#123456";
        Assert.Equal("#123456", vm.Workspace.Project!.Visualisation.Look.Typography.RhymeStyles[^1].Colour);

        selected.RemoveFromGroupsCommand.Execute(null);
        Assert.Equal(2, vm.Workspace.Project!.Song.Rhymes.Length);
        Assert.Equal("Not in a rhyme group.", selected.SelectionRhyme);
    }

    [Fact]
    public async Task The_selection_can_have_its_own_transition_and_lead_in()
    {
        var (vm, _) = await OpenVerseAsync();
        Syllable round = vm.Workspace.Project!.Song.Lyrics.Phrases[1].Words[0].Syllables[0];
        var selected = vm.Selected;
        vm.Selection.Set([round.Id]);
        Assert.Null(selected.OwnTransition!.Kind);                   // follows the song's at first
        Assert.False(selected.OwnLeadIn);

        selected.OwnTransition = selected.TransitionChoices.First(c => c.Kind == TransitionKind.Wipe);
        selected.OwnLeadIn = true;
        selected.LeadInBeats = 1;
        await vm.Display.Idle;

        Assert.Equal(TransitionKind.Wipe, vm.Workspace.Project!.Visualisation.Look.LyricDisplay.SyllableOverrides[round.Id].Transition);
        Assert.Equal(Tick.FromBeats(1), vm.Workspace.Project!.Song.Lyrics.FindSyllable(round.Id)!.LeadIn);
        CompiledScene scene = vm.Display.Scene;
        GlyphRun run = scene.Runs.First(r => r.Syllable == round.Id);
        Assert.Equal(TransitionKind.Wipe, run.Transition);
        SyllableTiming timing = scene.Timing[run.Timing];
        double beat = 60 / scene.TempoMap.BpmAt(round.Onset);
        Assert.Equal(timing.Onset - beat, timing.LeadInStart, 3);     // a whole beat of lead-in now

        selected.OwnLeadIn = false;                                   // back to the song's
        selected.OwnTransition = selected.TransitionChoices[0];
        Assert.Null(vm.Workspace.Project!.Song.Lyrics.FindSyllable(round.Id)!.LeadIn);
        Assert.False(vm.Workspace.Project!.Visualisation.Look.LyricDisplay.SyllableOverrides.ContainsKey(round.Id));
    }

    [Fact]
    public async Task Pins_are_counted_and_unpin_all_clears_them()
    {
        var (vm, _) = await OpenVerseAsync();
        Project project = vm.Workspace.Project!;
        WordId round = project.Song.Lyrics.Phrases[1].Words[0].Id;

        vm.Selection.Set([project.Song.Lyrics.Phrases[1].Words[0].Syllables[0].Id]);
        vm.Selected.PinRow = true;
        Assert.Equal("1 word is pinned to a row.", vm.DisplaySettings.PinnedWordsText);

        vm.DisplaySettings.RowMode = RowMode.Loop;                // the regime's row mode; the pin stays
        Assert.Equal(RowMode.Loop, vm.Workspace.Project!.Visualisation.Layout.Placement.Standard.RowMode);
        Assert.True(vm.Workspace.Project!.Visualisation.Layout.WordRows.ContainsKey(round));

        vm.DisplaySettings.ClearPinsCommand.Execute(null);
        Assert.Empty(vm.Workspace.Project!.Visualisation.Layout.WordRows);
        Assert.Equal("No words are pinned to a row.", vm.DisplaySettings.PinnedWordsText);
        Assert.False(vm.Selected.PinRow);
    }

    [Fact]
    public async Task Up_and_down_move_the_selected_words_a_row_and_pin_them()
    {
        var (vm, _) = await OpenVerseAsync();
        // Rows a beat wide, so the words are spread over many rows.
        vm.DisplaySettings.RowPatterns[0].Width = 1;
        vm.DisplaySettings.RowPatterns[0].Shift = 1;
        await vm.Display.Idle;
        Project project = vm.Workspace.Project!;
        Word round = project.Song.Lyrics.Phrases[1].Words[0];
        var selected = vm.Selected;
        vm.Selection.Set([round.Syllables[0].Id]);

        int RowOf() => vm.Display.Scene.Rows[vm.Display.Scene.Runs.First(r => r.Word == round.Id && r.IsPrimary).Row].IndexInSection;
        int before = RowOf();

        Assert.True(selected.MoveByKey(+1));                     // the Down arrow
        await vm.Display.Idle;
        Assert.Equal(before + 1, vm.Workspace.Project!.Visualisation.Layout.WordRows[round.Id].RowChoice);
        Assert.Equal(before + 1, RowOf());
        Assert.True(selected.PinRow);

        selected.MoveUpCommand.Execute(null);
        await vm.Display.Idle;
        Assert.Equal(before, RowOf());

        // Keep going up until there's no row above that shows the word; then it stays and says why.
        for (int i = 0; i < 20 && selected.MoveMessage == ""; i++)
        {
            selected.MoveUpCommand.Execute(null);
            await vm.Display.Idle;
        }
        Assert.StartsWith("Can't move up", selected.MoveMessage);
        int top = RowOf();
        selected.MoveUpCommand.Execute(null);
        await vm.Display.Idle;
        Assert.Equal(top, RowOf());

        vm.DisplaySettings.RowMode = RowMode.Loop;                // Up/Down still choose the word's own row in loop mode
        Assert.True(selected.MoveByKey(+1));
    }

    [Fact]
    public async Task Row_layouts_are_listed_edited_added_and_removed()
    {
        var (vm, _) = await OpenVerseAsync();
        var settings = vm.DisplaySettings;
        var first = Assert.Single(settings.RowPatterns);
        Assert.Equal("Row 1 on", first.Label);
        Assert.False(first.CanRemove);                             // there is always one

        settings.AddRowPatternCommand.Execute(null);
        Assert.Equal(2, settings.RowPatterns.Count);
        Assert.Same(first, settings.RowPatterns[0]);               // updated in place, not rebuilt
        first.Repeat = 3;
        Assert.Equal("Rows 1–3", first.Label);
        Assert.Equal("Row 4 on", settings.RowPatterns[1].Label);

        settings.RowPatterns[1].Width = 6;
        settings.RowPatterns[1].Shift = 2;
        await vm.Display.Idle;
        var rows = vm.Workspace.Project!.Visualisation.Layout.Placement.Standard.Rows;
        Assert.Equal([(4, 4, 3), (6, 2, 1)], rows.Select(r => (r.Width, r.Shift, r.Repeat)));

        settings.RowPatterns[0].RemoveCommand.Execute(null);
        Assert.Equal(6, Assert.Single(settings.RowPatterns).Width);
        vm.Workspace.Undo();
        Assert.Equal(2, settings.RowPatterns.Count);

        settings.CameraPaddingLeft = 1;
        settings.CameraPaddingRight = 1.5m;
        settings.ActiveRowPercent = 50;
        await vm.Display.Idle;
        Assert.Equal(StandardRegimeSettings.DefaultCameraWidth + 2.5, vm.Display.Scene.Camera.Width);
        Assert.Equal(0.5, vm.Display.Scene.Camera.RowPosition);
    }

    [Fact(Skip = "Phase styles are switched off (Wordrum.Core.Features.PhaseStyles); unskip when they return.")]
    public async Task Styles_are_added_and_used_for_phases_and_selected_syllables()
    {
        var (vm, _) = await OpenVerseAsync();
        var styles = vm.Styles;
        Assert.Single(styles.Styles);
        Assert.True(styles.Styles[0].IsBase);

        styles.AddStyleCommand.Execute(null);
        Assert.Equal(2, styles.Styles.Count);
        var loud = styles.Styles[1];
        loud.Name = "Loud";
        loud.Colour = "#FFCC00";
        Assert.Equal("Loud", vm.Workspace.Project!.Visualisation.Look.Typography.Styles[1].Name);

        styles.ActiveStyle = styles.Choices.First(c => c.Name == "Loud");
        Assert.Equal(loud.Id, vm.Workspace.Project!.Visualisation.Look.LyricDisplay.ActiveStyle);
        await vm.Display.Idle;
        Assert.All(vm.Display.Scene.Runs, r => Assert.NotNull(r.Sung));

        Syllable first = vm.Workspace.Project!.Song.Lyrics.AllSyllables().First();
        vm.Selection.Set([first.Id]);
        vm.Selected.OwnActiveStyle = vm.Selected.StyleChoices.First(c => c.Id == styles.Styles[0].Id);   // this one stays plain
        await vm.Display.Idle;
        Assert.Null(vm.Display.Scene.Runs.First(r => r.Syllable == first.Id).Sung);

        loud.DeleteCommand.Execute(null);
        Assert.Single(styles.Styles);
        Assert.Null(vm.Workspace.Project!.Visualisation.Look.LyricDisplay.ActiveStyle);
    }

    [Fact]
    public async Task Split_and_merge_change_the_selected_syllables_notes()
    {
        var (vm, _) = await OpenVerseAsync();
        Syllable[] before = [.. vm.Workspace.Project!.Song.Lyrics.AllSyllables()];
        int notes = RhythmCommands.Effective(vm.Workspace.Project!).Length;

        vm.Selection.Set([before[0].Id]);
        Assert.True(vm.Selected.SplitNoteCommand.CanExecute(null));
        Assert.False(vm.Selected.MergeNotesCommand.CanExecute(null));
        vm.Selected.SplitNoteCommand.Execute(null);
        Assert.Equal(notes + 1, RhythmCommands.Effective(vm.Workspace.Project!).Length);
        Syllable first = vm.Workspace.Project!.Song.Lyrics.AllSyllables().First();
        Assert.Equal(before[0].Duration.Value / 2, first.Duration.Value);   // half its note
        Assert.Equal(first.End, vm.Workspace.Project!.Song.Lyrics.AllSyllables().ElementAt(1).Onset); // the next syllable moved into the other half

        Syllable[] now = [.. vm.Workspace.Project!.Song.Lyrics.AllSyllables()];
        vm.Selection.Set([now[0].Id, now[1].Id]);
        vm.Selected.MergeNotesCommand.Execute(null);
        Assert.Equal(notes, RhythmCommands.Effective(vm.Workspace.Project!).Length);
        Assert.Equal(before[0].Duration, vm.Workspace.Project!.Song.Lyrics.AllSyllables().First().Duration);
    }

    [Fact]
    public async Task A_variant_is_a_new_project_for_another_shape_and_pulls_the_sources_changes()
    {
        var (vm, platform) = await OpenVerseAsync();
        var source = new InMemoryProjectStorage(new Project()) { Location = "songs/verse" };
        platform.Projects[source.Location!] = source;
        platform.NewProjectTarget = source;
        await vm.Workspace.SaveAsync();                                  // the verse becomes a project package
        WordId round = vm.Workspace.Project!.Song.Lyrics.Phrases[1].Words[0].Id;

        var variantStorage = new InMemoryProjectStorage(new Project()) { Location = "songs/verse 9x16" };
        platform.NewProjectTarget = variantStorage;
        vm.DisplaySettings.VariantShape = vm.DisplaySettings.VariantShapes.First(s => s.Label == "9:16");
        await vm.DisplaySettings.CreateVariantCommand.ExecuteAsync(null);

        Assert.Same(variantStorage, vm.Workspace.Storage);
        Project variant = vm.Workspace.Project!;
        Assert.Equal((1080, 1920), (variant.Visualisation.Layout.Canvas.Width, variant.Visualisation.Layout.Canvas.Height));
        Assert.Equal("songs/verse", variant.Meta.VariantOf!.Path);
        Assert.Equal([9, 9, 9], variantStorage.Files["audio/test.mp3"]);  // the audio came along
        Assert.True(vm.DisplaySettings.IsVariant);

        // The source's lyrics change; the variant pulls them in and keeps its canvas.
        Project changed = Wordrum.Core.Editing.VerseCommands.SetWordRows([round], 2).Apply(await source.LoadAsync());
        changed = changed with { Song = changed.Song with { Lyrics = changed.Song.Lyrics with { Phrases = changed.Song.Lyrics.Phrases.RemoveAt(1) } } };
        await source.SaveAsync(changed);
        await vm.DisplaySettings.PullFromSourceCommand.ExecuteAsync(null);

        Assert.Single(vm.Workspace.Project!.Song.Lyrics.Phrases);
        Assert.Equal(1920, vm.Workspace.Project!.Visualisation.Layout.Canvas.Height);
        vm.Workspace.Undo();
        Assert.Equal(2, vm.Workspace.Project!.Song.Lyrics.Phrases.Length);
    }

    [Fact]
    public void New_projects_type_their_syllables_in()
    {
        Assert.Equal(TransitionKind.Typewriter, new LyricDisplay().Transition);
    }

    [Fact]
    public async Task Drum_symbols_picked_on_the_display_move_alone_or_with_the_same_hit_in_other_rows()
    {
        var (vm, _) = await OpenVerseAsync();
        vm.Drums.AddDefaultKitCommand.Execute(null);
        DrumVoiceId snare = vm.Drums.Voices[1].Id, kick = vm.Drums.Voices[0].Id;
        // The verse's two rows hold beats 0–3 and 4–7: a snare on each row's last beat, a kick there too, and a snare on a 2.
        foreach ((DrumVoiceId voice, int beat) in new[] { (snare, 3), (snare, 7), (kick, 7), (snare, 1) })
            vm.Workspace.Execute(DrumCommands.AddHit(voice, Tick.FromBeats(beat)));
        await vm.Display.Idle;
        DrumHitId Hit(DrumVoiceId voice, int beat) => vm.Workspace.Project!.Song.Drums.Hits.Single(h => h.VoiceId == voice && h.At == Tick.FromBeats(beat)).Id;
        var overlay = vm.DrumOverlay;

        overlay.SelectHit(Hit(snare, 3), extend: false);
        Assert.Equal("Snare", overlay.SelectedVoice!.Name);                   // picking a symbol picks its voice
        Assert.Equal([Hit(snare, 3)], overlay.HitsToMove());
        overlay.MoveScope = Wordrum.App.Stages.Visualise.DrumOverlayViewModel.MoveScopes[1];   // all rows
        Assert.Equal(new[] { Hit(snare, 3), Hit(snare, 7) }.ToHashSet(), overlay.HitsToMove().ToHashSet());

        overlay.SelectHit(Hit(snare, 7), extend: false);
        overlay.MoveScope = Wordrum.App.Stages.Visualise.DrumOverlayViewModel.MoveScopes[2];   // this and later rows
        Assert.Equal([Hit(snare, 7)], overlay.HitsToMove());

        overlay.MoveScope = Wordrum.App.Stages.Visualise.DrumOverlayViewModel.MoveScopes[1];
        Assert.True(overlay.MoveRows(-1));                                      // as the Right arrow does
        Assert.Equal(-1, vm.Workspace.Project!.Visualisation.Layout.DrumRows[Hit(snare, 3)]);
        Assert.Equal(-1, vm.Workspace.Project!.Visualisation.Layout.DrumRows[Hit(snare, 7)]);
        Assert.Equal(2, vm.Workspace.Project!.Visualisation.Layout.DrumRows.Count);

        overlay.ResetRowsCommand.Execute(null);
        Assert.Empty(vm.Workspace.Project!.Visualisation.Layout.DrumRows);
        overlay.ClearHits();
        Assert.False(overlay.MoveRows(-1));
    }
}
