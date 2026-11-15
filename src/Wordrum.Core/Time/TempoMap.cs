using System.Collections.Immutable;

namespace Wordrum.Core.Time;

/// <summary>The audio time of one quarter-note beat. <paramref name="Index"/> is the beat number; tick 0 is beat 0.</summary>
public sealed record BeatMarker(int Index, double Seconds, Source Source = Source.Manual);

/// <summary>
/// A downbeat anchor: beat <paramref name="AtBeat"/> is beat 1 of a bar, and from here bars have
/// <paramref name="Numerator"/> beats. The first entry doubles as the song's first downbeat; a time signature
/// change is just another entry. <paramref name="Denominator"/> only affects labels and ruler subdivisions.
/// </summary>
public sealed record MeterChange(int AtBeat, int Numerator, int Denominator, Source Source = Source.Manual);

/// <summary>Where a tick falls in the bar structure. <see cref="BeatInBar"/> is zero-based.</summary>
public readonly record struct BarPosition(int Bar, int BeatInBar, long TickInBeat, int BeatsInBar, MeterChange Meter)
{
    /// <summary>True for the shortened last bar before an anchor that doesn't land on a whole number of bars.</summary>
    public bool IsShortBar => BeatsInBar < Meter.Numerator;
}

/// <summary>
/// Converts ticks to audio seconds and back, and ticks to bars. Stored as one marker per beat (like warp markers),
/// which covers tempo changes, live drift and hand-corrected beats with the same data. See Docs/PLAN.md §3.
/// </summary>
public sealed record TempoMap
{
    /// <summary>Tempo assumed when there are fewer than two markers to measure one from.</summary>
    public const double DefaultBpm = 120;

    public static readonly MeterChange DefaultMeter = new(0, 4, 4);

    /// <summary>Sorted by <see cref="BeatMarker.Index"/>, with strictly increasing times. Indexes may skip beats.</summary>
    public ImmutableArray<BeatMarker> BeatMarkers { get; init; } = [];

    /// <summary>Sorted by <see cref="MeterChange.AtBeat"/>. Empty means 4/4 anchored at beat 0.</summary>
    public ImmutableArray<MeterChange> Meters { get; init; } = [];

    public static TempoMap Constant(double bpm, int beatCount, double firstBeatSeconds = 0, int numerator = 4, int denominator = 4)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bpm);
        ArgumentOutOfRangeException.ThrowIfLessThan(beatCount, 2);

        double secondsPerBeat = 60 / bpm;
        var markers = ImmutableArray.CreateBuilder<BeatMarker>(beatCount);
        for (int i = 0; i < beatCount; i++)
            markers.Add(new BeatMarker(i, firstBeatSeconds + i * secondsPerBeat));

        return new TempoMap
        {
            BeatMarkers = markers.MoveToImmutable(),
            Meters = [new MeterChange(0, numerator, denominator)]
        };
    }

    /// <summary>Describes every way this map breaks the ordering rules. Conversions assume an empty result.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        for (int i = 1; i < BeatMarkers.Length; i++)
        {
            if (BeatMarkers[i].Index <= BeatMarkers[i - 1].Index)
                problems.Add($"Beat marker {i} (beat {BeatMarkers[i].Index}) does not come after beat {BeatMarkers[i - 1].Index}.");
            if (BeatMarkers[i].Seconds <= BeatMarkers[i - 1].Seconds)
                problems.Add($"Beat marker {i} ({BeatMarkers[i].Seconds:0.###} s) is not later than the marker before it.");
        }

        for (int i = 0; i < Meters.Length; i++)
        {
            MeterChange meter = Meters[i];
            if (meter.Numerator < 1)
                problems.Add($"Meter at beat {meter.AtBeat} has {meter.Numerator} beats per bar.");
            if (meter.Denominator < 1 || meter.Denominator > 64 || (meter.Denominator & (meter.Denominator - 1)) != 0)
                problems.Add($"Meter at beat {meter.AtBeat} has denominator {meter.Denominator}, which is not a power of two.");
            if (i > 0 && meter.AtBeat <= Meters[i - 1].AtBeat)
                problems.Add($"Meter at beat {meter.AtBeat} does not come after the meter at beat {Meters[i - 1].AtBeat}.");
        }

        return problems;
    }

    public double SecondsAt(Tick tick) => SecondsAtBeat(tick.Beats);

    /// <summary>Linear between the two markers around <paramref name="beat"/>; outside them, the nearest segment's tempo continues.</summary>
    public double SecondsAtBeat(double beat)
    {
        if (BeatMarkers.Length == 0)
            return beat * 60 / DefaultBpm;
        if (BeatMarkers.Length == 1)
            return BeatMarkers[0].Seconds + (beat - BeatMarkers[0].Index) * 60 / DefaultBpm;

        int i = SegmentForBeat(beat);
        BeatMarker a = BeatMarkers[i], b = BeatMarkers[i + 1];
        return a.Seconds + (beat - a.Index) * (b.Seconds - a.Seconds) / (b.Index - a.Index);
    }

    public Tick TickAt(double seconds) => Tick.FromBeats(BeatAtSeconds(seconds));

    public double BeatAtSeconds(double seconds)
    {
        if (BeatMarkers.Length == 0)
            return seconds * DefaultBpm / 60;
        if (BeatMarkers.Length == 1)
            return BeatMarkers[0].Index + (seconds - BeatMarkers[0].Seconds) * DefaultBpm / 60;

        int i = SegmentForSeconds(seconds);
        BeatMarker a = BeatMarkers[i], b = BeatMarkers[i + 1];
        return a.Index + (seconds - a.Seconds) * (b.Index - a.Index) / (b.Seconds - a.Seconds);
    }

    public double BpmAt(Tick tick)
    {
        if (BeatMarkers.Length < 2)
            return DefaultBpm;

        int i = SegmentForBeat(tick.Beats);
        BeatMarker a = BeatMarkers[i], b = BeatMarkers[i + 1];
        return 60 * (b.Index - a.Index) / (b.Seconds - a.Seconds);
    }

    public BarPosition BarAt(Tick tick)
    {
        long beat = FloorDiv(tick.Value, Tick.PerBeat);
        long tickInBeat = tick.Value - beat * Tick.PerBeat;
        ImmutableArray<MeterChange> meters = EffectiveMeters;

        MeterChange first = meters[0];
        if (beat < first.AtBeat)
        {
            // Pickup: bars count back from the first anchor, so a one-beat pickup in 4/4 is beat 4 of bar 0.
            long offset = beat - first.AtBeat;
            long barsBack = FloorDiv(offset, first.Numerator);
            return new BarPosition((int)(1 + barsBack), (int)(offset - barsBack * first.Numerator), tickInBeat, first.Numerator, first);
        }

        int barAtAnchor = 1;
        for (int j = 0; j < meters.Length; j++)
        {
            MeterChange meter = meters[j];
            long? nextAnchor = j + 1 < meters.Length ? meters[j + 1].AtBeat : null;
            if (nextAnchor is null || beat < nextAnchor)
            {
                long offset = beat - meter.AtBeat;
                long barInSegment = offset / meter.Numerator;
                int beatsInBar = meter.Numerator;
                if (nextAnchor is not null)
                    beatsInBar = (int)Math.Min(meter.Numerator, nextAnchor.Value - (meter.AtBeat + barInSegment * meter.Numerator));

                return new BarPosition(barAtAnchor + (int)barInSegment, (int)(offset - barInSegment * meter.Numerator), tickInBeat, beatsInBar, meter);
            }

            barAtAnchor += (int)CeilDiv(nextAnchor.Value - meter.AtBeat, meter.Numerator);
        }

        throw new InvalidOperationException("Unreachable: the last meter segment is open-ended.");
    }

    /// <summary>The beat on which <paramref name="bar"/> starts. Bar 1 starts at the first anchor; bars ≤ 0 are pickup bars.</summary>
    public int FirstBeatOfBar(int bar)
    {
        ImmutableArray<MeterChange> meters = EffectiveMeters;
        if (bar <= 1)
            return meters[0].AtBeat + (bar - 1) * meters[0].Numerator;

        int barAtAnchor = 1;
        for (int j = 0; j < meters.Length; j++)
        {
            MeterChange meter = meters[j];
            if (j + 1 == meters.Length)
                return meter.AtBeat + (bar - barAtAnchor) * meter.Numerator;

            int barsInSegment = (int)CeilDiv(meters[j + 1].AtBeat - meter.AtBeat, meter.Numerator);
            if (bar < barAtAnchor + barsInSegment)
                return meter.AtBeat + (bar - barAtAnchor) * meter.Numerator;
            barAtAnchor += barsInSegment;
        }

        throw new InvalidOperationException("Unreachable: the last meter segment is open-ended.");
    }

    /// <summary>Bars shortened because the next anchor doesn't land on a whole number of bars; the UI warns about these.</summary>
    public IEnumerable<(int Bar, int BeatsInBar)> ShortBars()
    {
        ImmutableArray<MeterChange> meters = EffectiveMeters;
        int barAtAnchor = 1;
        for (int j = 0; j + 1 < meters.Length; j++)
        {
            MeterChange meter = meters[j];
            long gap = meters[j + 1].AtBeat - meter.AtBeat;
            int barsInSegment = (int)CeilDiv(gap, meter.Numerator);
            int lastBarBeats = (int)(gap - (barsInSegment - 1) * meter.Numerator);
            if (lastBarBeats < meter.Numerator)
                yield return (barAtAnchor + barsInSegment - 1, lastBarBeats);
            barAtAnchor += barsInSegment;
        }
    }

    private ImmutableArray<MeterChange> EffectiveMeters => Meters.IsDefaultOrEmpty ? [DefaultMeter] : Meters;

    // Index of the left marker of the segment containing the beat, clamped so the ends extrapolate.
    private int SegmentForBeat(double beat)
    {
        int lo = 0, hi = BeatMarkers.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (BeatMarkers[mid].Index <= beat) lo = mid;
            else hi = mid - 1;
        }
        return Math.Clamp(lo, 0, BeatMarkers.Length - 2);
    }

    private int SegmentForSeconds(double seconds)
    {
        int lo = 0, hi = BeatMarkers.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (BeatMarkers[mid].Seconds <= seconds) lo = mid;
            else hi = mid - 1;
        }
        return Math.Clamp(lo, 0, BeatMarkers.Length - 2);
    }

    private static long FloorDiv(long a, long b) => a / b - ((a % b != 0) && ((a < 0) != (b < 0)) ? 1 : 0);

    private static long CeilDiv(long a, long b) => -FloorDiv(-a, b);
}
