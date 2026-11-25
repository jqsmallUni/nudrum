using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class TempoRemapTests
{
    // Two beat sections at 120 BPM (0.5 s a beat), 4/4: bars 1–2 from 10 s, bars 3–4 from 20 s.
    // A verse covers the second section, with one syllable on its third beat (21 s).
    private static Project TwoSections()
    {
        var map = new TempoMap
        {
            Sections = [BeatSection.FromBpm(10, 120, 4, 4, 2), BeatSection.FromBpm(20, 120, 4, 4, 2)]
        };
        var syllable = new Syllable { Id = new SyllableId(1), Text = "late", Onset = Tick.FromBeats(10), Duration = Tick.FromBeats(1) };
        var early = new Syllable { Id = new SyllableId(2), Text = "early", Onset = Tick.FromBeats(2), Duration = Tick.FromBeats(1) };
        return new Project
        {
            Meta = new ProjectMeta { NextId = 10 },
            Song = new Song
            {
                TempoMap = map,
                Sections = [new Section { Id = new SectionId(3), Name = "Verse 2", Start = Tick.FromBeats(8), End = Tick.FromBeats(16) }],
                Lyrics = new Lyrics
                {
                    Phrases =
                    [
                        new Phrase { Id = new PhraseId(4), Words = [new Word { Id = new WordId(5), Syllables = [early] }] },
                        new Phrase { Id = new PhraseId(6), Words = [new Word { Id = new WordId(7), Syllables = [syllable] }] }
                    ]
                },
                Drums = new Drums { Hits = [new DrumHit { Id = new DrumHitId(8), At = Tick.FromBeats(12) }] }
            }
        };
    }

    private static double Seconds(Project p, Tick tick) => p.Song.TempoMap.SecondsAt(tick);

    [Fact]
    public void Adding_bars_to_an_earlier_section_keeps_later_verses_at_their_times()
    {
        Project before = TwoSections();
        Project after = TempoMapCommands.UpdateSection(0, s => s with { Bars = 4 }).Apply(before);

        Section verse = after.Song.Sections[0];
        Assert.Equal(Tick.FromBeats(16), verse.Start);                        // now bar 5…
        Assert.Equal(20.0, Seconds(after, verse.Start), 9);                     // …but still 20 s
        Syllable late = after.Song.Lyrics.FindSyllable(new SyllableId(1))!;
        Assert.Equal(21.0, Seconds(after, late.Onset), 9);
        Assert.Equal(Tick.FromBeats(1), late.Duration);
        Assert.Equal(22.0, Seconds(after, after.Song.Drums.Hits[0].At), 9);
    }

    [Fact]
    public void Inserting_a_section_before_the_first_keeps_everything_at_its_time()
    {
        Project before = TwoSections();
        Project after = TempoMapCommands.InsertSectionBefore(0, bars: 4).Apply(before);

        Assert.Equal(3, after.Song.TempoMap.Sections.Length);
        Assert.Equal(2.0, after.Song.TempoMap.Sections[0].DownbeatSeconds, 9); // 4 bars of 2 s ending at 10 s
        Assert.Equal(20.0, Seconds(after, after.Song.Sections[0].Start), 9);
        Assert.Equal(11.0, Seconds(after, after.Song.Lyrics.FindSyllable(new SyllableId(2))!.Onset), 9);
        Assert.Equal(21.0, Seconds(after, after.Song.Lyrics.FindSyllable(new SyllableId(1))!.Onset), 9);
    }

    [Fact]
    public void Inserting_fits_as_many_bars_as_there_is_room_for()
    {
        Project before = TwoSections();
        // Only 10 s before the first downbeat: five 2 s bars.
        Project after = TempoMapCommands.InsertSectionBefore(0, bars: 8).Apply(before);
        Assert.Equal(5, after.Song.TempoMap.Sections[0].Bars);

        // Between the sections there are 6 s free: three bars.
        Project between = TempoMapCommands.InsertSectionBefore(1, bars: 8).Apply(before);
        Assert.Equal(3, between.Song.TempoMap.Sections[1].Bars);
        Assert.Equal(14.0, between.Song.TempoMap.Sections[1].DownbeatSeconds, 9);
    }

    [Fact]
    public void Adding_at_a_time_before_the_first_section_inserts_there()
    {
        Project before = TwoSections();
        Project after = TempoMapCommands.AddSectionAt(4.0).Apply(before);

        Assert.Equal(4.0, after.Song.TempoMap.Sections[0].DownbeatSeconds, 9);
        Assert.Equal(3, after.Song.TempoMap.Sections[0].Bars);                  // 6 s until 10 s
        Assert.Equal(21.0, Seconds(after, after.Song.Lyrics.FindSyllable(new SyllableId(1))!.Onset), 9);
        Assert.Same(before, TempoMapCommands.AddSectionAt(11.0).Apply(before)); // inside a section: nothing
    }

    [Fact]
    public void Retiming_a_section_keeps_its_own_lyrics_on_their_beats()
    {
        Project before = TwoSections();
        // Section 2 slows to 100 BPM: its syllable stays on the section's third beat, whatever time that now is.
        Project after = TempoMapCommands.UpdateSection(1, s => s with { BeatSeconds = 0.6 }).Apply(before);

        Syllable late = after.Song.Lyrics.FindSyllable(new SyllableId(1))!;
        Assert.Equal(Tick.FromBeats(10), late.Onset);
        Assert.Equal(21.2, Seconds(after, late.Onset), 9);
        Assert.Equal(11.0, Seconds(after, after.Song.Lyrics.FindSyllable(new SyllableId(2))!.Onset), 9);
    }

    [Fact]
    public void Deleting_an_earlier_section_keeps_later_verses_at_their_times()
    {
        Project before = TwoSections();
        Project after = TempoMapCommands.RemoveSection(0).Apply(before);

        Assert.Equal(Tick.Zero, after.Song.Sections[0].Start);                 // the verse is now bar 1
        Assert.Equal(21.0, Seconds(after, after.Song.Lyrics.FindSyllable(new SyllableId(1))!.Onset), 9);
    }

    [Fact]
    public void Undo_restores_the_previous_ticks()
    {
        var session = new ProjectSession(TwoSections());
        session.Execute(TempoMapCommands.InsertSectionBefore(0, 4));
        session.Undo();

        Assert.Equal(Tick.FromBeats(8), session.Current.Song.Sections[0].Start);
    }
}
