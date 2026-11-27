using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>
/// Edits to the drums (Docs/PLAN.md §8, Drums stage): the kit's voices and the hits on them. Hits stay sorted by time,
/// and a voice holds at most one hit per tick.
/// </summary>
public static class DrumCommands
{
    /// <summary>The kit a song starts with.</summary>
    public static readonly (string Name, DrumKind Kind)[] DefaultKit = [("Kick", DrumKind.Kick), ("Snare", DrumKind.Snare), ("Hi-hat", DrumKind.HiHat)];

    /// <summary>Adds the default kit (kick, snare, hi-hat) to a song that has no voices yet.</summary>
    public static IEditCommand AddDefaultKit() => new EditCommand(
        "Add the default kit",
        ChangeScope.Drums | ChangeScope.Meta,
        project => project.Song.Drums.Kit.IsDefaultOrEmpty
            ? DefaultKit.Aggregate(project, (p, voice) => AddVoiceTo(p, voice.Name, voice.Kind, out _))
            : project);

    /// <summary>Adds a voice (a drum sound with its own lane), with the colour for its kind.</summary>
    public static IEditCommand AddVoice(string name, DrumKind kind) => new EditCommand(
        $"Add {name}",
        ChangeScope.Drums | ChangeScope.Meta,
        project => AddVoiceTo(project, name, kind, out _));

    /// <summary>Changes a voice (its name, kind or colour).</summary>
    public static IEditCommand UpdateVoice(DrumVoiceId id, Func<DrumVoice, DrumVoice> change, string name = "Change drum voice") => new EditCommand(
        name,
        ChangeScope.Drums,
        project =>
        {
            ImmutableArray<DrumVoice> kit = Kit(project);
            int i = kit.IndexOf(kit.FirstOrDefault(v => v.Id == id)!);
            if (i < 0)
                return project;
            DrumVoice updated = change(kit[i]);
            return updated == kit[i] ? project : WithDrums(project, d => d with { Kit = kit.SetItem(i, updated) });
        });

    /// <summary>Removes a voice and all its hits.</summary>
    public static IEditCommand RemoveVoice(DrumVoiceId id) => new EditCommand(
        "Remove drum voice",
        ChangeScope.Drums,
        project => Kit(project).Any(v => v.Id == id)
            ? WithDrums(project, d => d with { Kit = d.Kit.RemoveAll(v => v.Id == id), Hits = Hits(project).RemoveAll(h => h.VoiceId == id) })
            : project);

    /// <summary>Adds a hit on a voice; nothing happens if that voice already has a hit at that tick.</summary>
    public static IEditCommand AddHit(DrumVoiceId voice, Tick at, float velocity = 1f) => new EditCommand(
        "Add drum hit",
        ChangeScope.Drums | ChangeScope.Meta,
        project =>
        {
            if (!Kit(project).Any(v => v.Id == voice) || Hits(project).Any(h => h.VoiceId == voice && h.At == at))
                return project;
            project = project.AllocateId(out int id);
            var hit = new DrumHit { Id = new DrumHitId(id), VoiceId = voice, At = at, Velocity = Math.Clamp(velocity, 0f, 1f), Source = Source.Manual };
            return WithHits(project, Hits(project).Add(hit));
        });

    public static IEditCommand RemoveHits(IReadOnlyCollection<DrumHitId> ids) => new EditCommand(
        ids.Count == 1 ? "Remove drum hit" : "Remove drum hits",
        ChangeScope.Drums,
        project =>
        {
            var set = ids.ToHashSet();
            ImmutableArray<DrumHit> hits = Hits(project);
            return hits.Any(h => set.Contains(h.Id)) ? WithHits(project, hits.RemoveAll(h => set.Contains(h.Id))) : project;
        });

    /// <summary>
    /// Moves hits by <paramref name="delta"/> (and, with <paramref name="toVoice"/>, onto another voice). A moved hit
    /// that lands on another hit of the same voice replaces it. Moved hits become manual.
    /// </summary>
    public static IEditCommand MoveHits(IReadOnlyCollection<DrumHitId> ids, Tick delta, DrumVoiceId? toVoice = null) => new EditCommand(
        ids.Count == 1 ? "Move drum hit" : "Move drum hits",
        ChangeScope.Drums,
        project =>
        {
            if (delta == Tick.Zero && toVoice is null)
                return project;
            var set = ids.ToHashSet();
            ImmutableArray<DrumHit> hits = Hits(project);
            List<DrumHit> moved = [.. hits.Where(h => set.Contains(h.Id)).Select(h => h with
            {
                At = Tick.Max(Tick.Zero, h.At + delta),
                VoiceId = toVoice ?? h.VoiceId,
                Source = Source.Manual
            })];
            if (moved.Count == 0)
                return project;
            var landed = moved.Select(h => (h.VoiceId, h.At)).ToHashSet();
            ImmutableArray<DrumHit> kept = hits.RemoveAll(h => set.Contains(h.Id) || landed.Contains((h.VoiceId, h.At)));
            return WithHits(project, kept.AddRange(moved));
        });

    /// <summary>Sets the hits' velocity (0..1).</summary>
    public static IEditCommand SetVelocity(IReadOnlyCollection<DrumHitId> ids, float velocity) => new EditCommand(
        "Set velocity",
        ChangeScope.Drums,
        project =>
        {
            var set = ids.ToHashSet();
            float v = Math.Clamp(velocity, 0f, 1f);
            ImmutableArray<DrumHit> hits = Hits(project);
            return hits.Any(h => set.Contains(h.Id) && h.Velocity != v)
                ? WithHits(project, [.. hits.Select(h => set.Contains(h.Id) ? h with { Velocity = v } : h)])
                : project;
        });

    /// <summary>The quantise grid the Drums page snaps to.</summary>
    public static IEditCommand SetGrid(DrumGrid grid) => new EditCommand(
        "Set drum grid",
        ChangeScope.Drums,
        project => project.Song.Drums.Grid == grid ? project : WithDrums(project, d => d with { Grid = grid }));

    /// <summary>
    /// Snaps hits (all of them, or just <paramref name="ids"/>) to the grid. A detected hit snaps from where it was heard
    /// (<see cref="DrumHit.DetectedSeconds"/>), so re-quantising with another grid or swing loses nothing; a hand-placed
    /// hit snaps from where it is. Hits of one voice that land together merge.
    /// </summary>
    public static IEditCommand Quantize(DrumGrid grid, IReadOnlyCollection<DrumHitId>? ids = null) => new EditCommand(
        "Quantise drums",
        ChangeScope.Drums,
        project =>
        {
            QuantizeGrid q = grid.ToQuantizeGrid();
            TempoMap tempo = project.Song.TempoMap;
            HashSet<DrumHitId>? set = ids?.ToHashSet();
            ImmutableArray<DrumHit> hits = Hits(project);
            var result = new List<DrumHit>(hits.Length);
            var taken = new HashSet<(DrumVoiceId, Tick)>();
            foreach (DrumHit hit in hits.OrderBy(h => h.At))
            {
                DrumHit next = hit;
                if (set is null || set.Contains(hit.Id))
                {
                    Tick raw = hit.DetectedSeconds is { } seconds && tempo.HasGrid ? tempo.TickAt(seconds) : hit.At;
                    next = hit with { At = Tick.Max(Tick.Zero, q.Quantize(raw)) };
                }
                if (taken.Add((next.VoiceId, next.At)))
                    result.Add(next);
            }
            return WithHits(project, [.. result]);
        });

    // ---------- helpers ----------

    private static Project AddVoiceTo(Project project, string name, DrumKind kind, out DrumVoiceId id)
    {
        project = project.AllocateId(out int raw);
        id = new DrumVoiceId(raw);
        ImmutableArray<DrumVoice> kit = Kit(project);
        var voice = new DrumVoice { Id = id, Name = name, Kind = kind, Colour = DrumVoice.DefaultColour(kind, kit.Count(v => v.Kind == DrumKind.Custom)) };
        return WithDrums(project, d => d with { Kit = kit.Add(voice) });
    }

    private static ImmutableArray<DrumVoice> Kit(Project project) => project.Song.Drums.Kit.IsDefault ? [] : project.Song.Drums.Kit;

    private static ImmutableArray<DrumHit> Hits(Project project) => project.Song.Drums.Hits.IsDefault ? [] : project.Song.Drums.Hits;

    private static Project WithHits(Project project, ImmutableArray<DrumHit> hits) =>
        WithDrums(project, d => d with { Hits = [.. hits.OrderBy(h => h.At).ThenBy(h => h.VoiceId.Value)] });

    private static Project WithDrums(Project project, Func<Drums, Drums> change) =>
        project with { Song = project.Song with { Drums = change(project.Song.Drums) } };
}
