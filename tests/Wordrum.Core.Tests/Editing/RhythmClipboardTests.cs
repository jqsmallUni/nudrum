using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class RhythmClipboardTests
{
    private static Tick B(double beats) => Tick.FromBeats(beats);

    // 4/4 at 120 BPM. Verse 1 is bars 1–2 (beats 0–8), verse 2 bars 4–5 (beats 12–20), with bar 3 between them.
    private static Project Song(params RhythmNote[] rhythm) => Project.CreateNew("Song") with
    {
        Song = new Song
        {
            TempoMap = TempoMap.Constant(120, 0, 8),
            Sections =
            [
                new Section { Id = new SectionId(1), Name = "Verse 1", Start = B(0), End = B(8) },
                new Section { Id = new SectionId(2), Name = "Verse 2", Start = B(12), End = B(20) }
            ],
            Rhythm = [.. rhythm]
        }
    };

    private static ImmutableArray<RhythmNote> RhythmAfter(IEditCommand command, Project project) => command.Apply(project).Song.Rhythm;

    // Bar 1 in eighths (8 notes), bar 2 as one note, then verse 2's two bars as one note each.
    private static Project Busy() => Song(
    [
        .. Enumerable.Range(0, 8).Select(i => new RhythmNote(B(i * 0.5), B(0.5), Slide: new Tick(i * 10))),
        new RhythmNote(B(4), B(4)),
        new RhythmNote(B(12), B(4)), new RhythmNote(B(16), B(4))
    ]);

    [Fact]
    public void Clearing_turns_each_whole_bar_into_one_rest()
    {
        ImmutableArray<RhythmNote> after = RhythmAfter(RhythmCommands.ResetNotes(0, 7), Busy());

        Assert.Equal(new RhythmNote(B(0), B(4), IsRest: true), after[0]);  // bar 1: one rest, no slide
        Assert.Equal(new RhythmNote(B(4), B(4)), after[1]);                // bar 2 wasn't selected
        Assert.Equal(4, after.Length);
    }

    [Fact]
    public void Clearing_part_of_a_bar_makes_one_rest_over_that_part()
    {
        // The last four eighths of bar 1 (beats 2–4).
        ImmutableArray<RhythmNote> after = RhythmAfter(RhythmCommands.ResetNotes(4, 7), Busy());

        Assert.Equal(new RhythmNote(B(1.5), B(0.5), Slide: new Tick(30)), after[3]); // untouched
        Assert.Equal(new RhythmNote(B(2), B(2), IsRest: true), after[4]);
        Assert.Equal(new RhythmNote(B(4), B(4)), after[5]);
    }

    [Fact]
    public void Clearing_across_verses_leaves_the_gap_between_them_empty()
    {
        ImmutableArray<RhythmNote> after = RhythmAfter(RhythmCommands.ResetNotes(0, 10), Busy());

        Assert.Equal([B(0), B(4), B(12), B(16)], after.Select(n => n.Start));
        Assert.All(after.Take(3), n => Assert.True(n.IsRest));
        Assert.DoesNotContain(after, n => n.Start < B(12) && n.End > B(8));
    }

    [Fact]
    public void Copy_and_paste_writes_the_pattern_over_the_notes_it_covers()
    {
        Project project = Busy();
        // Copy the first four eighths (two beats, with their slides), paste them at the start of bar 2.
        RhythmCommands.RhythmPattern pattern = RhythmCommands.Copy(project.Song.Rhythm, 0, 3)!;
        Assert.Equal(B(2), pattern.Length);

        ImmutableArray<RhythmNote> after = RhythmAfter(RhythmCommands.Paste(8, pattern), project);

        RhythmNote[] bar2 = [.. after.Where(n => n.Start >= B(4) && n.Start < B(8))];
        Assert.Equal([B(4), B(4.5), B(5), B(5.5), B(6)], bar2.Select(n => n.Start));
        Assert.Equal([0L, 10, 20, 30], bar2.Take(4).Select(n => n.Slide.Value));
        Assert.Equal(new RhythmNote(B(6), B(2)), bar2[4]);           // the rest of the old note stays
    }

    [Fact]
    public void Paste_stops_at_the_end_of_the_notes_it_lands_in()
    {
        Project project = Busy();
        RhythmCommands.RhythmPattern pattern = RhythmCommands.Copy(project.Song.Rhythm, 0, 8)!; // 8 beats

        // Pasted at bar 2: only bar 2 is left before the gap, so 4 beats go in and verse 2 is untouched.
        ImmutableArray<RhythmNote> after = RhythmAfter(RhythmCommands.Paste(8, pattern), project);

        Assert.Equal(8, after.Count(n => n.Start >= B(4) && n.End <= B(8)));
        Assert.Equal([B(12), B(16)], after.Where(n => n.Start >= B(8)).Select(n => n.Start));
    }
}
