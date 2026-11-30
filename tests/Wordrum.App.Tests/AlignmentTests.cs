using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class AlignmentTests
{
    // 120 BPM; "Verse" is bars 1–2 (0–4 s). Its first bar is split in four, so it holds five syllables.
    private static async Task<(MainViewModel ViewModel, FakeVocalAligner Aligner)> OpenAsync(params double?[] times)
    {
        Project project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
                TempoMap = TempoMap.Constant(120, bars: 5),
                Sections = [new Section { Id = new SectionId(500), Name = "Verse", Start = Tick.Zero, End = Tick.FromBeats(8) }]
            }
        };
        project = LyricsCommands.SetText("ain't hard to-day tell", (w, _) => w.Split('-')).Apply(project);
        project = RhythmCommands.Subdivide(0, 0, 4).Apply(project);
        var aligner = new FakeVocalAligner(times);
        var platform = new FakePlatform(new InMemoryProjectStorage(project)) { VocalAligner = aligner };
        var viewModel = new MainViewModel(platform);
        await viewModel.Workspace.OpenStartupProjectAsync();
        return (viewModel, aligner);
    }

    [Fact]
    public async Task Aligning_rewrites_the_verse_rhythm_from_the_found_times_and_can_be_undone()
    {
        var (vm, aligner) = await OpenAsync(0.26, 0.76, 1.17, 1.5, 3.0);
        Syllable[] before = [.. vm.Workspace.Project!.Song.Lyrics.AllSyllables()];

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        // The aligner was asked for the verse's words, split as the song splits them, from just before bar 1.
        Assert.Equal([["ain't"], ["hard"], ["to", "day"], ["tell"]], aligner.Last!.Value.Words);
        Assert.Equal(-0.125, aligner.Last.Value.From, 3);
        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Syllable[] after = [.. vm.Workspace.Project.Song.Lyrics.AllSyllables()];
        Assert.Equal([0.26, 0.76, 1.17, 1.5, 3.0], after.Select(s => Math.Round(map.SecondsAt(s.SungOnset), 3)));
        Assert.Contains("Aligned 5 syllables of Verse to the mix", vm.Workspace.Status);

        vm.Workspace.Undo();
        Assert.Equal(before.Select(s => s.Onset), vm.Workspace.Project.Song.Lyrics.AllSyllables().Select(s => s.Onset));
    }

    [Fact]
    public async Task Syllables_the_aligner_missed_are_spread_between_their_neighbours()
    {
        var (vm, _) = await OpenAsync(0.5, null, null, 2.0, 3.0);

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        double[] sung = [.. vm.Workspace.Project.Song.Lyrics.AllSyllables().Select(s => map.SecondsAt(s.SungOnset))];
        Assert.Equal(1.0, sung[1], 3);
        Assert.Equal(1.5, sung[2], 3);
        Assert.Contains("2 had no match", vm.Workspace.Status);
    }
}
