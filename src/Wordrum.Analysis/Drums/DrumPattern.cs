namespace Wordrum.Analysis.Drums;

/// <summary>
/// Keeps the detected hits that fit the song's drum pattern (Docs/PLAN.md §7, drum transcription). A beat repeats bar
/// after bar, so for each drum the places in the bar (16ths) it plays on in most bars, and about as hard as its main
/// hits, are its pattern; hits elsewhere are dropped. Bleed from the other drums, the bass and the vocal recurs too
/// (a vocal on the 16ths, a bass note on every beat), but it's weak: on Nas "It Ain't Hard to Tell"'s mix a "kick" on
/// the same 16th of every bar averaged velocity 0.27 against 0.8–0.96 for the real kicks. The pattern is found over a
/// window of bars around each hit, so a beat that changes between sections is followed.
/// </summary>
public static class DrumPattern
{
    public sealed record Options
    {
        /// <summary>The share of the window's bars a place must be played in to be part of the pattern.</summary>
        public double BarShare { get; init; } = 0.5;

        /// <summary>A place's mean velocity, against the drum's strongest place, needed to be part of the pattern.</summary>
        public double StrengthShare { get; init; } = 0.5;

        /// <summary>How many bars the pattern is judged over (centred on each hit's bar where the song allows).</summary>
        public int WindowBars { get; init; } = 8;

        /// <summary>Hits off the pattern this strong (0..1) are kept anyway (fills); above 1 keeps none.</summary>
        public float OffPatternVelocity { get; init; } = 1.01f;
    }

    /// <summary>
    /// The hits that fit. <paramref name="place"/> gives a time's bar and 16th within the bar, or null outside the beat
    /// grid (those hits are dropped).
    /// </summary>
    public static IReadOnlyList<DetectedHit> Keep(IReadOnlyList<DetectedHit> hits, Func<double, (int Bar, int Sixteenth)?> place, Options? options = null)
    {
        Options o = options ?? new Options();
        var placed = hits
            .Select(h => (Hit: h, Place: place(h.Seconds)))
            .Where(p => p.Place is not null)
            .Select(p => (p.Hit, Bar: p.Place!.Value.Bar, Slot: p.Place!.Value.Sixteenth))
            .ToList();
        if (placed.Count == 0)
            return [];
        int first = placed.Min(p => p.Bar), last = placed.Max(p => p.Bar);
        int window = Math.Max(1, Math.Min(o.WindowBars, last - first + 1));

        var kept = new List<DetectedHit>();
        foreach (var drum in placed.GroupBy(p => p.Hit.Drum))
        {
            var byBar = drum.GroupBy(p => p.Bar).ToDictionary(g => g.Key, g => g.ToList());
            var patterns = new Dictionary<int, HashSet<int>>(); // window start → the pattern's places
            foreach (var p in drum)
            {
                int start = Math.Clamp(p.Bar - window / 2, first, last - window + 1);
                if (!patterns.TryGetValue(start, out HashSet<int>? pattern))
                    patterns[start] = pattern = Pattern(byBar, start, window, o);
                if (pattern.Contains(p.Slot) || p.Hit.Velocity >= o.OffPatternVelocity)
                    kept.Add(p.Hit);
            }
        }
        kept.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Drum.CompareTo(b.Drum));
        return kept;
    }

    private static HashSet<int> Pattern(Dictionary<int, List<(DetectedHit Hit, int Bar, int Slot)>> byBar, int start, int window, Options o)
    {
        var slots = Enumerable.Range(start, window)
            .Where(byBar.ContainsKey)
            .SelectMany(bar => byBar[bar])
            .GroupBy(p => p.Slot)
            .Select(g => (Slot: g.Key, Bars: g.Select(p => p.Bar).Distinct().Count(), Strength: g.Average(p => p.Hit.Velocity)))
            .Where(s => s.Bars >= o.BarShare * window)
            .ToList();
        if (slots.Count == 0)
            return [];
        double strongest = slots.Max(s => s.Strength);
        return [.. slots.Where(s => s.Strength >= o.StrengthShare * strongest).Select(s => s.Slot)];
    }
}
