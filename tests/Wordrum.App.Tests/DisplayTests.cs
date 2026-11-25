using Avalonia.Platform.Storage;
using Wordrum.App.Workspace;
using Wordrum.Core.Model;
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
}
