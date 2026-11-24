using Wordrum.Core.Time;

namespace Wordrum.App.Controls.Timeline;

/// <summary>
/// Walks the beats and bars visible in the timeline: from the first beat (nothing is drawn before it) to the end of the
/// view or of the audio, whichever comes first. When zoomed out, bars are skipped so drawn ones stay a minimum distance
/// apart. Cost depends on what's on screen, not on the length of the song.
/// </summary>
internal static class TimelineGrid
{
    /// <summary>Drawn bars are every 1st, 2nd, 4th, … bar, aligned so bar 1 is always one of them.</summary>
    public static IEnumerable<(int Bar, int FirstBeat)> VisibleBars(TempoMap map, TimelineLaneContext lane, double minimumSpacing)
    {
        if (!map.HasGrid)
            yield break;

        int firstBeat = FirstVisibleBeat(map, lane);
        double lastBeat = LastVisibleBeat(map, lane);
        if (firstBeat > lastBeat)
            yield break;

        int bar = map.BarAt(Tick.FromBeats(firstBeat)).Bar;
        double barSpacing = (map.SecondsAtBeat(map.FirstBeatOfBar(bar + 1)) - map.SecondsAtBeat(map.FirstBeatOfBar(bar))) * lane.Viewport.PixelsPerSecond;
        int stride = 1;
        while (barSpacing * stride < minimumSpacing && stride < 4096)
            stride *= 2;

        for (int b = bar - Mod(bar - 1, stride); ; b += stride)
        {
            int beat = map.FirstBeatOfBar(b);
            if (beat > lastBeat)
                yield break;
            yield return (b, beat);
        }
    }

    /// <summary>The first whole beat at or after the left edge, never before the first beat.</summary>
    public static int FirstVisibleBeat(TempoMap map, TimelineLaneContext lane) =>
        Math.Max(0, (int)Math.Floor(map.BeatAtSeconds(lane.VisibleStartSeconds)));

    /// <summary>The beat position at the right edge, or at the end of the audio if that comes first.</summary>
    public static double LastVisibleBeat(TempoMap map, TimelineLaneContext lane)
    {
        double end = lane.VisibleEndSeconds;
        if (lane.Host.DurationSeconds > 0)
            end = Math.Min(end, lane.Host.DurationSeconds);
        return Math.Min(map.BeatAtSeconds(end), map.TotalBeats);
    }

    /// <summary>Pixels between consecutive beats at the left edge of the view.</summary>
    public static double BeatSpacing(TempoMap map, TimelineLaneContext lane)
    {
        int beat = FirstVisibleBeat(map, lane);
        return (map.SecondsAtBeat(beat + 1) - map.SecondsAtBeat(beat)) * lane.Viewport.PixelsPerSecond;
    }

    private static int Mod(int value, int modulus) => ((value % modulus) + modulus) % modulus;
}
