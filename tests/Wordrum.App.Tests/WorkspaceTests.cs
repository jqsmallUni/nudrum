using Wordrum.App;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.App.Stages.BeatGrid;

namespace Wordrum.App.Tests;

public class WorkspaceTests
{
    private static Project SongWithGrid() => Project.CreateNew("Song") with
    {
        Song = new Song
        {
            Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
            TempoMap = TempoMap.Constant(120, downbeatSeconds: 0.5, bars: 5)
        }
    };

    private static async Task<(MainViewModel ViewModel, FakePlatform Platform, InMemoryProjectStorage Storage)> OpenAsync(Project project)
    {
        var storage = new InMemoryProjectStorage(project);
        var platform = new FakePlatform(storage);
        var viewModel = new MainViewModel(platform);
        await viewModel.Workspace.OpenStartupProjectAsync();
        return (viewModel, platform, storage);
    }

    [Fact]
    public async Task Opening_a_project_loads_its_audio_and_beat_grid()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid());

        Assert.True(vm.Workspace.HasProject);
        Assert.NotNull(vm.Workspace.Peaks);
        Assert.NotNull(platform.Output.Loaded);
        Assert.True(vm.Workspace.Transport.HasAudio);
        Assert.Equal(20, platform.Output.Clicks.Count); // beats at 0.5 s … 10 s
        Assert.True(platform.Output.Clicks[0].Accent);  // the first beat is bar 1, beat 1
        Assert.False(platform.Output.Clicks[1].Accent);
        Assert.True(vm.BeatGrid.HasBeatGrid);
    }

    [Fact]
    public async Task An_audio_device_that_fails_to_open_is_reported_not_a_crash()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid());
        platform.Output.PlayFails = new System.Runtime.InteropServices.COMException("0x8889000F", unchecked((int)0x8889000F));

        vm.Workspace.Transport.TogglePlay();

        Assert.False(vm.Workspace.Transport.IsPlaying);
        Assert.StartsWith("Couldn't play: the audio output failed", vm.Workspace.Status);

        platform.Output.PlayFails = null;                 // the device is back
        vm.Workspace.Transport.TogglePlay();
        Assert.True(vm.Workspace.Transport.IsPlaying);
    }

    [Fact]
    public async Task Position_text_shows_bar_and_beat()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid());

        platform.Output.PositionSeconds = 1.6; // 0.5 s is bar 1, so 1.6 s is beat 3 (1.5 s) of bar 1
        vm.Workspace.Transport.Refresh();

        Assert.Equal("0:01.600 | bar 1, beat 3", vm.PositionText);
    }

    [Fact]
    public async Task Edits_mark_the_project_dirty_and_save_clears_it()
    {
        var (vm, _, storage) = await OpenAsync(SongWithGrid());

        vm.Workspace.Execute(TempoMapCommands.MoveBeat(0, 0.51));
        Assert.EndsWith("• — Wordrum", vm.Workspace.Title);

        await vm.Workspace.SaveAsync();
        Assert.Equal("Song — Wordrum", vm.Workspace.Title);
        Assert.Contains("0.51", storage.SavedJson);
    }

    [Fact]
    public async Task Changing_the_grid_updates_clicks_and_undo_restores_them()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid());
        double before = platform.Output.Clicks[0].Seconds;

        vm.Workspace.Execute(TempoMapCommands.MoveBeat(0, before + 0.1));
        Assert.Equal(before + 0.1, platform.Output.Clicks[0].Seconds, 9);

        vm.Workspace.Undo();
        Assert.Equal(before, platform.Output.Clicks[0].Seconds, 9);
    }

    [Fact]
    public async Task Tapping_four_beats_offers_a_grid()
    {
        var (vm, platform, _) = await OpenAsync(Project.CreateNew("Empty") with { Song = SongWithGrid().Song with { TempoMap = new TempoMap() } });

        foreach (double t in new[] { 1.0, 1.6, 2.2, 2.8 })
        {
            platform.Output.PositionSeconds = t;
            vm.Workspace.Transport.Refresh();
            vm.BeatGrid.Tap();
        }

        Assert.True(vm.BeatGrid.ApplyTapsCommand.CanExecute(null));
        vm.BeatGrid.ApplyTapsCommand.Execute(null);

        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Assert.Equal(100, map.BpmAt(Tick.Zero), 6);
        Assert.Equal(1, map.BarAt(map.TickAt(1.0)).Bar);
    }

    [Fact]
    public async Task Applying_taps_to_a_beat_section_keeps_its_downbeat()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid());

        foreach (double t in new[] { 3.0, 3.6, 4.2, 4.8 })
        {
            platform.Output.PositionSeconds = t;
            vm.Workspace.Transport.Refresh();
            vm.BeatGrid.Tap();
        }
        vm.BeatGrid.BeatSections[0].ApplyTapsCommand.Execute(null);

        BeatSection section = vm.Workspace.Project!.Song.TempoMap.Sections.Single();
        Assert.Equal(0.5, section.DownbeatSeconds, 9);
        Assert.Equal(100, section.Bpm, 6);
        Assert.Equal("100", vm.BeatGrid.BeatSections[0].BpmText);
    }

    [Fact]
    public async Task Each_card_edits_its_beat_section()
    {
        var (vm, _, _) = await OpenAsync(SongWithGrid());
        BeatSectionItemViewModel card = vm.BeatGrid.BeatSections.Single();

        card.BpmText = "96";
        card.DownbeatText = "0:01.000";
        card.Denominator = 8;

        BeatSection section = vm.Workspace.Project!.Song.TempoMap.Sections.Single();
        Assert.Equal((96.0, 1.0, 8), (Math.Round(section.Bpm, 6), section.DownbeatSeconds, section.Denominator));
        Assert.Equal("0:01.000", vm.BeatGrid.BeatSections[0].DownbeatText);
    }

    [Fact]
    public async Task Invalid_values_are_rejected_and_the_card_shows_the_real_ones()
    {
        var (vm, _, _) = await OpenAsync(SongWithGrid());
        BeatSectionItemViewModel card = vm.BeatGrid.BeatSections.Single();

        card.BpmText = "fast";
        card.DownbeatText = "soon";

        Assert.Equal("120", card.BpmText);
        Assert.Equal("0:00.500", card.DownbeatText);
        Assert.False(vm.Workspace.Session!.CanUndo);
    }

    [Fact]
    public async Task A_new_beat_section_follows_the_last_and_overlaps_are_refused()
    {
        var (vm, _, _) = await OpenAsync(SongWithGrid());

        vm.BeatGrid.AddBeatSectionCommand.Execute(null);
        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Assert.Equal(2, vm.BeatGrid.BeatSections.Count);
        Assert.Equal(map.Sections[0].EndSeconds, map.Sections[1].DownbeatSeconds, 9);
        Assert.Equal("Bars 6–13 · 0:10.500 to 0:26.500", vm.BeatGrid.BeatSections[1].Summary);

        vm.BeatGrid.BeatSections[0].Bars = 6;   // would run into section 2

        Assert.Equal(5, vm.Workspace.Project!.Song.TempoMap.Sections[0].Bars);
        Assert.Equal(5, vm.BeatGrid.BeatSections[0].Bars);
        Assert.Contains("overlap", vm.Workspace.Status);
        Assert.Contains(DebugOutput.Entries, e => e.Contains("overlap"));
    }

    [Fact]
    public async Task A_beat_section_is_added_at_the_playhead_before_the_first()
    {
        var (vm, platform, _) = await OpenAsync(SongWithGrid() with
        {
            Song = SongWithGrid().Song with { TempoMap = TempoMap.Constant(120, downbeatSeconds: 5, bars: 2) }
        });
        platform.Output.PositionSeconds = 1;
        vm.Workspace.Transport.Refresh();

        vm.BeatGrid.AddBeatSectionCommand.Execute(null);

        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Assert.Equal(2, map.Sections.Length);
        Assert.Equal(1.0, map.Sections[0].DownbeatSeconds, 9);
        Assert.Equal(2, map.Sections[0].Bars);                 // two 2 s bars fit before 5 s
    }

    [Fact]
    public async Task Section_list_follows_the_project()
    {
        var (vm, _, _) = await OpenAsync(SongWithGrid());

        vm.BeatGrid.AddSectionAtPlayheadCommand.Execute(null);
        Assert.Single(vm.BeatGrid.Sections);
        Assert.Equal("Verse 1", vm.BeatGrid.Sections[0].Name);

        vm.BeatGrid.Sections[0].LengthBars = 4;
        Section section = vm.Workspace.Project!.Song.Sections.Single();
        TempoMap map = vm.Workspace.Project.Song.TempoMap;
        Assert.Equal(4, map.BarAt(section.End).Bar - map.BarAt(section.Start).Bar);

        vm.Workspace.Undo();
        Assert.Equal(8, vm.BeatGrid.Sections[0].LengthBars);
    }

    [Fact]
    public async Task Saving_copies_font_files_into_the_package()
    {
        string file = Path.Combine(Path.GetTempPath(), $"wordrum-test-{Guid.NewGuid():N}.ttf");
        await File.WriteAllBytesAsync(file, [1, 2, 3, 4]);
        try
        {
            Project project = Wordrum.Core.Editing.StyleCommands.SetFont(default, null, file).Apply(SongWithGrid());
            var (vm, _, storage) = await OpenAsync(project);

            await vm.Workspace.SaveAsync();

            FontRef font = Assert.Single(vm.Workspace.Project!.Visualisation.Look.Typography.Fonts);
            Assert.Equal($"fonts/{Path.GetFileName(file)}", font.Path);              // now inside the package
            Assert.Equal([1, 2, 3, 4], storage.Files[font.Path]);
            Assert.Contains("fonts/", storage.SavedJson);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
