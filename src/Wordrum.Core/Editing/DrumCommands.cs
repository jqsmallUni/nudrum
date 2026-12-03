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

    /// <summary>Removes a voice, all its hits and its symbol.</summary>
    public static IEditCommand RemoveVoice(DrumVoiceId id) => new EditCommand(
        "Remove drum voice",
        ChangeScope.Drums | ChangeScope.Look,
        project =>
        {
            if (!Kit(project).Any(v => v.Id == id))
                return project;
            project = WithDrums(project, d => d with { Kit = d.Kit.RemoveAll(v => v.Id == id), Hits = Hits(project).RemoveAll(h => h.VoiceId == id) });
            return WithOverlay(project, o => o.Symbols.ContainsKey(id) ? o with { Symbols = o.Symbols.Remove(id) } : o);
        });

    // ---------- The overlay (how hits show on the display) ----------

    /// <summary>Changes how a voice's hits are drawn, starting from its current symbol (its own, or its default).</summary>
    public static IEditCommand SetSymbol(DrumVoiceId id, Func<DrumSymbol, DrumSymbol> change, string name = "Edit drum symbol") => new EditCommand(
        name,
        ChangeScope.Look,
        project =>
        {
            if (Kit(project).FirstOrDefault(v => v.Id == id) is not { } voice)
                return project;
            DrumSymbol current = project.Visualisation.Look.DrumOverlay.SymbolFor(voice, Kit(project)), next = change(current);
            return next == current ? project : WithOverlay(project, o => o with { Symbols = o.Symbols.SetItem(id, next) });
        });

    /// <summary>Puts a voice's symbol back to its default.</summary>
    public static IEditCommand ResetSymbol(DrumVoiceId id) => new EditCommand(
        "Reset drum symbol",
        ChangeScope.Look,
        project => project.Visualisation.Look.DrumOverlay.Symbols.ContainsKey(id)
            ? WithOverlay(project, o => o with { Symbols = o.Symbols.Remove(id) })
            : project);

    /// <summary>
    /// Gives every other voice this voice's animation (lifetime, entrance, pop, spin and leaving with the row), keeping each voice's own symbol,
    /// colour, size and height so the voices stay told apart.
    /// </summary>
    public static IEditCommand CopyAnimationToAll(DrumVoiceId from) => new EditCommand(
        "Copy drum animation to every voice",
        ChangeScope.Look,
        project =>
        {
            ImmutableArray<DrumVoice> kit = Kit(project);
            if (kit.FirstOrDefault(v => v.Id == from) is not { } source)
                return project;
            DrumOverlay overlay = project.Visualisation.Look.DrumOverlay;
            DrumSymbol model = overlay.SymbolFor(source, kit);
            var symbols = overlay.Symbols;
            foreach (DrumVoice voice in kit.Where(v => v.Id != from))
            {
                symbols = symbols.SetItem(voice.Id, overlay.SymbolFor(voice, kit) with
                {
                    LifetimeBeats = model.LifetimeBeats,
                    InVelocityX = model.InVelocityX,
                    InVelocityY = model.InVelocityY,
                    InBeats = model.InBeats,
                    Pop = model.Pop,
                    SpinDegrees = model.SpinDegrees,
                    FadeWithRow = model.FadeWithRow
                });
            }
            return WithOverlay(project, o => o with { Symbols = symbols });
        });

    /// <summary>
    /// Moves hits' overlay symbols <paramref name="rows"/> rows later (positive) or earlier (negative) than where they
    /// are now. Since each row starts left of where the last ended, an earlier row shows the beat further right.
    /// </summary>
    public static IEditCommand MoveHitRows(IReadOnlyCollection<DrumHitId> ids, int rows) => new EditCommand(
        rows < 0 ? "Move drum symbols right" : "Move drum symbols left",
        ChangeScope.Layout,
        project =>
        {
            if (rows == 0 || ids.Count == 0)
                return project;
            var existing = Hits(project).Select(h => h.Id).ToHashSet();
            ImmutableDictionary<DrumHitId, int> moved = DrumRows(project);
            foreach (DrumHitId id in ids.Where(existing.Contains))
            {
                int next = moved.GetValueOrDefault(id) + rows;
                moved = next == 0 ? moved.Remove(id) : moved.SetItem(id, next);
            }
            return WithDrumRows(project, moved);
        });

    /// <summary>Puts hits' overlay symbols back on their default rows.</summary>
    public static IEditCommand ResetHitRows(IReadOnlyCollection<DrumHitId> ids) => new EditCommand(
        "Reset drum symbol rows",
        ChangeScope.Layout,
        project => WithDrumRows(project, DrumRows(project).RemoveRange(ids)));

    /// <summary>Turns the overlay's loop mode on or off (each hit also on every row that shows its beat).</summary>
    public static IEditCommand SetOverlayLoop(bool loop) => new EditCommand(
        loop ? "Loop drum symbols" : "Drum symbols on one row",
        ChangeScope.Look,
        project => project.Visualisation.Look.DrumOverlay.Loop == loop ? project : WithOverlay(project, o => o with { Loop = loop }));

    /// <summary>Shows or hides the drum overlay.</summary>
    public static IEditCommand SetOverlayVisible(bool visible) => new EditCommand(
        visible ? "Show drum overlay" : "Hide drum overlay",
        ChangeScope.Look,
        project => project.Visualisation.Look.DrumOverlay.Visible == visible ? project : WithOverlay(project, o => o with { Visible = visible }));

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

    /// <summary>
    /// Copies a pattern <paramref name="times"/> times, each copy <paramref name="step"/> further on (a negative step
    /// copies to the left). The pattern is the hits <paramref name="ids"/> in the span that starts at
    /// <paramref name="start"/> and is as long as the step; each copy's span is cleared on every voice first, so the
    /// copy replaces what was there. Copies keep their voice and velocity and are manual; anything before the start of
    /// the song is left out.
    /// </summary>
    public static IEditCommand RepeatHits(IReadOnlyCollection<DrumHitId> ids, Tick start, Tick step, int times) => new EditCommand(
        times == 1 ? "Copy drum pattern" : $"Copy drum pattern ×{times}",
        ChangeScope.Drums | ChangeScope.Meta,
        project =>
        {
            if (step == Tick.Zero || times < 1)
                return project;
            var set = ids.ToHashSet();
            ImmutableArray<DrumHit> hits = Hits(project);
            DrumHit[] pattern = [.. hits.Where(h => set.Contains(h.Id))];
            if (pattern.Length == 0)
                return project;
            Tick length = step < Tick.Zero ? -step : step;
            var targets = new List<(Tick From, Tick To)>();
            var copies = new List<DrumHit>();
            for (int k = 1; k <= times; k++)
            {
                Tick from = start + step * k;
                targets.Add((from, from + length));
                foreach (DrumHit hit in pattern)
                {
                    Tick at = hit.At + step * k;
                    if (at < Tick.Zero)
                        continue;
                    project = project.AllocateId(out int id);
                    copies.Add(hit with { Id = new DrumHitId(id), At = at, DetectedSeconds = null, Source = Source.Manual });
                }
            }
            ImmutableArray<DrumHit> kept = hits.RemoveAll(h => targets.Any(t => h.At >= t.From && h.At < t.To));
            return WithHits(project, kept.AddRange(copies));
        });

    /// <summary>
    /// Adds copies of hits (a paste): each on its voice at its tick, with its velocity. A pasted hit replaces a hit of
    /// the same voice at the same tick; hits on voices no longer in the kit, or before the start, are left out.
    /// </summary>
    public static IEditCommand PasteHits(IReadOnlyCollection<(DrumVoiceId Voice, Tick At, float Velocity)> hits) => new EditCommand(
        hits.Count == 1 ? "Paste drum hit" : "Paste drum hits",
        ChangeScope.Drums | ChangeScope.Meta,
        project =>
        {
            var kit = Kit(project).Select(v => v.Id).ToHashSet();
            var pasted = new List<DrumHit>();
            foreach ((DrumVoiceId voice, Tick at, float velocity) in hits.DistinctBy(h => (h.Voice, h.At)))
            {
                if (!kit.Contains(voice) || at < Tick.Zero)
                    continue;
                project = project.AllocateId(out int id);
                pasted.Add(new DrumHit { Id = new DrumHitId(id), VoiceId = voice, At = at, Velocity = Math.Clamp(velocity, 0f, 1f), Source = Source.Manual });
            }
            if (pasted.Count == 0)
                return project;
            var landed = pasted.Select(h => (h.VoiceId, h.At)).ToHashSet();
            return WithHits(project, Hits(project).RemoveAll(h => landed.Contains((h.VoiceId, h.At))).AddRange(pasted));
        });

    /// <summary>Sets the hits' velocity (0..1). Edited hits become manual, so detecting again keeps them.</summary>
    public static IEditCommand SetVelocity(IReadOnlyCollection<DrumHitId> ids, float velocity) => new EditCommand(
        "Set velocity",
        ChangeScope.Drums,
        project =>
        {
            var set = ids.ToHashSet();
            float v = Math.Clamp(velocity, 0f, 1f);
            ImmutableArray<DrumHit> hits = Hits(project);
            return hits.Any(h => set.Contains(h.Id) && h.Velocity != v)
                ? WithHits(project, [.. hits.Select(h => set.Contains(h.Id) ? h with { Velocity = v, Source = Source.Manual } : h)])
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

    /// <summary>
    /// Puts detected hits in (Docs/PLAN.md §7, drum transcription): each on the kit's first voice of its kind, or for a
    /// custom kind (toms, a clap) the custom voice with its name; a voice is added when the kit has none (named as in
    /// the default kit, or with the hit's name). Each lands at the time it was heard snapped to
    /// <paramref name="grid"/>, with the time kept in <see cref="DrumHit.DetectedSeconds"/> so it can be re-quantised.
    /// Earlier detected hits on those voices go; hand-placed and edited hits stay, and a detected hit landing on one is
    /// left out. Needs a beat grid: without one, nothing changes.
    /// </summary>
    public static IEditCommand ApplyDetected(IReadOnlyCollection<(DrumKind Kind, string Name, double Seconds, float Velocity)> hits, DrumGrid grid) => new EditCommand(
        "Detect drums",
        ChangeScope.Drums | ChangeScope.Meta,
        project =>
        {
            TempoMap tempo = project.Song.TempoMap;
            if (!tempo.HasGrid)
                return project;
            // One voice per kind, but per name for custom kinds (toms and cymbals are different lanes).
            static string KeyOf(DrumKind kind, string name) => kind == DrumKind.Custom ? name.Trim().ToLowerInvariant() : kind.ToString();
            var voices = new Dictionary<string, DrumVoiceId>();
            foreach (var (kind, name) in hits.Select(h => (h.Kind, h.Name)).DistinctBy(h => KeyOf(h.Kind, h.Name)).OrderBy(h => h.Kind))
            {
                string key = KeyOf(kind, name);
                DrumVoice? existing = kind == DrumKind.Custom
                    ? Kit(project).FirstOrDefault(v => v.Kind == DrumKind.Custom && KeyOf(v.Kind, v.Name) == key)
                    : Kit(project).FirstOrDefault(v => v.Kind == kind);
                if (existing is not null)
                    voices[key] = existing.Id;
                else
                {
                    string voiceName = kind == DrumKind.Custom ? name.Trim() : DefaultKit.FirstOrDefault(d => d.Kind == kind).Name ?? kind.ToString();
                    project = AddVoiceTo(project, voiceName, kind, out DrumVoiceId id);
                    voices[key] = id;
                }
            }
            var ours = voices.Values.ToHashSet();
            ImmutableArray<DrumHit> kept = Hits(project).RemoveAll(h => h.Source == Source.Auto && ours.Contains(h.VoiceId));
            var taken = kept.Select(h => (h.VoiceId, h.At)).ToHashSet();
            QuantizeGrid q = grid.ToQuantizeGrid();
            var added = new List<DrumHit>();
            foreach ((DrumKind kind, string name, double seconds, float velocity) in hits.OrderBy(h => h.Seconds))
            {
                if (!voices.TryGetValue(KeyOf(kind, name), out DrumVoiceId voice))
                    continue;
                Tick at = q.Quantize(tempo.TickAt(seconds));
                if (at < Tick.Zero || !taken.Add((voice, at)))
                    continue;
                project = project.AllocateId(out int id);
                added.Add(new DrumHit
                {
                    Id = new DrumHitId(id),
                    VoiceId = voice,
                    At = at,
                    Velocity = Math.Clamp(velocity, 0f, 1f),
                    DetectedSeconds = seconds,
                    Source = Source.Auto
                });
            }
            return WithHits(project, kept.AddRange(added));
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

    private static ImmutableDictionary<DrumHitId, int> DrumRows(Project project) =>
        project.Visualisation.Layout.DrumRows ?? ImmutableDictionary<DrumHitId, int>.Empty;

    private static Project WithDrumRows(Project project, ImmutableDictionary<DrumHitId, int> rows) =>
        rows.Count == DrumRows(project).Count && rows.All(r => DrumRows(project).TryGetValue(r.Key, out int v) && v == r.Value)
            ? project
            : project with { Visualisation = project.Visualisation with { Layout = project.Visualisation.Layout with { DrumRows = rows } } };

    private static Project WithOverlay(Project project, Func<DrumOverlay, DrumOverlay> change)
    {
        VisualLook look = project.Visualisation.Look;
        DrumOverlay current = look.DrumOverlay with { Symbols = look.DrumOverlay.Symbols ?? ImmutableDictionary<DrumVoiceId, DrumSymbol>.Empty };
        DrumOverlay next = change(current);
        return next == look.DrumOverlay ? project : project with { Visualisation = project.Visualisation with { Look = look with { DrumOverlay = next } } };
    }

    private static Project WithDrums(Project project, Func<Drums, Drums> change) =>
        project with { Song = project.Song with { Drums = change(project.Song.Drums) } };
}
