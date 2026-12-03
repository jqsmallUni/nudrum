using Wordrum.Analysis.Drums;

namespace Wordrum.Analysis.Tests;

public class DrumPatternTests
{
    // One bar a second, 16 sixteenths a bar: a hit's time is bar + sixteenth / 16.
    private static (int Bar, int Sixteenth)? Place(double seconds) =>
        seconds < 0 ? null : ((int)Math.Floor(seconds), (int)Math.Round((seconds - Math.Floor(seconds)) * 16) % 16);

    private static DetectedHit Hit(int bar, int sixteenth, DetectedDrum drum, float velocity) => new(bar + sixteenth / 16.0, drum, velocity);

    [Fact]
    public void Hits_on_the_repeating_pattern_stay_and_bleed_and_strays_go()
    {
        var hits = new List<DetectedHit>();
        for (int bar = 0; bar < 16; bar++)
        {
            hits.Add(Hit(bar, 0, DetectedDrum.Kick, 0.9f));        // the pattern
            hits.Add(Hit(bar, 4, DetectedDrum.Snare, 1f));
            if (bar % 2 == 0)
                hits.Add(Hit(bar, 10, DetectedDrum.Kick, 0.7f));   // every other bar: still the pattern
            hits.Add(Hit(bar, 6, DetectedDrum.Kick, 0.25f));       // every bar but weak: bleed
        }
        hits.Add(Hit(5, 13, DetectedDrum.Snare, 0.6f));            // once: a stray
        hits.Add(Hit(-1, 0, DetectedDrum.Kick, 1f));               // before the grid

        IReadOnlyList<DetectedHit> kept = DrumPattern.Keep(hits, Place);

        Assert.Equal(16, kept.Count(h => h.Drum == DetectedDrum.Kick && Place(h.Seconds)!.Value.Sixteenth == 0));
        Assert.Equal(8, kept.Count(h => h.Drum == DetectedDrum.Kick && Place(h.Seconds)!.Value.Sixteenth == 10));
        Assert.Equal(16, kept.Count(h => h.Drum == DetectedDrum.Snare));
        Assert.Equal(40, kept.Count);
    }

    [Fact]
    public void The_pattern_follows_a_beat_that_changes()
    {
        // Eight bars with the snare on the 5th 16th, then eight with it on the 7th.
        DetectedHit[] hits = [.. Enumerable.Range(0, 16).Select(bar => Hit(bar, bar < 8 ? 4 : 6, DetectedDrum.Snare, 1f))];

        Assert.Equal(16, DrumPattern.Keep(hits, Place).Count);
    }

    [Fact]
    public void Strong_hits_off_the_pattern_can_be_kept_as_fills()
    {
        DetectedHit[] hits = [.. Enumerable.Range(0, 8).Select(bar => Hit(bar, 0, DetectedDrum.Kick, 0.8f)), Hit(3, 9, DetectedDrum.Kick, 1f)];

        Assert.Equal(8, DrumPattern.Keep(hits, Place).Count);
        Assert.Equal(9, DrumPattern.Keep(hits, Place, new DrumPattern.Options { OffPatternVelocity = 0.95f }).Count);
    }
}
