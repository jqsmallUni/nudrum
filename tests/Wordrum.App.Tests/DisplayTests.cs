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

        vm.DisplaySettings.ScreenWidth = 16;
        vm.DisplaySettings.Transition = TransitionKind.Wipe;
        vm.DisplaySettings.SizePercent = 8;
        vm.DisplaySettings.PortraitCommand.Execute(null);
        await vm.Display.Idle;

        CompiledScene scene = vm.Display.Scene;
        Assert.Equal(16, scene.Rows[0].Frame.ScreenWidth);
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

        selected.RowMode = RowMode.Loop;
        Assert.Equal(RowMode.Loop, vm.Workspace.Project!.Visualisation.Layout.WordRows[project.Song.Lyrics.Phrases[1].Words[0].Id].Mode);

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
    public async Task The_songs_row_mode_is_the_default_and_apply_to_all_clears_word_settings()
    {
        var (vm, _) = await OpenVerseAsync();
        Project project = vm.Workspace.Project!;
        WordId round = project.Song.Lyrics.Phrases[1].Words[0].Id;

        vm.Selection.Set([project.Song.Lyrics.Phrases[1].Words[0].Syllables[0].Id]);
        vm.Selected.PinRow = true;
        Assert.Contains("1 word has", vm.DisplaySettings.WordOverridesText);

        vm.DisplaySettings.RowMode = RowMode.Loop;                // the default changes; the pin stays
        Assert.True(vm.Workspace.Project!.Visualisation.Layout.WordRows.ContainsKey(round));
        Assert.Equal(RowMode.Loop, vm.Selected.RowMode);          // the selection shows the default it follows

        vm.DisplaySettings.ApplyRowModeToAllCommand.Execute(null);
        Assert.Empty(vm.Workspace.Project!.Visualisation.Layout.WordRows);
        Assert.Equal("No words have their own row setting.", vm.DisplaySettings.WordOverridesText);
        Assert.False(vm.Selected.PinRow);
    }

    [Fact]
    public async Task Up_and_down_move_the_selected_words_a_row_and_pin_them()
    {
        var (vm, _) = await OpenVerseAsync();
        // A narrow screen, so the words are on several rows and each is seen on its neighbours too.
        vm.DisplaySettings.ScreenWidth = 2;
        vm.DisplaySettings.LoopWidth = 1;
        await vm.Display.Idle;
        Project project = vm.Workspace.Project!;
        Word round = project.Song.Lyrics.Phrases[1].Words[0];
        var selected = vm.Selected;
        vm.Selection.Set([round.Syllables[0].Id]);
        Assert.True(selected.IsSimple);

        int RowOf() => vm.Display.Scene.Rows[vm.Display.Scene.Runs.First(r => r.Word == round.Id && r.IsPrimary).Row].Frame.K;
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

        selected.RowMode = RowMode.Loop;                          // no Up/Down for loop words
        Assert.False(selected.IsSimple);
        Assert.False(selected.MoveByKey(-1));
    }

    [Fact]
    public async Task Ruler_values_follow_the_playhead_and_keys_change_them_from_a_bar()
    {
        var (vm, _) = await OpenVerseAsync();
        var settings = vm.DisplaySettings;
        TempoMap map = vm.Workspace.Project!.Song.TempoMap;

        vm.Workspace.Transport.Seek(map.SecondsAt(Tick.FromBeats(map.FirstBeatOfBar(2)) + new Tick(100)));
        Tick bar2 = Tick.FromBeats(map.FirstBeatOfBar(2));
        Assert.Equal(bar2, settings.KeyTick);
        Assert.False(settings.ScreenWidthKeyed);

        settings.ToggleKeyCommand.Execute("ScreenWidth");
        Assert.True(settings.ScreenWidthKeyed);
        settings.ScreenWidth = 7;                                  // from bar 2 on
        Assert.Equal(RulerSettings.DefaultScreenWidth, KeyframeCommands.ValueAt(vm.Workspace.Project!.Visualisation.Layout.Ruler, RulerParam.ScreenWidth, Tick.Zero));
        Assert.Equal(7, KeyframeCommands.ValueAt(vm.Workspace.Project!.Visualisation.Layout.Ruler, RulerParam.ScreenWidth, bar2));

        vm.Workspace.Transport.Seek(0);                            // back at bar 1: the starting value, no key here
        Assert.Equal((decimal)RulerSettings.DefaultScreenWidth, settings.ScreenWidth);
        Assert.False(settings.ScreenWidthKeyed);
        Assert.Contains("1 key", settings.KeyBarText);

        await vm.Display.Idle;
        var rows = vm.Display.Scene.Rows;
        Assert.Contains(rows, r => r.Frame.ScreenWidth == 7);     // rows from bar 2 use the new width

        vm.Workspace.Transport.Seek(map.SecondsAt(bar2));
        settings.ToggleKeyCommand.Execute("ScreenWidth");         // removes the key
        Assert.Single(vm.Workspace.Project!.Visualisation.Layout.Ruler.ScreenWidth.Keys);
    }

    [Fact]
    public void New_projects_type_their_syllables_in()
    {
        Assert.Equal(TransitionKind.Typewriter, new LyricDisplay().Transition);
    }
}
