using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class AlignVerseTests
{
    // 120 BPM (a beat is 0.5 s). Verse 1 is bars 1–2 (0–4 s), verse 2 bars 3–4 (4–8 s).
    private static Project Song(string text)
    {
        var project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                TempoMap = TempoMap.Constant(120, 0, 8),
                Sections =
                [
                    new Section { Id = new SectionId(500), Name = "Verse 1", Start = Tick.Zero, End = Tick.FromBeats(8) },
                    new Section { Id = new SectionId(501), Name = "Verse 2", Start = Tick.FromBeats(8), End = Tick.FromBeats(16) }
                ]
            }
        };
        project = LyricsCommands.SetText(text, (word, _) => [word]).Apply(project);
        // Verse 1 holds four syllables: split its first bar into four notes (its second bar stays one note).
        return RhythmCommands.Subdivide(0, 0, 4).Apply(project);
    }

    [Fact]
    public void Syllables_in_a_verse_are_the_ones_poured_into_its_notes()
    {
        Project project = Song("a b c d e f g");

        Assert.Equal(["a", "b", "c", "d", "e"], RhythmCommands.SyllablesIn(project, Tick.Zero, Tick.FromBeats(8)).Select(s => s.Text));
        Assert.Equal(["f", "g"], RhythmCommands.SyllablesIn(project, Tick.FromBeats(8), Tick.FromBeats(16)).Select(s => s.Text));
    }

    [Fact]
    public void Aligned_syllables_start_on_the_nearest_grid_point_and_slide_to_the_exact_time()
    {
        Project project = Song("a b c d e f g");

        // 0.26 s is 0.52 beats: nearest grid point is the eighth (0.5 beat), sliding 0.02 beat (19 ticks) late.
        // 1.17 s = 2.34 beats: nearest is 2⅓ (a triplet). 3.0 s = 6 beats exactly.
        Project aligned = RhythmCommands.AlignVerse(Tick.Zero, Tick.FromBeats(8), [0.26, 0.76, 1.17, null, 3.0]).Apply(project);

        Syllable[] s = [.. aligned.Song.Lyrics.AllSyllables()];
        Assert.Equal(Tick.FromBeats(0.5), s[0].Onset);
        Assert.Equal(0.26, aligned.Song.TempoMap.SecondsAt(s[0].SungOnset), 3);
        Assert.Equal(new Tick(2240), s[2].Onset);
        Assert.Equal(1.17, aligned.Song.TempoMap.SecondsAt(s[2].SungOnset), 3);
        Assert.Equal(2.085, aligned.Song.TempoMap.SecondsAt(s[3].SungOnset), 2); // missing: halfway between its neighbours
        Assert.Equal(Tick.FromBeats(6), s[4].Onset);
        Assert.Equal(Tick.Zero, s[4].Slide);

        // Verse 2's syllables haven't moved.
        Assert.Equal(["f", "g"], RhythmCommands.SyllablesIn(aligned, Tick.FromBeats(8), Tick.FromBeats(16)).Select(x => x.Text));
        Assert.Equal(Tick.FromBeats(8), s[5].Onset);
    }

    [Fact]
    public void Notes_last_until_the_next_at_most_a_beat_and_longer_gaps_are_rests()
    {
        Project project = Song("a b c d e f g");

        Project aligned = RhythmCommands.AlignVerse(Tick.Zero, Tick.FromBeats(8), [0.5, 0.75, 1.0, 1.25, 3.0]).Apply(project);

        RhythmNote[] verse = [.. aligned.Song.Rhythm.Where(n => n.Start < Tick.FromBeats(8))];
        Assert.True(verse[0].IsRest);                                  // 0–1 beat: nothing sung yet
        Assert.Equal(Tick.FromBeats(1), verse[1].Start);
        Assert.Equal(Tick.FromBeats(0.5), verse[1].Length);            // until the next syllable
        Assert.Equal(Tick.FromBeats(1), verse[4].Length);              // 2.5 → 6 beats: one beat sung…
        Assert.True(verse[5].IsRest);                                  // …then a rest
        Assert.Equal(5, verse.Count(n => !n.IsRest));
        Assert.Equal(Tick.FromBeats(8), verse[^1].End);
    }

    [Fact]
    public void More_times_than_syllables_make_the_verse_take_more_and_later_verses_move_along()
    {
        Project project = Song("a b c d e f g");

        Project aligned = RhythmCommands.AlignVerse(Tick.Zero, Tick.FromBeats(8), [0.5, 1.0, 1.5, 2.0, 2.5, 3.0]).Apply(project);

        Assert.Equal(["a", "b", "c", "d", "e", "f"], RhythmCommands.SyllablesIn(aligned, Tick.Zero, Tick.FromBeats(8)).Select(s => s.Text));
        Assert.Equal(["g"], RhythmCommands.SyllablesIn(aligned, Tick.FromBeats(8), Tick.FromBeats(16)).Select(s => s.Text));
    }

    [Fact]
    public void No_times_change_nothing()
    {
        Project project = Song("a b c d e f g");

        Assert.Same(project, RhythmCommands.AlignVerse(Tick.Zero, Tick.FromBeats(8), []).Apply(project));
    }
}
