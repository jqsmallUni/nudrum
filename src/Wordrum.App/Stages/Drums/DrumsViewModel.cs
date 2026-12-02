using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.Drums;

/// <summary>
/// The Drums page (Docs/PLAN.md §8): the kit, one timeline lane per voice to place hits on, the quantise grid and swing,
/// and the selected hits. Every change is an undoable command.
/// </summary>
public sealed partial class DrumsViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly HashSet<DrumHitId> selected = [];
    private IReadOnlyList<DrumVoiceId> laneOrder = [];

    public DrumsViewModel(ProjectWorkspace workspace, BeatGridViewModel timeline)
    {
        this.workspace = workspace;
        Timeline = timeline;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace)
                selected.Clear();
            if (e.Kind == ChangeKind.Replace || (e.Scope & ChangeScope.Drums) != 0)
                Refresh();
        };
        Refresh();
    }

    public BeatGridViewModel Timeline { get; }

    public bool HasProject => workspace.HasProject;

    private Wordrum.Core.Model.Drums Drums => workspace.Project?.Song.Drums ?? new Wordrum.Core.Model.Drums();

    // ---------- Kit ----------

    /// <summary>The kit's voices, in lane order. Updated in place, so editing one never rebuilds the list.</summary>
    public ObservableCollection<DrumVoiceItem> Voices { get; } = [];

    public bool HasKit => Voices.Count > 0;

    /// <summary>Raised when voices are added or removed, so the timeline can rebuild its lanes.</summary>
    public event EventHandler? KitChanged;

    /// <summary>Raised when the selection changes, so lanes redraw.</summary>
    public event EventHandler? SelectionChanged;

    public IReadOnlyList<DrumVoiceId> LaneOrder => laneOrder;

    public DrumVoice? Voice(DrumVoiceId id) => Drums.Kit.IsDefault ? null : Drums.Kit.FirstOrDefault(v => v.Id == id);

    public IEnumerable<DrumHit> HitsOf(DrumVoiceId voice) => Drums.Hits.IsDefault ? [] : Drums.Hits.Where(h => h.VoiceId == voice);

    [RelayCommand]
    private void AddDefaultKit() => workspace.Execute(DrumCommands.AddDefaultKit());

    [RelayCommand]
    private void AddVoice()
    {
        int n = Voices.Count(v => v.Kind == DrumKind.Custom) + 1;
        workspace.Execute(DrumCommands.AddVoice($"Voice {n}", DrumKind.Custom));
    }

    internal void Execute(IEditCommand command) => workspace.Execute(command);

    // ---------- Grid ----------

    public GridDivision[] Divisions { get; } = Enum.GetValues<GridDivision>();

    public DrumGrid Grid => Drums.Grid;

    public GridDivision Division
    {
        get => Drums.Grid.Division;
        set
        {
            if (value != Drums.Grid.Division)
                workspace.Execute(DrumCommands.SetGrid(Drums.Grid with { Division = value }));
        }
    }

    /// <summary>Swing in percent: 0 straight, about 67 a triplet feel, 100 dotted.</summary>
    public decimal SwingPercent
    {
        get => Math.Round((decimal)Drums.Grid.Swing * 100, 1);
        set => workspace.Execute(DrumCommands.SetGrid(Drums.Grid with { Swing = Math.Clamp((double)value / 100, 0, 1) }));
    }

    /// <summary>The grid position nearest a tick (with swing).</summary>
    public Tick Snap(Tick tick) => Drums.Grid.ToQuantizeGrid().Quantize(tick);

    [RelayCommand]
    private void QuantizeAll() => workspace.Execute(DrumCommands.Quantize(Drums.Grid));

    // ---------- Selection ----------

    public IReadOnlySet<DrumHitId> Selected => selected;

    public bool HasSelection => selected.Count > 0;

    public string SelectionText => selected.Count switch
    {
        0 => "Click a lane to add a hit; click a hit to select it, or drag across the lanes to select every hit in between.",
        1 => "1 hit selected.",
        _ => $"{selected.Count} hits selected."
    };

    /// <summary>The selected hits' velocity in percent (the first one's, when they differ).</summary>
    public decimal VelocityPercent
    {
        get => Drums.Hits.IsDefault ? 100 : (decimal)Math.Round((Drums.Hits.FirstOrDefault(h => selected.Contains(h.Id))?.Velocity ?? 1f) * 100);
        set
        {
            if (selected.Count > 0)
                workspace.Execute(DrumCommands.SetVelocity([.. selected], (float)value / 100f));
        }
    }

    /// <summary>Selects a hit; with <paramref name="extend"/> it's added to (or taken out of) the selection.</summary>
    public void Select(DrumHitId hit, bool extend)
    {
        if (!extend)
            selected.Clear();
        if (extend && selected.Contains(hit))
            selected.Remove(hit);
        else
            selected.Add(hit);
        OnSelectionChanged();
    }

    public void ClearSelection()
    {
        if (selected.Count == 0)
            return;
        selected.Clear();
        OnSelectionChanged();
    }

    /// <summary>Adds a hit on a voice (snapped to the grid unless <paramref name="snap"/> is off) and selects it.</summary>
    public void AddHitAt(DrumVoiceId voice, Tick at, bool snap)
    {
        Tick tick = Tick.Max(Tick.Zero, snap ? Snap(at) : at);
        if (!workspace.Execute(DrumCommands.AddHit(voice, tick)))
            return;
        if (HitsOf(voice).FirstOrDefault(h => h.At == tick) is { } added)
            Select(added.Id, extend: false);
    }

    [RelayCommand]
    public void DeleteSelection()
    {
        if (selected.Count == 0)
            return;
        workspace.Execute(DrumCommands.RemoveHits([.. selected]));
        ClearSelection();
    }

    [RelayCommand]
    private void QuantizeSelection()
    {
        if (selected.Count > 0)
            workspace.Execute(DrumCommands.Quantize(Drums.Grid, [.. selected]));
    }

    /// <summary>
    /// Selects every hit, on every voice, from <paramref name="from"/> to <paramref name="to"/> (either way round); with
    /// <paramref name="extend"/> they're added to the selection.
    /// </summary>
    public void SelectRange(Tick from, Tick to, bool extend)
    {
        (Tick start, Tick end) = from <= to ? (from, to) : (to, from);
        if (!extend)
            selected.Clear();
        foreach (DrumHit hit in Drums.Hits.IsDefault ? [] : Drums.Hits)
            if (hit.At >= start && hit.At <= end)
                selected.Add(hit.Id);
        OnSelectionChanged();
    }

    /// <summary>The time range being dragged out on a lane, drawn across every lane; null when not dragging.</summary>
    public (Tick From, Tick To)? RangePreview { get; set; }

    // ---------- Copy and paste ----------

    /// <summary>The copied hits: voice, offset from the earliest copied hit, and velocity.</summary>
    private (DrumVoiceId Voice, Tick Offset, float Velocity)[] clipboard = [];

    public bool CanPaste => clipboard.Length > 0;

    /// <summary>Copies the selected hits (Ctrl+C). Returns false when nothing is selected.</summary>
    public bool CopySelection()
    {
        DrumHit[] hits = Drums.Hits.IsDefault ? [] : [.. Drums.Hits.Where(h => selected.Contains(h.Id))];
        if (hits.Length == 0)
            return false;
        Tick first = hits.Min(h => h.At);
        clipboard = [.. hits.Select(h => (h.VoiceId, h.At - first, h.Velocity))];
        OnPropertyChanged(nameof(CanPaste));
        return true;
    }

    /// <summary>
    /// Pastes the copied hits (Ctrl+V) with the earliest one at the start of the grid step the playhead is in, keeping
    /// their spacing, and selects them. Returns false when there's nothing to paste or no beat grid.
    /// </summary>
    public bool Paste()
    {
        if (clipboard.Length == 0 || workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
            return false;
        Tick at = Tick.Max(Tick.Zero, Drums.Grid.ToQuantizeGrid().Floor(map.TickAt(workspace.Transport.PositionSeconds)));
        var hits = clipboard.Select(c => (c.Voice, At: at + c.Offset, c.Velocity)).ToArray();
        if (!workspace.Execute(DrumCommands.PasteHits(hits)))
            return false;
        var landing = hits.Select(h => (h.Voice, h.At)).ToHashSet();
        selected.Clear();
        foreach (DrumHit hit in Drums.Hits.IsDefault ? [] : Drums.Hits)
            if (landing.Contains((hit.VoiceId, hit.At)))
                selected.Add(hit.Id);
        OnSelectionChanged();
        return true;
    }

    // ---------- Repeat ----------

    /// <summary>
    /// The whole bars the selected hits span, as (start, length), or null without a selection or beat grid. This is the
    /// pattern the copy buttons repeat, and the distance each copy moves.
    /// </summary>
    public (Tick Start, Tick Length, int FirstBar, int LastBar)? Pattern
    {
        get
        {
            if (selected.Count == 0 || workspace.Project?.Song.TempoMap is not { HasGrid: true } map || Drums.Hits.IsDefault)
                return null;
            Tick[] ticks = [.. Drums.Hits.Where(h => selected.Contains(h.Id)).Select(h => h.At)];
            if (ticks.Length == 0)
                return null;
            int firstBar = map.BarAt(ticks.Min()).Bar, lastBar = map.BarAt(ticks.Max()).Bar;
            int startBeat = map.FirstBeatOfBar(firstBar);
            return (Tick.FromBeats(startBeat), Tick.FromBeats(map.FirstBeatOfBar(lastBar + 1) - startBeat), firstBar, lastBar);
        }
    }

    public string PatternText => Pattern is not { } p
        ? "Select hits to repeat them. The pattern is the whole bars they span."
        : p.FirstBar == p.LastBar
            ? $"Pattern: bar {p.FirstBar} (1 bar)."
            : $"Pattern: bars {p.FirstBar}–{p.LastBar} ({p.LastBar - p.FirstBar + 1} bars).";

    /// <summary>How many copies one press of a copy button makes.</summary>
    [ObservableProperty]
    private decimal repeatTimes = 1;

    [RelayCommand]
    private void CopyLeft() => Repeat(-1);

    [RelayCommand]
    private void CopyRight() => Repeat(1);

    /// <summary>
    /// Copies the selected pattern <see cref="RepeatTimes"/> times to one side, then selects the furthest copy, so the
    /// next press carries on from there.
    /// </summary>
    private void Repeat(int direction)
    {
        if (Pattern is not { } pattern)
            return;
        int times = Math.Max(1, (int)RepeatTimes);
        Tick step = pattern.Length * direction;
        Tick shift = step * times;
        var landing = Drums.Hits.Where(h => selected.Contains(h.Id)).Select(h => (h.VoiceId, At: h.At + shift)).ToHashSet();
        if (!workspace.Execute(DrumCommands.RepeatHits([.. selected], pattern.Start, step, times)))
            return;
        selected.Clear();
        foreach (DrumHit hit in Drums.Hits.IsDefault ? [] : Drums.Hits)
            if (landing.Contains((hit.VoiceId, hit.At)))
                selected.Add(hit.Id);
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(VelocityPercent));
        OnPropertyChanged(nameof(PatternText));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------- Refresh ----------

    private void Refresh()
    {
        Wordrum.Core.Model.Drums drums = Drums;
        DrumVoice[] kit = drums.Kit.IsDefaultOrEmpty ? [] : [.. drums.Kit];
        for (int i = 0; i < kit.Length; i++)
        {
            int hits = drums.Hits.IsDefault ? 0 : drums.Hits.Count(h => h.VoiceId == kit[i].Id);
            if (i < Voices.Count)
                Voices[i].Update(kit[i], hits);
            else
                Voices.Add(new DrumVoiceItem(this, kit[i], hits));
        }
        while (Voices.Count > kit.Length)
            Voices.RemoveAt(Voices.Count - 1);

        // Hits that no longer exist leave the selection.
        var existing = drums.Hits.IsDefault ? [] : drums.Hits.Select(h => h.Id).ToHashSet();
        if (selected.RemoveWhere(id => !existing.Contains(id)) > 0)
            OnSelectionChanged();

        IReadOnlyList<DrumVoiceId> order = [.. kit.Select(v => v.Id)];
        bool kitChanged = !order.SequenceEqual(laneOrder);
        laneOrder = order;
        OnPropertyChanged(nameof(HasKit));
        OnPropertyChanged(nameof(Division));
        OnPropertyChanged(nameof(SwingPercent));
        OnPropertyChanged(nameof(VelocityPercent));
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(PatternText));
        if (kitChanged)
            KitChanged?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One voice of the kit in the inspector: its name, colour and hit count.</summary>
public sealed partial class DrumVoiceItem : ObservableObject
{
    private readonly DrumsViewModel owner;
    private DrumVoice voice;

    public DrumVoiceItem(DrumsViewModel owner, DrumVoice voice, int hits)
    {
        this.owner = owner;
        this.voice = voice;
        HitCount = hits;
    }

    public DrumVoiceId Id => voice.Id;
    public DrumKind Kind => voice.Kind;

    public string Name
    {
        get => voice.Name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Trim() != voice.Name)
                owner.Execute(DrumCommands.UpdateVoice(voice.Id, v => v with { Name = value.Trim() }, "Rename drum voice"));
        }
    }

    public string Colour
    {
        get => voice.Colour;
        set
        {
            if (Avalonia.Media.Color.TryParse(value, out _) && value != voice.Colour)
                owner.Execute(DrumCommands.UpdateVoice(voice.Id, v => v with { Colour = value }, "Set drum colour"));
            else
                OnPropertyChanged();
        }
    }

    [ObservableProperty]
    private int hitCount;

    public string HitText => HitCount == 1 ? "1 hit" : $"{HitCount} hits";

    partial void OnHitCountChanged(int value) => OnPropertyChanged(nameof(HitText));

    [RelayCommand]
    private void Remove() => owner.Execute(DrumCommands.RemoveVoice(voice.Id));

    internal void Update(DrumVoice next, int hits)
    {
        DrumVoice old = voice;
        voice = next;
        HitCount = hits;
        if (old.Name != next.Name)
            OnPropertyChanged(nameof(Name));
        if (old.Colour != next.Colour)
            OnPropertyChanged(nameof(Colour));
        if (old.Id != next.Id)
            OnPropertyChanged(string.Empty);
    }
}
