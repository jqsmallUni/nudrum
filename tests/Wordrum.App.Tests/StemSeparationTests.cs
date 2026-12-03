using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class StemSeparationTests
{
    private static async Task<(MainViewModel ViewModel, FakePlatform Platform, InMemoryProjectStorage Storage)> OpenAsync(FakeSeparator? separator, params Section[] verses)
    {
        Project project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
                TempoMap = TempoMap.Constant(120, bars: 5),
                Sections = [.. verses]
            }
        };
        var storage = new InMemoryProjectStorage(project);
        var platform = new FakePlatform(storage) { StemSeparator = separator };
        var viewModel = new MainViewModel(platform);
        await viewModel.Workspace.OpenStartupProjectAsync();
        return (viewModel, platform, storage);
    }

    [Fact]
    public async Task Separating_imports_both_stems_into_the_package()
    {
        var separator = new FakeSeparator();
        var (vm, _, storage) = await OpenAsync(separator);

        await vm.Workspace.SeparateStemsCommand.ExecuteAsync(null);

        Stems stems = vm.Workspace.Project!.Song.Audio!.Stems;
        Assert.Equal("audio/song (vocals).wav", stems.Vocals?.Path);
        Assert.Equal("audio/song (drums).wav", stems.Drums?.Path);
        Assert.Equal([4, 5, 6], storage.Files["audio/song (drums).wav"]);
        Assert.NotNull(vm.Workspace.Stem(StemKind.Drums));
        Assert.Equal(0, stems.Vocals!.OffsetSeconds); // separated from the decoded mix: lined up by construction
        Assert.Equal(0, stems.Drums!.OffsetSeconds);
        Assert.Contains("Separated song", vm.Workspace.Status);
    }

    [Fact]
    public async Task A_missing_separator_says_how_to_install_it()
    {
        var separator = new FakeSeparator { IsAvailable = false };
        var (vm, _, _) = await OpenAsync(separator);

        await vm.Workspace.SeparateStemsCommand.ExecuteAsync(null);

        Assert.Equal(0, separator.Runs);
        Assert.Equal("Not installed", vm.Workspace.Status);
        Assert.True(vm.ProjectStage.SeparatorMissing);
    }

    [Fact]
    public async Task Verses_only_separates_just_the_verses_and_keeps_the_stems_full_length()
    {
        // 120 BPM: bar 2 is 2–4 s. With a second either side, 1–5 s of the 10 s song goes to the separator.
        var separator = new FakeSeparator();
        var verse = new Section { Id = new SectionId(1), Name = "Verse 1", Start = Tick.FromBeats(4), End = Tick.FromBeats(8) };
        var (vm, platform, _) = await OpenAsync(separator, verse);
        Assert.True(vm.Workspace.SeparateVersesOnly);

        await vm.Workspace.SeparateStemsCommand.ExecuteAsync(null);

        Assert.Equal(4.0, separator.LastInput!.DurationSeconds, 3);
        Assert.Equal(10.0, vm.Workspace.Stem(StemKind.Vocals)!.Audio.DurationSeconds, 3);
        Assert.Contains("Separated the 1 verse", vm.Workspace.Status);
    }

    [Fact]
    public async Task Turning_verses_only_off_separates_the_whole_song()
    {
        var separator = new FakeSeparator();
        var verse = new Section { Id = new SectionId(1), Name = "Verse 1", Start = Tick.FromBeats(4), End = Tick.FromBeats(8) };
        var (vm, _, _) = await OpenAsync(separator, verse);
        vm.Workspace.SeparateVersesOnly = false;

        await vm.Workspace.SeparateStemsCommand.ExecuteAsync(null);

        Assert.Equal(10.0, separator.LastInput!.DurationSeconds, 3);
    }
}
