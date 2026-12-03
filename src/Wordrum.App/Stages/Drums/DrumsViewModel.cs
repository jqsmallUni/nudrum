using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Analysis.Drums;
using Wordrum.Audio;
using Wordrum.App.Platform;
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
        Detectors = [.. workspace.DrumTranscribers.Select(t => new DrumTranscriberItem(t))];
        selectedDetector = Detectors.FirstOrDefault(d => d.Transcriber.IsAvailable) ?? Detectors[^1];
        followPattern = selectedDetector.Transcriber.FollowPatternByDefault;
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

    // ---------- Detection ----------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DetectDrumsCommand))]
    private bool isDetecting;

    [ObservableProperty]
    private double detectionProgress;

    /// <summary>The detectors to pick from: the platform's trained models, then the built-in one.</summary>
    public IReadOnlyList<DrumTranscriberItem> Detectors { get; }

    /// <summary>The detector Detect drums uses: the first available one until the user picks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetectorText), nameof(DetectorIsNonCommercial))]
    private DrumTranscriberItem selectedDetector;

    partial void OnSelectedDetectorChanged(DrumTranscriberItem value) => FollowPattern = value.Transcriber.FollowPatternByDefault;

    /// <summary>What the picked detector is, its licence, and how to set it up when it isn't available.</summary>
    public string DetectorText
    {
        get
        {
            IDrumTranscriber t = SelectedDetector.Transcriber;
            return $"{t.Info.Description} Licence: {t.Info.Licence}." + (t.IsAvailable ? "" : $" Not available: {t.Status}");
        }
    }

    /// <summary>True when the picked detector's model may not be used commercially (shown as a warning).</summary>
    public bool DetectorIsNonCommercial => !SelectedDetector.Transcriber.Info.CommercialUseAllowed;

    /// <summary>
    /// When on, Detect drums keeps only the hits that fit the beat's repeating pattern (<see cref="DrumPattern"/>); off,
    /// it keeps every hit it hears, fills and bleed alike. Each detector sets its own default when picked.
    /// </summary>
    [ObservableProperty]
    private bool followPattern = true;

    /// <summary>
    /// Finds drum hits in the drum stem (or the mix when there is none) with the picked detector and puts them on the
    /// grid as one undoable edit (<see cref="DrumCommands.ApplyDetected"/>): earlier detected hits are replaced,
    /// hand-placed and edited ones kept.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDetectDrums))]
    private async Task DetectDrumsAsync()
    {
        IDrumTranscriber detector = SelectedDetector.Transcriber;
        LoadedStem? stem = workspace.Stem(StemKind.Drums);
        DecodedAudio? source = stem?.Audio ?? workspace.Audio;
        if (source is null)
        {
            workspace.Report("Import the song's audio first.");
            return;
        }
        if (workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
        {
            workspace.Report("Set up the beat grid first (Beat map page): detected hits are placed on it.");
            return;
        }
        if (!detector.IsAvailable)
        {
            workspace.Report(detector.Status);
            return;
        }

        IsDetecting = true;
        DetectionProgress = 0;
        string from = stem is null ? "the mix" : "the drum stem";
        workspace.Report($"Detecting drums in {from} with {detector.Info.Name}…" + (detector.Info.ReportsProgress ? "" : " (this can take a minute)"));
        try
        {
            var progress = new Progress<double>(p => DetectionProgress = p);
            var context = new DrumTranscriptionContext(workspace.BackgroundRunner, workspace.Cache, workspace.ContentHashOf(stem is null ? null : StemKind.Drums));
            IReadOnlyList<DetectedHit> found = [.. (await detector.TranscribeAsync(source, context, progress)).Where(h => DrumsUsed.Contains(h.Drum))];

            double offset = stem?.OffsetSeconds ?? 0; // the stem's sound at t + offset is the mix's at t
            int heard = found.Count;
            if (FollowPattern)
                found = DrumPattern.Keep(found, seconds =>
                {
                    // The nearest 16th first, so a hit just before a bar line counts as the next bar's first 16th.
                    long sixteenth = (long)Math.Round(map.TickAt(seconds - offset).Value / (Tick.PerBeat / 4.0));
                    if (sixteenth < 0)
                        return null;
                    BarPosition at = map.BarAt(new Tick(sixteenth * (Tick.PerBeat / 4)));
                    return (at.Bar, (int)((at.BeatInBar * Tick.PerBeat + at.TickInBeat) / (Tick.PerBeat / 4)));
                });
            (DrumKind, string, double, float)[] hits = [.. found.Select(h =>
            {
                var (kind, name) = VoiceOf(h.Drum);
                return (kind, name, h.Seconds - offset, h.Velocity);
            })];
            int manual = Drums.Hits.IsDefault ? 0 : Drums.Hits.Count(h => h.Source == Wordrum.Core.Source.Manual);
            workspace.Execute(DrumCommands.ApplyDetected(hits, Drums.Grid));

            var counts = Drums.Hits.Where(h => h.Source == Wordrum.Core.Source.Auto)
                .GroupBy(h => Voice(h.VoiceId)?.Name ?? "?")
                .Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}");
            workspace.Report($"Detected {string.Join(", ", counts)} in {from} with {detector.Info.Name}, "
                + $"snapped to the {Drums.Grid.Division.ToString().ToLowerInvariant()} grid."
                + (FollowPattern && heard > found.Count ? $" {heard - found.Count} more that didn't fit the beat's pattern were left out." : "")
                + (manual > 0 ? $" Your {manual} hand-placed or edited hit{(manual == 1 ? " was" : "s were")} kept." : "")
                + " Check them by ear. Undo removes them."
                + (stem is null ? " A drum stem (Project page, Stems) detects far better than the mix." : ""));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            workspace.Report($"Drum detection failed: {e.Message}");
        }
        finally
        {
            IsDetecting = false;
        }
    }

    private bool CanDetectDrums() => !IsDetecting;

    /// <summary>
    /// The drums detection puts in the kit. Only kick, snare and hi-hat for now; models also find toms, cymbals (and
    /// later claps), which <see cref="VoiceOf"/> already places on their own lanes, so adding them here is all it takes.
    /// </summary>
    public static readonly IReadOnlySet<DetectedDrum> DrumsUsed = new HashSet<DetectedDrum> { DetectedDrum.Kick, DetectedDrum.Snare, DetectedDrum.HiHat };

    /// <summary>The kit voice a detected drum goes on: the kit's kick, snare or hi-hat, or a custom voice by name.</summary>
    private static (DrumKind Kind, string Name) VoiceOf(DetectedDrum drum) => drum switch
    {
        DetectedDrum.Kick => (DrumKind.Kick, "Kick"),
        DetectedDrum.Snare => (DrumKind.Snare, "Snare"),
        DetectedDrum.HiHat => (DrumKind.HiHat, "Hi-hat"),
        DetectedDrum.Tom => (DrumKind.Custom, "Toms"),
        DetectedDrum.Cymbal => (DrumKind.Custom, "Cymbals"),
        _ => (DrumKind.Custom, "Clap")
    };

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

/// <summary>A detector in the Drums page's picker.</summary>
public sealed class DrumTranscriberItem(IDrumTranscriber transcriber)
{
    public IDrumTranscriber Transcriber { get; } = transcriber;

    public string Title => Transcriber.Info.Name + (Transcriber.IsAvailable ? "" : " (not set up)")
        + (Transcriber.Info.CommercialUseAllowed ? "" : " · non-commercial");

    public override string ToString() => Title;
}
