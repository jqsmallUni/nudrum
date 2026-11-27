using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class LyricsAndRhythmTests
{
    // Stand-in for the dictionary: splits a few known words, everything else stays whole.
    private static IReadOnlyList<string> Split(string word, IReadOnlyDictionary<string, WordListEntry> list) => word.ToLowerInvariant() switch
    {
        "opportunity" => ["op", "por", "tu", "ni", "ty"],
        "fire" => ["fi", "re"],
        "preparation" => ["pre", "pa", "ra", "tion"],
        _ => [word]
    };

    private static Project WithText(string text, Project? start = null) =>
        LyricsCommands.SetText(text, Split).Apply(start ?? Project.CreateNew("Song"));

    [Fact]
    public void Text_becomes_lines_words_and_syllables()
    {
        Project project = WithText("When opportunity meets preparation,\nI'm on fire");

        Lyrics lyrics = project.Song.Lyrics;
        Assert.Equal(2, lyrics.Phrases.Length);
        Assert.Equal(["When", "opportunity", "meets", "preparation"], lyrics.Phrases[0].Words.Select(w => w.Text));
        Assert.Equal(5, lyrics.Phrases[0].Words[1].Syllables.Length);
        Assert.Equal(",", lyrics.Phrases[0].Words[3].Punctuation);
        Assert.Equal("When op-por-tu-ni-ty meets pre-pa-ra-tion,\nI'm on fi-re", LyricsText.Format(lyrics));
        Assert.All(lyrics.AllSyllables(), s => Assert.False(s.IsPlaced)); // no rhythm yet
    }

    [Fact]
    public void Editing_keeps_the_ids_of_words_that_are_still_there()
    {
        Project before = WithText("Back on the block");
        SyllableId block = before.Song.Lyrics.Phrases[0].Words[3].Syllables[0].Id;

        Project after = WithText("Back up on the block again", before);

        Assert.Equal(block, after.Song.Lyrics.Phrases[0].Words[4].Syllables[0].Id);
        Assert.Equal(6, after.Song.Lyrics.AllWords().Count());
        Assert.Equal(after.Song.Lyrics.AllSyllables().Count(), after.Song.Lyrics.AllSyllables().Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void Changing_a_words_split_is_remembered_and_applied_everywhere()
    {
        Project before = WithText("fire and fire");
        Assert.Equal("fi-re and fi-re", LyricsText.Format(before.Song.Lyrics));

        Project after = WithText("fire and fi-re", before); // the first "fire" typed as one syllable

        Assert.Equal("fire", after.Song.WordList["fire"].Split);
        Assert.Equal("fire and fire", LyricsText.Format(after.Song.Lyrics));
        Project more = WithText("fire and fire, Fire", after); // and new occurrences follow it
        Assert.Equal("fire and fire, Fire", LyricsText.Format(more.Song.Lyrics));
    }

    [Fact]
    public void Removed_syllables_leave_their_rhyme_groups()
    {
        Project project = WithText("block clock");
        var ids = project.Song.Lyrics.AllSyllables().Select(s => s.Id).ToList();
        project = project with
        {
            Song = project.Song with { Rhymes = [new RhymeGroup { Id = new RhymeGroupId(99), Members = [new RhymeMember(ids[0]), new RhymeMember(ids[1])] }] }
        };

        Project after = WithText("block", project);

        Assert.Single(Assert.Single(after.Song.Rhymes).Members);
    }

    // ---------- Rhythm ----------

    /// <summary>A song with a verse of <paramref name="bars"/> bars (120 BPM, 4/4) and these lyrics.</summary>
    private static Project Bars(string text, int bars)
    {
        var project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                TempoMap = TempoMap.Constant(120, 0, 8),
                Sections = [new Section { Id = new SectionId(500), Name = "Verse", Start = Tick.Zero, End = Tick.FromBeats(bars * 4) }]
            }
        };
        return WithText(text, project);
    }

    [Fact]
    public void Each_bar_of_a_verse_starts_as_one_sung_note_and_the_syllables_pour_in()
    {
        Project project = Bars("one two three", 2);

        Assert.Equal(2, RhythmCommands.Effective(project).Length);
        Assert.Equal(2, project.Song.Rhythm.Length);            // stored once the lyrics were poured into it
        Syllable[] s = [.. project.Song.Lyrics.AllSyllables()];
        Assert.Equal(Tick.Zero, s[0].Onset);
        Assert.Equal(Tick.FromBeats(4), s[1].Onset);
        Assert.False(s[2].IsPlaced); // no third note yet
    }

    [Fact]
    public void Dragging_a_note_edge_moves_the_neighbour_that_touches_it()
    {
        Project project = RhythmCommands.Subdivide(0, 0, 4).Apply(Bars("one two three four", 1));   // a note per beat
        Syllable two() => project.Song.Lyrics.AllSyllables().ElementAt(1);
        Syllable one() => project.Song.Lyrics.AllSyllables().ElementAt(0);
        Assert.Equal(1, RhythmCommands.NoteOf(project, two().Id));

        project = RhythmCommands.MoveNoteEdge(1, start: true, Tick.FromBeats(0.5)).Apply(project);
        Assert.Equal(Tick.FromBeats(0.5), two().Onset);
        Assert.Equal(Tick.FromBeats(1.5), two().Duration);
        Assert.Equal(Tick.FromBeats(0.5), one().Duration);           // the note before got shorter

        project = RhythmCommands.MoveNoteEdge(1, start: false, Tick.FromBeats(2.75)).Apply(project);
        Assert.Equal(Tick.FromBeats(2.75), two().End);
        Assert.Equal(Tick.FromBeats(2.75), project.Song.Lyrics.AllSyllables().ElementAt(2).Onset);

        project = RhythmCommands.MoveNoteEdge(1, start: true, Tick.FromBeats(-3)).Apply(project);   // can't swallow the note before
        Assert.Equal(RhythmCommands.MinimumLength, one().Duration);
    }

    [Fact]
    public void Subdividing_splits_evenly_and_the_syllables_follow()
    {
        Project project = Bars("one two three four", 1);

        project = RhythmCommands.Subdivide(0, 0, 3).Apply(project);   // a bar into triplet half-notes

        Assert.Equal([0L, 1280, 2560], project.Song.Rhythm.Select(n => n.Start.Value));
        Syllable[] s = [.. project.Song.Lyrics.AllSyllables()];
        Assert.Equal(new Tick(1280), s[1].Onset);
        Assert.Equal(new Tick(1280), s[1].Duration);
        Assert.False(s[3].IsPlaced);

        project = RhythmCommands.Subdivide(1, 2, 1).Apply(project);   // merge the last two back
        Assert.Equal(2, project.Song.Rhythm.Length);
        Assert.Equal(new Tick(2560), project.Song.Rhythm[1].Length);
    }

    [Fact]
    public void Rests_are_skipped_when_pouring()
    {
        Project project = RhythmCommands.Subdivide(0, 0, 4).Apply(Bars("a b c", 1));

        project = RhythmCommands.ToggleRest(1, 1).Apply(project);

        Syllable[] s = [.. project.Song.Lyrics.AllSyllables()];
        Assert.Equal([0L, 1920, 2880], s.Select(x => x.Onset.Value));
        Assert.True(project.Song.Rhythm[1].IsRest);
        Assert.False(RhythmCommands.ToggleRest(1, 1).Apply(project).Song.Rhythm[1].IsRest); // and back
    }

    [Fact]
    public void Slide_tools_nudge_interpolate_copy_and_reset()
    {
        Project project = RhythmCommands.Subdivide(0, 0, 4).Apply(Bars("a b c d", 1));

        project = RhythmCommands.NudgeSlide(0, 0, new Tick(-40)).Apply(project);
        project = RhythmCommands.SetSlide(3, 3, new Tick(80)).Apply(project);
        project = RhythmCommands.InterpolateSlide(0, 3).Apply(project);
        Assert.Equal([-40L, 0, 40, 80], project.Song.Rhythm.Select(n => n.Slide.Value));

        Syllable b = project.Song.Lyrics.AllSyllables().ElementAt(3);
        Assert.Equal(new Tick(80), b.Slide);
        Assert.Equal(new Tick(2880 + 80), b.SungOnset);

        project = RhythmCommands.CopySlideFromPrevious(2, 3).Apply(project);
        Assert.Equal([-40L, 0, 0, 0], project.Song.Rhythm.Select(n => n.Slide.Value));
        Assert.All(RhythmCommands.SetSlide(0, 3, Tick.Zero).Apply(project).Song.Rhythm, n => Assert.Equal(Tick.Zero, n.Slide));
    }

    [Fact]
    public void A_rhythm_is_built_from_existing_timing_before_the_first_edit()
    {
        var lyrics = new Lyrics
        {
            Phrases = [new Phrase { Id = new PhraseId(1), Words =
            [
                new Word { Id = new WordId(2), Syllables = [new Syllable { Id = new SyllableId(3), Text = "a", Onset = Tick.Zero, Duration = Tick.FromBeats(1) }] },
                new Word { Id = new WordId(4), Syllables = [new Syllable { Id = new SyllableId(5), Text = "b", Onset = Tick.FromBeats(2), Duration = Tick.FromBeats(1) }] }
            ] }]
        };

        ImmutableArray<RhythmNote> rhythm = RhythmCommands.FromSyllables(lyrics);

        Assert.Equal([false, true, false], rhythm.Select(n => n.IsRest));
        Assert.Equal(Tick.FromBeats(1), rhythm[1].Start);
    }

    [Fact]
    public void A_verse_added_later_gets_default_bars_and_the_lyrics_flow_into_them()
    {
        Project project = Bars("a b c", 1);                      // one bar: "a" placed, "b" and "c" waiting
        Assert.False(project.Song.Lyrics.AllSyllables().Last().IsPlaced);

        project = ProjectCommands.AddSection("Verse 2", Tick.FromBeats(8), Tick.FromBeats(16)).Apply(project);

        Syllable[] s = [.. project.Song.Lyrics.AllSyllables()];
        Assert.Equal(Tick.FromBeats(8), s[1].Onset);
        Assert.Equal(Tick.FromBeats(12), s[2].Onset);
    }

    [Fact]
    public void Default_bars_for_timing_without_a_rhythm_are_rests()
    {
        Project timed = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                TempoMap = TempoMap.Constant(120, 0, 8),
                Sections = [new Section { Id = new SectionId(500), Start = Tick.Zero, End = Tick.FromBeats(12) }],
                Lyrics = new Lyrics { Phrases = [new Phrase { Id = new PhraseId(1), Words = [new Word { Id = new WordId(2),
                    Syllables = [new Syllable { Id = new SyllableId(3), Text = "a", Onset = Tick.FromBeats(5), Duration = Tick.FromBeats(1) }] }] }] }
            }
        };

        var rhythm = RhythmCommands.Effective(timed);

        Assert.Equal([true, false, true], rhythm.Select(n => n.IsRest)); // bar 1 rest, the syllable, bar 3 rest
        Assert.Equal(Tick.FromBeats(5), RhythmCommands.Pour(timed).Song.Lyrics.AllSyllables().Single().Onset);
    }

    [Fact]
    public void Tempo_edits_move_the_rhythm_with_the_verses()
    {
        Project project = RhythmCommands.NudgeSlide(0, 0, new Tick(1)).Apply(Bars("a b", 2)); // an edit stores the rhythm
        project = project with { Song = project.Song with { TempoMap = new TempoMap { Sections = [BeatSection.FromBpm(0, 120, 4, 4, 4), BeatSection.FromBpm(10, 120, 4, 4, 2)] } } };

        Project after = TempoMapCommands.InsertSectionBefore(0, 2).Apply(project with
        {
            Song = project.Song with { TempoMap = project.Song.TempoMap with { Sections = project.Song.TempoMap.Sections.SetItem(0, BeatSection.FromBpm(4, 120, 4, 4, 4)) } }
        });

        Assert.Equal(4.0, after.Song.TempoMap.SecondsAt(after.Song.Rhythm[0].Start), 9);
    }
}
