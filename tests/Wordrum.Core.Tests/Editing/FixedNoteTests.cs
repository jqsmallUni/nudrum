using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

/// <summary>Notes whose timing the user set by hand are fixed, and aligning again keeps them.</summary>
public class FixedNoteTests
{
    private static Tick B(double beats) => Tick.FromBeats(beats);

    // 4/4 at 120 BPM (a beat is 0.5 s); one verse of two bars, in quarter notes.
    private static Project Song(params RhythmNote[] rhythm) => Project.CreateNew("Song") with
    {
        Song = new Song
        {
            TempoMap = TempoMap.Constant(120, 0, 4),
            Sections = [new Section { Id = new SectionId(1), Name = "Verse 1", Start = B(0), End = B(8) }],
            Rhythm = rhythm.Length > 0 ? [.. rhythm] : [.. Enumerable.Range(0, 8).Select(i => new RhythmNote(B(i), B(1)))]
        }
    };

    private static ImmutableArray<RhythmNote> After(IEditCommand command, Project? project = null) => command.Apply(project ?? Song()).Song.Rhythm;

    [Fact]
    public void Edits_that_set_when_a_note_is_sung_fix_it()
    {
        Assert.True(After(RhythmCommands.NudgeSlide(2, 2, new Tick(10)))[2].IsFixed);
        Assert.True(After(RhythmCommands.SetSlide(2, 3, new Tick(-20)))[3].IsFixed);
        Assert.True(After(RhythmCommands.CopySlideFromPrevious(4, 4))[4].IsFixed);
        Assert.True(After(RhythmCommands.MoveNoteEdge(3, start: true, B(3.25)))[3].IsFixed);

        // Moving a note's end moves the next note's start: that one is fixed, not this one.
        ImmutableArray<RhythmNote> moved = After(RhythmCommands.MoveNoteEdge(3, start: false, B(3.75)));
        Assert.False(moved[3].IsFixed);
        Assert.True(moved[4].IsFixed);

        Assert.False(After(RhythmCommands.NudgeSlide(2, 2, new Tick(10)))[1].IsFixed); // only the edited notes
    }

    [Fact]
    public void Fixing_toggles_and_rests_are_never_fixed()
    {
        Project project = RhythmCommands.ToggleRest(1, 1).Apply(Song());

        ImmutableArray<RhythmNote> fixedNotes = After(RhythmCommands.ToggleFixed(0, 2), project);
        Assert.True(fixedNotes[0].IsFixed);
        Assert.False(fixedNotes[1].IsFixed);
        Assert.True(fixedNotes[2].IsFixed);

        ImmutableArray<RhythmNote> unfixed = After(RhythmCommands.ToggleFixed(0, 2), project with { Song = project.Song with { Rhythm = fixedNotes } });
        Assert.All(unfixed, n => Assert.False(n.IsFixed));
    }

    [Fact]
    public void Splitting_keeps_it_on_the_first_part_and_resting_or_pasting_drops_it()
    {
        Project project = RhythmCommands.SetSlide(0, 0, new Tick(30)).Apply(Song());

        ImmutableArray<RhythmNote> split = After(RhythmCommands.Subdivide(0, 0, 2), project);
        Assert.True(split[0].IsFixed);
        Assert.False(split[1].IsFixed);

        Assert.False(After(RhythmCommands.ToggleRest(0, 0), project)[0].IsFixed);

        RhythmCommands.RhythmPattern pattern = RhythmCommands.Copy(project.Song.Rhythm, 0, 0)!;
        Assert.False(After(RhythmCommands.Paste(5, pattern), project)[5].IsFixed); // its time was set somewhere else
    }

    [Fact]
    public void Aligning_keeps_fixed_notes_exactly_and_aligns_the_rest()
    {
        // The user fixed note 2 slightly off the grid and with a short length.
        RhythmNote mine = new(B(2), B(0.5), Slide: new Tick(-37), IsFixed: true);
        Project project = Song([.. Enumerable.Range(0, 8).Select(i => i == 2 ? mine : new RhythmNote(B(i), B(1)))]);
        RhythmNote?[] keep = [null, null, mine, null];

        // The aligner's time for the fixed one is ignored: the note comes back as it was.
        Project aligned = RhythmCommands.AlignVerse(B(0), B(8), [0.26, 0.76, 9.9, 1.6], keep: keep).Apply(project);

        ImmutableArray<RhythmNote> sung = [.. aligned.Song.Rhythm.Where(n => !n.IsRest)];
        Assert.Equal(mine, sung[2]);
        Assert.False(sung[0].IsFixed);
        Assert.False(sung[3].IsFixed);
        Assert.Equal(1.6, aligned.Song.TempoMap.SecondsAt(sung[3].Start + sung[3].Slide), 3);
    }

    [Fact]
    public void Fixed_is_saved_and_left_out_when_false()
    {
        Project project = RhythmCommands.NudgeSlide(1, 1, new Tick(10)).Apply(Song());

        string json = ProjectSerializer.Serialize(project);
        Project back = ProjectSerializer.Deserialize(json);

        Assert.True(back.Song.Rhythm[1].IsFixed);
        Assert.False(back.Song.Rhythm[0].IsFixed);
        Assert.Equal(1, json.Split("isFixed").Length - 1);
    }

    [Fact]
    public void Aligning_marks_doubtful_notes_and_fixing_one_clears_it()
    {
        Project aligned = RhythmCommands.AlignVerse(B(0), B(8), [0.26, 0.76, 1.6], doubtful: [false, true, false]).Apply(Song());
        RhythmNote[] sung = [.. aligned.Song.Rhythm.Where(n => !n.IsRest)];
        Assert.Equal([false, true, false], sung.Select(n => n.IsDoubtful));

        int second = aligned.Song.Rhythm.IndexOf(sung[1]);
        Assert.False(RhythmCommands.NudgeSlide(second, second, new Tick(5)).Apply(aligned).Song.Rhythm[second].IsDoubtful);
        Assert.False(RhythmCommands.ToggleFixed(second, second).Apply(aligned).Song.Rhythm[second].IsDoubtful);
        Assert.True(RhythmCommands.Subdivide(second, second, 2).Apply(aligned).Song.Rhythm[second].IsDoubtful);
    }
}
