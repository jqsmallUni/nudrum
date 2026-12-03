using Wordrum.App.Platform;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Platform;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class AlignmentTests
{
    // 120 BPM (a beat is 0.5 s). Verse 1 is bars 1–2 (0–4 s), verse 2 bars 3–4 (4–8 s).
    private static Project Song(string lyrics, bool writeVerse1)
    {
        Project project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
                TempoMap = TempoMap.Constant(120, bars: 5),
                Sections =
                [
                    new Section { Id = new SectionId(500), Name = "Verse 1", Start = Tick.Zero, End = Tick.FromBeats(8) },
                    new Section { Id = new SectionId(501), Name = "Verse 2", Start = Tick.FromBeats(8), End = Tick.FromBeats(16) }
                ]
            }
        };
        project = LyricsCommands.SetText(lyrics, (w, _) => w.Split('-')).Apply(project);
        return writeVerse1 ? RhythmCommands.Subdivide(0, 0, 4).Apply(project) : project;
    }

    private static async Task<(MainViewModel ViewModel, FakeVocalAligner Aligner)> OpenAsync(Project project, params double?[] times)
    {
        var aligner = new FakeVocalAligner(times);
        var platform = new FakePlatform(new InMemoryProjectStorage(project)) { VocalAligner = aligner };
        var viewModel = new MainViewModel(platform);
        await viewModel.Workspace.OpenStartupProjectAsync();
        return (viewModel, aligner);
    }

    [Fact]
    public async Task A_written_verse_keeps_its_syllables_and_gets_the_found_times()
    {
        // Verse 1's first bar is split in four, so it holds five syllables: the whole first line.
        var (vm, aligner) = await OpenAsync(Song("ain't hard to-day tell\nnext line here", writeVerse1: true), 0.26, 0.76, 1.17, 1.5, 3.0);
        Syllable[] before = [.. vm.Workspace.Project!.Song.Lyrics.AllSyllables()];

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        // Asked for exactly its line, split as the song splits it.
        Assert.Equal([[["ain't"], ["hard"], ["to", "day"], ["tell"]]], aligner.Last!.Value.Lines);
        Assert.Equal([0], aligner.Last.Value.First);
        Assert.Equal([0], aligner.Last.Value.Last);
        Assert.Equal(-0.125, aligner.Last.Value.From, 3); // it starts the lyrics: a quarter beat before bar 1
        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Assert.Equal([0.26, 0.76, 1.17, 1.5, 3.0], vm.Workspace.Project.Song.Lyrics.AllSyllables().Take(5).Select(s => Math.Round(map.SecondsAt(s.SungOnset), 3)));
        Assert.Equal(["next", "line"], RhythmCommands.SyllablesIn(vm.Workspace.Project, Tick.FromBeats(8), Tick.FromBeats(16)).Select(s => s.Text));
        Assert.Contains("Aligned 5 syllables of Verse 1 to the mix", vm.Workspace.Status);

        vm.Workspace.Undo();
        Assert.Equal(before.Select(s => s.Onset), vm.Workspace.Project.Song.Lyrics.AllSyllables().Select(s => s.Onset));
    }

    [Fact]
    public async Task A_fresh_verse_takes_the_lines_the_aligner_chose()
    {
        // Verse 1 still has its starting rhythm (a note per bar), so it holds only "one" and "two".
        Project project = Song("one two\nthree four\nfive six\nseven eight", writeVerse1: false);
        var (vm, aligner) = await OpenAsync(project, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0);
        aligner.ChooseLast = lasts => lasts[2]; // the third line

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        Assert.Equal([0, 1, 2, 3], aligner.Last!.Value.Last); // every line it could end on
        Project after = vm.Workspace.Project!;
        Assert.Equal(["one", "two", "three", "four", "five", "six"], RhythmCommands.SyllablesIn(after, Tick.Zero, Tick.FromBeats(8)).Select(s => s.Text));
        Assert.Equal(["seven", "eight"], RhythmCommands.SyllablesIn(after, Tick.FromBeats(8), Tick.FromBeats(16)).Select(s => s.Text));
        Assert.Contains("It sings 3 lines, ending \"five six\"", vm.Workspace.Status);
        Assert.Contains("now holds 6 syllables instead of 2", vm.Workspace.Status);
    }

    [Fact]
    public async Task Lines_before_a_verse_are_offered_as_context_but_not_timed()
    {
        // Verse 1's five notes hold the first line (five syllables); verse 2 starts at "three". The playhead is in verse 2.
        Project project = Song("one-a two-b c\nthree four\nfive six", writeVerse1: true);
        var (vm, aligner) = await OpenAsync(project, 4.2, 4.4, 4.6, 4.8);
        vm.Workspace.Transport.Seek(4.5);
        aligner.ChooseLast = lasts => lasts[^1];

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        var asked = aligner.Last!.Value;
        Assert.Equal("one", asked.Lines[0][0][0]); // the line before, as context
        Assert.Equal([0, 1], asked.First);           // it may start a line early, to explain vocals before the verse
        Assert.Equal(3.0, asked.From, 3);            // with a line before it: two beats before bar 3 (4 s)
        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        Assert.Equal([4.2, 4.4, 4.6, 4.8], RhythmCommands.SyllablesIn(vm.Workspace.Project, Tick.FromBeats(8), Tick.FromBeats(16))
            .Select(s => Math.Round(map.SecondsAt(s.SungOnset), 3)));
    }

    [Fact]
    public async Task Syllables_the_aligner_missed_are_spread_between_their_neighbours()
    {
        var (vm, _) = await OpenAsync(Song("ain't hard to-day tell", writeVerse1: true), 0.5, null, null, 2.0, 3.0);

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        double[] sung = [.. vm.Workspace.Project.Song.Lyrics.AllSyllables().Select(s => map.SecondsAt(s.SungOnset))];
        Assert.Equal(1.0, sung[1], 3);
        Assert.Equal(1.5, sung[2], 3);
        Assert.Contains("2 had no match", vm.Workspace.Status);
    }

    [Fact]
    public void A_mid_line_verse_start_cuts_the_line_there()
    {
        // Verse 1 holds three syllables ("one", "two" and "three"); verse 2 starts mid-line at "four".
        Project project = Song("one two three four\nfive six", writeVerse1: false);
        project = RhythmCommands.Subdivide(0, 0, 2).Apply(project); // bar 1 → two notes; bar 2 stays one: three notes

        VerseAlignmentPlan plan = VerseAlignmentPlan.Build(project, project.Song.Sections[1])!;

        Assert.Equal("four", plan.Lines[plan.VerseFirstLine][0][0]);
        Assert.Equal("one", plan.Lines[plan.VerseFirstLine - 1][0][0]); // the start of the line, as context
    }

    [Fact]
    public async Task Alignment_gets_a_cache_keyed_by_the_audio_it_reads()
    {
        Project project = Song("ain't hard to-day tell\nnext line here", writeVerse1: true);
        project = project with { Song = project.Song with { Audio = project.Song.Audio! with { ContentHash = "mixhash" } } };
        var (vm, aligner) = await OpenAsync(project, 0.26, 0.76, 1.17, 1.5, 3.0);

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        Assert.Equal("mixhash", aligner.Cache!.ContentHash); // no vocal stem: the mix
        Assert.IsType<MemoryCacheStore>(aligner.Cache.Store); // this test project has no cache folder
        Assert.Same(vm.Workspace.Cache, aligner.Cache.Store);
    }

    [Fact]
    public async Task Syllables_the_user_fixed_are_anchors_and_stay_exactly_where_they_were()
    {
        // Verse 1's first bar in four notes: "ain't hard to-day" then "tell" fills bar 2. The user fixed "hard" 20 ticks late.
        Project project = Song("ain't hard to-day tell\nnext line here", writeVerse1: true);
        project = RhythmCommands.NudgeSlide(1, 1, new Tick(20)).Apply(project);
        RhythmNote mine = project.Song.Rhythm[1];
        var (vm, aligner) = await OpenAsync(project, 0.26, 0.9, 1.17, 1.5, 3.0);

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        TempoMap map = vm.Workspace.Project!.Song.TempoMap;
        AlignmentAnchor anchor = Assert.Single(aligner.Anchors!);
        Assert.Equal((0, 1), (anchor.Line, anchor.Syllable)); // "hard": line 0, its second syllable
        Assert.Equal(map.SecondsAt(mine.Start + mine.Slide), anchor.Seconds, 6);
        RhythmNote[] sung = [.. vm.Workspace.Project.Song.Rhythm.Where(n => !n.IsRest)];
        Assert.Equal(mine with { Length = sung[1].Length }, sung[1]);
        Assert.True(sung[1].IsFixed);
        Assert.Equal(0.26, map.SecondsAt(sung[0].Start + sung[0].Slide), 3); // the others take the aligner's times
        Assert.Contains("Kept the 1 syllable you fixed", vm.Workspace.Status);
    }

    [Fact]
    public async Task Doubtful_syllables_are_marked_and_N_steps_through_them()
    {
        var (vm, aligner) = await OpenAsync(Song("ain't hard to-day tell\nnext line here", writeVerse1: true), 0.26, 0.76, 1.17, 1.5, 3.0);
        aligner.Doubtful = [false, true, false, false, true];

        await vm.Workspace.AlignVerseCommand.ExecuteAsync(null);

        Assert.Contains("2 look doubtful", vm.Workspace.Status);
        var cells = vm.Syllables.Cells;
        int[] doubtful = [.. cells.Where(c => c.Note.IsDoubtful).Select(c => c.Index)];
        Assert.Equal(["hard", "tell"], doubtful.Select(i => cells[i].Syllable!.Text));

        vm.Syllables.SelectDoubtful(1);
        Assert.Equal(doubtful[0], vm.Syllables.Selection!.Value.First);
        vm.Syllables.SelectDoubtful(1);
        Assert.Equal(doubtful[1], vm.Syllables.Selection!.Value.First);
        vm.Syllables.SelectDoubtful(1); // wraps around
        Assert.Equal(doubtful[0], vm.Syllables.Selection!.Value.First);
    }
}
