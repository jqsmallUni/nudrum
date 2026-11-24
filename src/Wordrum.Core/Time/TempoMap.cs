using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Wordrum.Core.Time;

/// <summary>
/// A run of bars at one tempo and time signature, starting on a downbeat at <paramref name="DownbeatSeconds"/>.
/// <paramref name="BeatSeconds"/> is the length of one beat; <paramref name="Denominator"/> only changes labels.
/// </summary>
public sealed record BeatSection(double DownbeatSeconds, double BeatSeconds, int Numerator, int Denominator, int Bars, Source Source = Source.Manual)
{
    [JsonIgnore]
    public double Bpm => 60 / BeatSeconds;

    [JsonIgnore]
    public int Beats => Bars * Numerator;

    [JsonIgnore]
    public double EndSeconds => DownbeatSeconds + Beats * BeatSeconds;

    public static BeatSection FromBpm(double downbeatSeconds, double bpm, int numerator, int denominator, int bars) =>
        new(downbeatSeconds, 60 / bpm, numerator, denominator, bars);
}

/// <summary>Where a tick falls in the bar structure. <see cref="BeatInBar"/> is zero-based.</summary>
public readonly record struct BarPosition(int Bar, int BeatInBar, long TickInBeat, int Numerator, int Denominator, int SectionIndex);

/// <summary>
/// The beat grid: a list of beat sections, one after the next. Beats and bars are numbered straight through: section 2's
/// first bar follows section 1's last bar, whatever the audio time between them. Sections may leave gaps in the audio
/// but never overlap. Tick 0 is the first section's downbeat (bar 1, beat 1). See Docs/PLAN.md §3.
/// <para>
/// Outside the sections (before the first, after the last) times extrapolate at the nearest section's tempo; in a gap
/// between two sections, every time maps to the next section's downbeat.
/// </para>
/// </summary>
public sealed record TempoMap
{
    public const double DefaultBpm = 120;
    public const double MinimumBpm = 20;
    public const double MaximumBpm = 400;
    public const int DefaultNumerator = 4;
    public const int DefaultDenominator = 4;

    /// <summary>Tolerance when comparing section boundaries, so floating-point noise isn't an overlap.</summary>
    private const double Epsilon = 1e-6;

    /// <summary>In audio order. Empty means no grid yet.</summary>
    public ImmutableArray<BeatSection> Sections { get; init; } = [];

    [JsonIgnore]
    public bool HasGrid => !Sections.IsDefaultOrEmpty;

    [JsonIgnore]
    public int TotalBeats => HasGrid ? Sections.Sum(s => s.Beats) : 0;

    [JsonIgnore]
    public int TotalBars => HasGrid ? Sections.Sum(s => s.Bars) : 0;

    public static TempoMap Constant(double bpm, double downbeatSeconds = 0, int bars = 64, int numerator = DefaultNumerator, int denominator = DefaultDenominator)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bpm);
        return new TempoMap { Sections = [BeatSection.FromBpm(downbeatSeconds, bpm, numerator, denominator, Math.Max(1, bars))] };
    }

    /// <summary>Bars needed at this tempo to reach <paramref name="untilSeconds"/> from the downbeat (at least 1).</summary>
    public static int BarsToCover(double downbeatSeconds, double bpm, int numerator, double untilSeconds) =>
        Math.Max(1, (int)Math.Ceiling((untilSeconds - downbeatSeconds) / (numerator * 60 / bpm) - Epsilon));

    // ---------- Section geometry ----------

    /// <summary>Global beat number of section <paramref name="index"/>'s downbeat.</summary>
    public int StartBeat(int index)
    {
        int beat = 0;
        for (int i = 0; i < index; i++)
            beat += Sections[i].Beats;
        return beat;
    }

    /// <summary>Bar number (1-based) of section <paramref name="index"/>'s first bar.</summary>
    public int StartBar(int index)
    {
        int bar = 1;
        for (int i = 0; i < index; i++)
            bar += Sections[i].Bars;
        return bar;
    }

    /// <summary>The section holding <paramref name="beat"/>; beats before the grid belong to the first, after it to the last.</summary>
    public int SectionIndexAtBeat(double beat)
    {
        int start = 0;
        for (int i = 0; i < Sections.Length; i++)
        {
            start += Sections[i].Beats;
            if (beat < start)
                return i;
        }
        return Sections.Length - 1;
    }

    /// <summary>The section playing at <paramref name="seconds"/>, or -1 before, between or after the sections.</summary>
    public int SectionIndexAtSeconds(double seconds)
    {
        for (int i = 0; i < Sections.Length; i++)
        {
            if (seconds >= Sections[i].DownbeatSeconds - Epsilon && seconds < Sections[i].EndSeconds)
                return i;
        }
        return -1;
    }

    /// <summary>The section playing at <paramref name="seconds"/>, or the nearest one.</summary>
    public int NearestSectionIndex(double seconds)
    {
        if (!HasGrid)
            return -1;
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < Sections.Length; i++)
        {
            BeatSection s = Sections[i];
            double distance = seconds < s.DownbeatSeconds ? s.DownbeatSeconds - seconds : seconds >= s.EndSeconds ? seconds - s.EndSeconds : 0;
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }
        return best;
    }

    // ---------- Conversions ----------

    public double SecondsAt(Tick tick) => SecondsAtBeat(tick.Beats);

    public double SecondsAtBeat(double beat)
    {
        if (!HasGrid)
            return beat * 60 / DefaultBpm;

        int i = SectionIndexAtBeat(beat);
        return Sections[i].DownbeatSeconds + (beat - StartBeat(i)) * Sections[i].BeatSeconds;
    }

    public Tick TickAt(double seconds) => Tick.FromBeats(BeatAtSeconds(seconds));

    public double BeatAtSeconds(double seconds)
    {
        if (!HasGrid)
            return seconds * DefaultBpm / 60;

        int start = 0;
        for (int i = 0; i < Sections.Length; i++)
        {
            BeatSection s = Sections[i];
            bool last = i == Sections.Length - 1;
            if (seconds < s.DownbeatSeconds)
                return i == 0 ? (seconds - s.DownbeatSeconds) / s.BeatSeconds : start; // before the grid, or in a gap
            if (seconds < s.EndSeconds || last)
                return start + (seconds - s.DownbeatSeconds) / s.BeatSeconds;
            start += s.Beats;
        }
        return start;
    }

    public double BpmAt(Tick tick) => HasGrid ? Sections[SectionIndexAtBeat(tick.Beats)].Bpm : DefaultBpm;

    /// <summary>Whole beats from <paramref name="fromBeat"/> to <paramref name="toBeat"/> that exist on the grid.</summary>
    public IEnumerable<int> Beats(double fromBeat, double toBeat)
    {
        int last = Math.Min((int)Math.Floor(toBeat), TotalBeats - 1);
        for (int beat = Math.Max(0, (int)Math.Ceiling(fromBeat)); beat <= last; beat++)
            yield return beat;
    }

    public BarPosition BarAt(Tick tick)
    {
        long beat = FloorDiv(tick.Value, Tick.PerBeat);
        long tickInBeat = tick.Value - beat * Tick.PerBeat;
        if (!HasGrid)
        {
            long bar = FloorDiv(beat, DefaultNumerator);
            return new BarPosition((int)bar + 1, (int)(beat - bar * DefaultNumerator), tickInBeat, DefaultNumerator, DefaultDenominator, -1);
        }

        int i = SectionIndexAtBeat(beat);
        BeatSection s = Sections[i];
        long offset = beat - StartBeat(i);
        long barInSection = FloorDiv(offset, s.Numerator);
        return new BarPosition(StartBar(i) + (int)barInSection, (int)(offset - barInSection * s.Numerator), tickInBeat, s.Numerator, s.Denominator, i);
    }

    /// <summary>The beat on which <paramref name="bar"/> starts. Bar 1 starts at the first downbeat; bars ≤ 0 are before it.</summary>
    public int FirstBeatOfBar(int bar)
    {
        if (!HasGrid)
            return (bar - 1) * DefaultNumerator;

        int startBar = 1, startBeat = 0;
        for (int i = 0; i < Sections.Length; i++)
        {
            BeatSection s = Sections[i];
            if (bar < startBar + s.Bars || i == Sections.Length - 1 || bar < startBar)
                return startBeat + (bar - startBar) * s.Numerator;
            startBar += s.Bars;
            startBeat += s.Beats;
        }
        throw new InvalidOperationException("Unreachable.");
    }

    // ---------- Editing ----------

    /// <summary>
    /// Describes what's wrong with this grid, or null if it's valid: every section needs a positive tempo, bars and
    /// time signature, and each must end before the next one's downbeat.
    /// </summary>
    public string? FindProblem()
    {
        for (int i = 0; i < Sections.Length; i++)
        {
            BeatSection s = Sections[i];
            string name = $"Beat section {i + 1}";
            if (!(s.BeatSeconds > 0) || s.Bpm < MinimumBpm - Epsilon || s.Bpm > MaximumBpm + Epsilon)
                return $"{name}: the tempo must be between {MinimumBpm} and {MaximumBpm} BPM.";
            if (s.Numerator < 1 || s.Numerator > 32)
                return $"{name}: a bar must have between 1 and 32 beats.";
            if (s.Denominator < 1 || s.Denominator > 64 || (s.Denominator & (s.Denominator - 1)) != 0)
                return $"{name}: the time signature's lower number must be 1, 2, 4, 8, 16, 32 or 64.";
            if (s.Bars < 1)
                return $"{name}: it needs at least one bar.";
            if (i > 0 && Sections[i - 1].EndSeconds > s.DownbeatSeconds + Epsilon)
                return $"Beat sections {i} and {i + 1} would overlap: section {i} ends at {FormatSeconds(Sections[i - 1].EndSeconds)}, after section {i + 1}'s downbeat at {FormatSeconds(s.DownbeatSeconds)}.";
        }
        return null;
    }

    /// <summary>The grid with section <paramref name="index"/> replaced. Doesn't check it; see <see cref="FindProblem"/>.</summary>
    public TempoMap WithSection(int index, BeatSection section) => this with { Sections = Sections.SetItem(index, section) };

    /// <summary>
    /// The grid with beat <paramref name="beat"/> moved to <paramref name="seconds"/>: a section's downbeat slides that
    /// section; any other beat re-times its section with the downbeat fixed. Clamped so sections never overlap and the
    /// tempo stays within <see cref="MinimumBpm"/>–<see cref="MaximumBpm"/>.
    /// </summary>
    public TempoMap WithBeatAt(int beat, double seconds)
    {
        if (!HasGrid || beat < 0 || beat >= TotalBeats)
            return this;

        int i = SectionIndexAtBeat(beat);
        BeatSection s = Sections[i];
        int offset = beat - StartBeat(i);
        double previousEnd = i > 0 ? Sections[i - 1].EndSeconds : double.NegativeInfinity;
        double nextDownbeat = i + 1 < Sections.Length ? Sections[i + 1].DownbeatSeconds : double.PositiveInfinity;

        if (offset == 0)
        {
            double length = s.EndSeconds - s.DownbeatSeconds;
            double downbeat = Math.Clamp(seconds, previousEnd, Math.Max(previousEnd, nextDownbeat - length));
            return WithSection(i, s with { DownbeatSeconds = downbeat, Source = Source.Manual });
        }

        double maxBeat = Math.Min(60 / MinimumBpm, (nextDownbeat - s.DownbeatSeconds) / s.Beats);
        double beatSeconds = Math.Clamp((seconds - s.DownbeatSeconds) / offset, 60 / MaximumBpm, Math.Max(60 / MaximumBpm, maxBeat));
        return WithSection(i, s with { BeatSeconds = beatSeconds, Source = Source.Manual });
    }

    private static string FormatSeconds(double seconds) =>
        seconds < 0 ? $"-{TimeSpan.FromSeconds(-seconds):m\\:ss\\.fff}" : TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.fff");

    private static long FloorDiv(long a, long b) => a / b - ((a % b != 0) && ((a < 0) != (b < 0)) ? 1 : 0);
}
