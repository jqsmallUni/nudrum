using Wordrum.App.Stages.Syllables;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class SyllablesTests
{
    private static async Task<(MainViewModel ViewModel, FakePlatform Platform)> OpenAsync(Project project)
    {
        var platform = new FakePlatform(new InMemoryProjectStorage(project));
        var vm = new MainViewModel(platform);
        await vm.Workspace.OpenStartupProjectAsync();
        return (vm, platform);
    }

    // 120 BPM from 0.5 s, 4 bars, with one 2-bar verse.
    private static Project NewSong() => Project.CreateNew("Song") with
    {
        Song = new Song
        {
            Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
            TempoMap = TempoMap.Constant(120, downbeatSeconds: 0.5, bars: 4),
            Sections = [new Section { Id = new SectionId(900), Name = "Verse", Start = Tick.Zero, End = Tick.FromBeats(8) }]
        }
    };

    [Fact]
    public async Task Typed_lyrics_are_split_by_the_dictionary_and_poured_into_bars()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;

        s.LyricsText = "When opportunity knocks";   // as the text box does when it loses focus

        Assert.Equal("When op-por-tu-ni-ty knocks", s.LyricsText);
        Assert.Equal(7, vm.Workspace.Project!.Song.Lyrics.AllSyllables().Count());
        Assert.Contains("5 syllables have no note yet", s.UnplacedText); // the verse's 2 bars start as one note each

        Assert.Equal(2, s.Cells.Count);                         // one note per bar of the verse
        Assert.Equal("When", s.Cells[0].Syllable!.Text);

        s.Select(0, extend: false);
        s.Split(4);                                             // bar 1 into quarters
        s.Select(4, extend: false);
        s.Split(3);                                             // bar 2 into triplets
        Assert.Equal(7, s.Cells.Count);
        Assert.False(s.HasUnplaced);
        Assert.Equal("knocks", s.Cells[6].Syllable!.Text);
        Assert.Equal(Tick.FromBeats(4 + 8 / 3.0), vm.Workspace.Project!.Song.Lyrics.AllSyllables().Last().Onset);
    }

    [Fact]
    public async Task The_stressed_button_toggles_the_selected_syllables_stress()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "When opportunity knocks";
        s.Select(0, extend: false);
        s.Split(4);
        s.Select(4, extend: false);
        s.Split(3);

        // "op-por-tu-ni-ty": the dictionary stresses "tu" (and lightly "op"); "por" and "ni" are unstressed.
        Assert.True(s.Cells[3].Stressed);                       // tu
        Assert.False(s.Cells[2].Stressed);                      // por
        s.Select(2, extend: false);
        Assert.False(s.SelectionStressed);

        s.ToggleSelectionStressCommand.Execute(null);           // por: stressed now, as its own correction
        Assert.True(s.Cells[2].Stressed);
        Assert.True(s.SelectionStressed);
        Assert.Equal(1, vm.Workspace.Project!.Song.Lyrics.AllSyllables().ElementAt(2).SoundOverride?.Stress);

        s.Select(2, extend: false);
        s.Select(3, extend: true);                              // por and tu, both stressed: the button unstresses both
        s.ToggleSelectionStressCommand.Execute(null);
        Assert.False(s.Cells[2].Stressed);
        Assert.False(s.Cells[3].Stressed);
        Assert.Null(vm.Workspace.Project!.Song.Lyrics.AllSyllables().ElementAt(2).SoundOverride);   // back to the dictionary, no correction left

        vm.Workspace.Undo();
        Assert.True(s.Cells[3].Stressed);
    }

    [Fact]
    public async Task Nudging_converts_milliseconds_at_the_tempo_and_shows_in_the_display()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "one two";

        s.Select(1, extend: false);
        s.Nudge(10);                                            // 10 ms at 120 BPM ≈ 19 ticks
        s.Nudge(10);

        RhythmNote note = vm.Workspace.Project!.Song.Rhythm[1];
        Assert.Equal(new Tick(38), note.Slide);
        Assert.Contains("+20 ms", s.SlideText);
        await vm.Display.Idle;
        Assert.Equal(0.5 + 2.0 + 38 / 960.0 * 0.5, vm.Display.Scene.Timing[1].Onset, 6); // lit at the sung time
    }

    [Fact]
    public async Task Unknown_words_are_flagged_and_a_word_fix_applies_everywhere()
    {
        var (vm, platform) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "skrrtington and skrrtington";
        s.Select(0, extend: false);
        s.Split(8);

        FlaggedWord flagged = Assert.Single(s.Flagged);
        Assert.Contains("isn't in the dictionary", flagged.Problem);

        s.ShowFlagged(flagged);
        Assert.True(s.Draft[0].IsSelected);
        s.SetSound(0, SoundPart.Nucleus, 0, "ER");              // pick "ɝ  bird" from the first vowel's list
        s.AlsoShared = true;
        s.ApplyEverywhereCommand.Execute(null);

        Project project = vm.Workspace.Project!;
        Assert.True(project.Song.WordList.ContainsKey("skrrtington"));
        Assert.True(platform.SharedWordList.Entries.ContainsKey("skrrtington"));
        Assert.Empty(s.Flagged);                                // a listed word isn't a guess any more
        Syllable second = project.Song.Lyrics.Phrases[0].Words[2].Syllables[0];
        Assert.Equal("ER", s.SoundOf(second)!.Nucleus);
    }

    [Fact]
    public async Task A_single_syllable_can_be_bent_without_changing_the_word()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "block block";

        s.Select(1, extend: false);
        Assert.False(s.ApplyHereCommand.CanExecute(null));       // nothing edited yet
        s.SetSound(0, SoundPart.Nucleus, 0, "AE");              // "æ  cat"
        s.ApplyHereCommand.Execute(null);

        Syllable[] all = [.. vm.Workspace.Project!.Song.Lyrics.AllSyllables()];
        Assert.Equal("AE", s.SoundOf(all[1])!.Nucleus);
        Assert.Equal("AA", s.SoundOf(all[0])!.Nucleus);
    }

    [Fact]
    public async Task An_opened_verse_shows_its_rhythm_with_rests_and_slide()
    {
        const string verse = """
            {
              "timing": [1.0, 3.0, 4],
              "syllables": [["Back", "on"]],
              "notes": [
                ["Back", 0, 1, 1, 2, false, "white", 25, []],
                ["",     1, 2, 1, 2, false, "white", 0, []],
                ["on",   1, 1, 3, 1, false, "white", -10, []]
              ]
            }
            """;
        var platform = new FakePlatform(new InMemoryVerseStorage(verse));
        var vm = new MainViewModel(platform);
        await vm.Workspace.OpenStartupProjectAsync();

        SyllablesViewModel s = vm.Syllables;
        Assert.Equal(3, s.Cells.Count);
        Assert.True(s.Cells[1].Note.IsRest);
        Assert.Equal("on", s.Cells[2].Syllable!.Text);
        s.Select(0, extend: false);
        Assert.Contains("+25 ms", s.SlideText);                 // 25 ms survives the round trip through beats
    }

    [Fact]
    public async Task A_projects_stems_load_and_their_offset_can_be_tuned()
    {
        Project song = NewSong();
        song = song with
        {
            Song = song.Song with
            {
                Audio = song.Song.Audio! with { Stems = new Stems { Vocals = new StemFile("audio/song.wav", "hash", 0.012) } }
            }
        };
        var (vm, _) = await OpenAsync(song);

        Wordrum.App.Workspace.LoadedStem vocals = vm.Workspace.Stem(StemKind.Vocals)!;
        Assert.Equal(0.012, vocals.OffsetSeconds, 9);
        Assert.Null(vm.Workspace.Stem(StemKind.Drums));
        Assert.Equal(12m, vm.ProjectStage.VocalsOffsetMs);

        vm.ProjectStage.VocalsOffsetMs = 30;

        Assert.Equal(0.030, vm.Workspace.Stem(StemKind.Vocals)!.OffsetSeconds, 9);
        vm.Workspace.Undo();
        Assert.Equal(0.012, vm.Workspace.Stem(StemKind.Vocals)!.OffsetSeconds, 9);
    }

    [Fact]
    public async Task Verse_buttons_seek_to_each_verse_and_select_its_first_note()
    {
        Project song = NewSong();
        song = song with
        {
            Song = song.Song with
            {
                Sections = [.. song.Song.Sections, new Section { Id = new SectionId(901), Name = "Hook", Start = Tick.FromBeats(8), End = Tick.FromBeats(16) }]
            }
        };
        var (vm, platform) = await OpenAsync(song);
        SyllablesViewModel s = vm.Syllables;
        int scrolledTo = 0;
        s.ScrollToBarRequested += (_, bar) => scrolledTo = bar;

        Assert.Equal(["Verse", "Hook"], s.Verses.Select(v => v.Name));
        Assert.Equal(4, s.Cells.Count);                         // two bars each, one note per bar

        s.GoToVerseCommand.Execute(s.Verses[1]);

        Assert.Equal(0.5 + 8 * 0.5, platform.Output.PositionSeconds, 9); // bar 3 at 120 BPM from 0.5 s
        Assert.Equal((2, 2), s.Selection);
        Assert.Equal(3, scrolledTo);
    }

    [Fact]
    public async Task Play_starts_from_the_selected_note_on_the_syllables_page()
    {
        var (vm, platform) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "one two";
        vm.CurrentPage = Wordrum.App.Shell.AppPage.Syllables;

        s.Select(1, extend: false);                              // bar 2: 0.5 s + 4 beats × 0.5 s
        vm.Workspace.Transport.TogglePlay();
        Assert.Equal(2.5, platform.Output.PositionSeconds, 9);

        vm.Workspace.Transport.TogglePlay();                     // pause
        platform.Output.PositionSeconds = 3.1;
        vm.CurrentPage = Wordrum.App.Shell.AppPage.BeatMap;      // other pages resume where they were
        vm.Workspace.Transport.TogglePlay();
        Assert.Equal(3.1, platform.Output.PositionSeconds, 9);
    }

    [Fact]
    public async Task Sounds_can_be_added_removed_and_restressed_as_a_draft()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "opportunity";
        s.Select(0, extend: false);
        Assert.Equal(5, s.Draft.Count);
        int stressed = s.Draft.ToList().FindIndex(d => d.Stress == 1);

        s.AddSound(0, SoundPart.Onset, "HH");                    // "hop…"
        s.RemoveSound(0, SoundPart.Coda, 0);
        s.ToggleStress(1);                                       // "por" was unstressed
        Assert.True(s.DraftEdited);
        Assert.Equal(1, s.Draft[1].Stress);
        Assert.Equal(1, s.Draft[stressed].Stress);                // several syllables can be stressed

        s.ApplyHereCommand.Execute(null);
        Syllable first = vm.Workspace.Project!.Song.Lyrics.AllSyllables().First();
        Assert.Equal(["HH"], first.SoundOverride!.Onset!);
        Assert.Equal(1, vm.Workspace.Project!.Song.Lyrics.AllSyllables().ElementAt(1).SoundOverride!.Stress);

        s.ResetSoundCommand.Execute(null);
        Assert.Null(vm.Workspace.Project!.Song.Lyrics.AllSyllables().First().SoundOverride);
    }

    [Fact]
    public async Task Schwas_can_be_picked_and_a_vowel_removed_then_kept_in_the_word_list()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "button";                                  // B AH1 . T AH0 N
        s.Select(0, extend: false);
        Assert.Equal(2, s.Draft.Count);

        s.SetVowel(1, "AH", unstressedForm: false);              // ʌ on an unstressed syllable: lightly stressed
        Assert.Equal(2, s.Draft[1].Stress);
        s.SetVowel(1, "AH", unstressedForm: true);               // ə: unstressed
        Assert.Equal(0, s.Draft[1].Stress);

        s.RemoveSound(1, SoundPart.Nucleus, 0);                  // "-tn" sung with no vowel
        Assert.Equal("", s.Draft[1].Nucleus);
        s.ApplyEverywhereCommand.Execute(null);

        Assert.Equal("B AH1 . T N", vm.Workspace.Project!.Song.WordList["button"].Pronunciation);
        s.Select(0, extend: false);
        Assert.Equal("", s.Draft[1].Nucleus);                    // read back from the word list
        Assert.Equal(["T", "N"], s.Draft[1].Onset);
    }

    [Fact]
    public async Task Ctrl_A_selects_every_note_and_Delete_clears_them_to_a_rest_per_bar()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "one two three four five six";
        s.Select(0, extend: false);
        s.Split(4);
        Assert.Equal(5, s.Cells.Count);

        s.SelectAll();
        Assert.Equal((0, 4), s.Selection);
        s.ResetSelection();

        Assert.Equal(2, s.Cells.Count);                         // one rest per bar, no syllables in them
        Assert.Equal((0, 1), s.Selection);
        Assert.All(s.Cells, c => Assert.True(c.Note.IsRest && c.Syllable is null));
        Assert.Equal(Tick.FromBeats(4), s.Cells[0].Note.Length);
        vm.Workspace.Undo();
        Assert.Equal(5, s.Cells.Count);
    }

    [Fact]
    public async Task Copied_notes_paste_at_the_selection()
    {
        var (vm, _) = await OpenAsync(NewSong());
        SyllablesViewModel s = vm.Syllables;
        s.LyricsText = "one two three four five six nine eight";
        s.Select(0, extend: false);
        s.Split(4);                                             // bar 1 in quarters; bar 2 one note

        s.Select(0, extend: false);
        s.Select(3, extend: true);
        s.CopySelection();
        s.Select(4, extend: false);                             // bar 2
        s.PasteAtSelection();

        Assert.Equal(8, s.Cells.Count);
        Assert.All(s.Cells, c => Assert.Equal(Tick.FromBeats(1), c.Note.Length));
        Assert.Equal((4, 7), s.Selection);
        Assert.Equal("eight", s.Cells[7].Syllable!.Text);
    }
}
