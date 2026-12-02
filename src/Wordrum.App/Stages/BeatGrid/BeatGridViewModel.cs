using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Analysis.Beats;
using Wordrum.App.Controls.Timeline;
using Wordrum.App.Workspace;
using Wordrum.Audio;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Platform;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.BeatGrid;

/// <summary>
/// The Beat map stage. The grid is a list of beat sections (each with a downbeat, tempo, time signature and bars),
/// edited in the inspector or by dragging beats on the timeline; verses are marked on top of it in bars.
/// </summary>
public sealed partial class BeatGridViewModel : ObservableObject, ITimelineHost
{
    private const int DefaultVerseBars = 8;

    private readonly TapTempo tapTempo = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTapsCommand))]
    private bool hasTapEstimate;

    [ObservableProperty]
    private bool hasBeatGrid;

    [ObservableProperty]
    private SectionItemViewModel? selectedItem;

    private SectionId? selectedSection;

    public BeatGridViewModel(ProjectWorkspace workspace)
    {
        Workspace = workspace;
        workspace.ProjectChanged += (_, e) => OnProjectChanged(e.Scope);
        OnProjectChanged(ChangeScope.All);
    }

    public ProjectWorkspace Workspace { get; }

    // ---------- Beat detection (Docs/PLAN.md §7) ----------

    // The expensive part of detection, kept so another tempo or downbeat is instant. Belongs to one decoded file.
    private BeatDetector.BeatAnalysis? beatAnalysis;
    private DecodedAudio? analysedAudio;
    private double stemOffsetSeconds;
    private double detectedBpm;
    private int downbeatShift;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DetectBeatsCommand))]
    private bool isDetecting;

    [ObservableProperty]
    private double detectionProgress;

    /// <summary>What detection found, shown above the beat sections; null before the first run.</summary>
    [ObservableProperty]
    private string? detectionSummary;

    [ObservableProperty]
    private bool hasDetection;

    /// <summary>When on, applying a detected grid leaves manual sections alone and fills only around them.</summary>
    [ObservableProperty]
    private bool keepManualSections;

    [ObservableProperty]
    private bool hasTempoChoices;

    /// <summary>Other tempos the music could be at, as buttons.</summary>
    public ObservableCollection<TempoChoice> TempoChoices { get; } = [];

    /// <summary>
    /// Finds the beat grid from the drum stem when there is one, otherwise the mix, and applies it as one undoable edit
    /// that replaces automatic sections only.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDetectBeats))]
    private async Task DetectBeatsAsync()
    {
        LoadedStem? drums = Workspace.Stem(StemKind.Drums);
        DecodedAudio? source = drums?.Audio ?? Workspace.Audio;
        if (source is null)
        {
            Workspace.Report("Import the song's audio first.");
            return;
        }

        IsDetecting = true;
        DetectionProgress = 0;
        Workspace.Report(drums is null ? "Detecting beats in the mix…" : "Detecting beats in the drum stem…");
        try
        {
            var progress = new Progress<double>(p => DetectionProgress = p);
            ICacheStore cache = Workspace.Cache;
            string? hash = Workspace.ContentHashOf(drums is null ? null : StemKind.Drums);
            BeatDetector.BeatAnalysis analysis = await Workspace.BackgroundRunner.RunAsync(work => BeatDetector.AnalyseAsync(source, work, cache, hash), progress);
            beatAnalysis = analysis;
            analysedAudio = source;
            stemOffsetSeconds = drums?.OffsetSeconds ?? 0;
            downbeatShift = 0;
            ApplyDetection(null, "Detect beats");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Workspace.Report($"Beat detection failed: {e.Message}");
        }
        finally
        {
            IsDetecting = false;
        }
    }

    private bool CanDetectBeats() => !IsDetecting;

    [RelayCommand]
    private void HalfTempo() => ApplyNewTempo(detectedBpm / 2, "Detect beats: half time");

    [RelayCommand]
    private void DoubleTempo() => ApplyNewTempo(detectedBpm * 2, "Detect beats: double time");

    [RelayCommand]
    private void UseTempo(TempoChoice choice) => ApplyNewTempo(choice.Bpm, $"Detect beats at {choice.Bpm:0.#} BPM");

    // A downbeat correction made at one tempo means nothing at another, so it starts again from the detected downbeat.
    private void ApplyNewTempo(double bpm, string name)
    {
        downbeatShift = 0;
        ApplyDetection(bpm, name);
    }

    /// <summary>Moves every detected downbeat one beat earlier.</summary>
    [RelayCommand]
    private void DownbeatEarlier() => ShiftDownbeat(+1);

    /// <summary>Moves every detected downbeat one beat later.</summary>
    [RelayCommand]
    private void DownbeatLater() => ShiftDownbeat(-1);

    // The fitted grid's downbeat is beat `phase` of the run, so a later downbeat is a larger phase. Earlier means the
    // bar line moves back one beat: the previous phase.
    private void ShiftDownbeat(int beatsEarlier)
    {
        downbeatShift -= beatsEarlier;
        ApplyDetection(detectedBpm, beatsEarlier > 0 ? "Move detected downbeats earlier" : "Move detected downbeats later");
    }

    /// <summary>Re-runs the cheap part of detection at <paramref name="bpm"/> (the best guess when null) and applies it.</summary>
    internal void ApplyDetection(double? bpm, string name)
    {
        if (beatAnalysis is null || !ReferenceEquals(analysedAudio, Workspace.Stem(StemKind.Drums)?.Audio ?? Workspace.Audio))
        {
            ResetDetection();
            Workspace.Report("The audio changed since beats were detected. Detect them again.");
            return;
        }
        if (bpm is { } wanted && (wanted < TempoEstimator.MinimumBpm || wanted > TempoEstimator.MaximumBpm))
        {
            Workspace.Report($"{wanted:0.#} BPM is outside what the beat tracker follows ({TempoEstimator.MinimumBpm:0}–{TempoEstimator.MaximumBpm:0}).");
            return;
        }

        int numerator = TempoMap is { HasGrid: true } map ? map.Sections[0].Numerator : Wordrum.Core.Time.TempoMap.DefaultNumerator;
        BeatGridProposal proposal = BeatDetector.Propose(beatAnalysis, bpm, numerator, downbeatShift);
        if (proposal.IsEmpty)
        {
            DetectionSummary = "No steady beat was found. Try another tempo, or tap the tempo instead.";
            HasDetection = true;
            Workspace.Report(DetectionSummary);
            return;
        }

        detectedBpm = proposal.Bpm;
        var sections = proposal.Sections.Select(s => s with { DownbeatSeconds = s.DownbeatSeconds - stemOffsetSeconds }).ToList();
        int manual = KeepManualSections ? TempoMap?.Sections.Count(s => s.Source == Wordrum.Core.Source.Manual) ?? 0 : 0;
        bool changed = Execute(TempoMapCommands.ApplyDetected(sections, KeepManualSections, name));

        string tempo = sections.Count == 1
            ? $"{proposal.Bpm:0.00} BPM"
            : $"{sections.Count} sections, mostly {proposal.Bpm:0.00} BPM";
        DetectionSummary = $"Detected {tempo}." + (manual > 0 ? $" Kept your {manual} manual section{(manual == 1 ? "" : "s")}." : "");
        HasDetection = true;
        SyncTempoChoices(proposal);
        Workspace.Report(changed
            ? $"{DetectionSummary} Check bar 1 lands on the downbeat; the buttons under Detect beats try other tempos and downbeats."
            : $"{DetectionSummary} The grid already matched.");
    }

    private void SyncTempoChoices(BeatGridProposal proposal)
    {
        TempoChoices.Clear();
        foreach (TempoCandidate candidate in proposal.Candidates.Take(4))
        {
            if (Math.Abs(Math.Log2(candidate.Bpm / proposal.Bpm)) < 0.02)
                continue; // the tempo in use
            TempoChoices.Add(new TempoChoice(candidate.Bpm, $"{candidate.Bpm:0.#}"));
        }
        HasTempoChoices = TempoChoices.Count > 0;
    }

    private void ResetDetection()
    {
        beatAnalysis = null;
        analysedAudio = null;
        HasDetection = false;
        DetectionSummary = null;
        TempoChoices.Clear();
        HasTempoChoices = false;
    }

    public TimelineViewport Viewport { get; } = new();

    /// <summary>The verses (stored as song sections).</summary>
    public ObservableCollection<SectionItemViewModel> Sections { get; } = [];

    public ObservableCollection<BeatSectionItemViewModel> BeatSections { get; } = [];

    public event EventHandler<ChangeScope>? Changed;

    public Project? Project => Workspace.Project;

    public DecodedAudio? Audio => Workspace.Audio;

    public PeakPyramid? Peaks => Workspace.Peaks;

    public LoadedStem? Stem(StemKind kind) => Workspace.Stem(kind);

    public double DurationSeconds => Workspace.Audio?.DurationSeconds ?? Workspace.Project?.Song.Audio?.DurationSeconds ?? 0;

    public SectionId? SelectedSection
    {
        get => selectedSection;
        set
        {
            if (selectedSection == value)
                return;
            selectedSection = value;
            SelectedItem = Sections.FirstOrDefault(s => s.Id == value);
            Changed?.Invoke(this, ChangeScope.Sections);
        }
    }

    partial void OnSelectedItemChanged(SectionItemViewModel? value) => SelectedSection = value?.Id;

    public bool Execute(IEditCommand command) => Workspace.Execute(command);

    public void Seek(double seconds) => Workspace.Transport.Seek(seconds);

    [RelayCommand]
    public void Tap()
    {
        tapTempo.Tap(Workspace.Transport.PositionSeconds);
        if (tapTempo.Estimate() is { } estimate)
        {
            HasTapEstimate = true;
            Workspace.Report($"{estimate.TapCount} taps · {estimate.Bpm:0.0} BPM. Apply them to a beat section: it takes this tempo and keeps its downbeat.");
        }
        else
        {
            HasTapEstimate = false;
            Workspace.Report($"{tapTempo.Count} of {TapTempo.MinimumTaps} taps…");
        }
    }

    /// <summary>Applies the tapped tempo to the section the taps were in (or the first), keeping its downbeat.</summary>
    [RelayCommand(CanExecute = nameof(HasTapEstimate))]
    private void ApplyTaps()
    {
        if (tapTempo.Estimate() is { } estimate && TempoMap is { } map)
            ApplyTapsTo(Math.Max(0, map.NearestSectionIndex(estimate.FirstBeatSeconds)));
    }

    internal void ApplyTapsTo(int index)
    {
        if (tapTempo.Estimate() is not { } estimate)
        {
            Workspace.Report($"Tap at least {TapTempo.MinimumTaps} times while the song plays first.");
            return;
        }
        if (TempoMap is not { HasGrid: true })
        {
            Execute(TempoMapCommands.Generate(estimate.Bpm, estimate.FirstBeatSeconds, DurationSeconds));
            Workspace.Report($"Grid built at {estimate.Bpm:0.00} BPM with bar 1 on your first tap.");
        }
        else if (TryUpdateBeatSection(index, s => s with { BeatSeconds = 60 / estimate.Bpm }, "Apply tapped tempo"))
        {
            Workspace.Report($"Beat section {index + 1} set to {estimate.Bpm:0.00} BPM, keeping its downbeat.");
        }
        tapTempo.Reset();
        HasTapEstimate = false;
    }

    /// <summary>Applies an edit to one beat section, or explains why it can't be (e.g. sections would overlap).</summary>
    internal bool TryUpdateBeatSection(int index, Func<BeatSection, BeatSection> change, string name)
    {
        if (TempoMap is not { } map || index < 0 || index >= map.Sections.Length)
            return false;

        if (TempoMapCommands.Check(map, m => m.WithSection(index, change(m.Sections[index]))) is { } problem)
        {
            Reject(problem);
            return false;
        }
        Execute(TempoMapCommands.UpdateSection(index, change, name));
        return true;
    }

    /// <summary>Shows why an edit was refused and puts the cards back to the project's values.</summary>
    internal void Reject(string message)
    {
        Workspace.Report(message);
        SyncBeatSections();
    }

    /// <summary>
    /// Adds a beat section at the playhead when it's outside every section (before the first or in a gap) and a whole bar
    /// fits there, otherwise where the last one ends; with no grid, one section covering the song.
    /// </summary>
    [RelayCommand]
    private void AddBeatSection()
    {
        if (TempoMap is not { HasGrid: true } map)
        {
            Execute(TempoMapCommands.Generate(TempoMap.DefaultBpm, 0, DurationSeconds > 0 ? DurationSeconds : 16));
            return;
        }

        double playhead = Workspace.Transport.PositionSeconds;
        bool outside = map.SectionIndexAtSeconds(playhead) < 0 && playhead < map.Sections[^1].EndSeconds;
        if (!outside || !Execute(TempoMapCommands.AddSectionAt(playhead)))
            Execute(TempoMapCommands.AddSection());
    }

    internal void InsertBeatSectionBefore(int index)
    {
        if (!Execute(TempoMapCommands.InsertSectionBefore(index)))
            Workspace.Report(index == 0
                ? "There isn't room for a whole bar before the first section's downbeat."
                : "There isn't room for a whole bar between these two sections.");
    }

    internal void DeleteBeatSection(int index) => Execute(TempoMapCommands.RemoveSection(index));

    [RelayCommand]
    private void AddSectionAtPlayhead()
    {
        if (Project is not { } project || !HasBeatGrid)
            return;

        TempoMap map = project.Song.TempoMap;
        int bar = Math.Max(1, map.BarAt(map.TickAt(Workspace.Transport.PositionSeconds)).Bar);
        int verses = project.Song.Sections.Count(s => s.Name.StartsWith("Verse", StringComparison.OrdinalIgnoreCase));
        if (Execute(ProjectCommands.AddSection($"Verse {verses + 1}",
                Tick.FromBeats(map.FirstBeatOfBar(bar)),
                Tick.FromBeats(map.FirstBeatOfBar(bar + DefaultVerseBars)))))
        {
            SelectedSection = Workspace.Project!.Song.Sections.MaxBy(s => s.Id.Value)?.Id;
        }
    }

    internal void UpdateSection(SectionId id, Func<Section, Section> update, string name) =>
        Execute(ProjectCommands.UpdateSection(id, update, name));

    internal void DeleteSection(SectionId id) => Execute(ProjectCommands.DeleteSection(id));

    internal TempoMap? TempoMap => Project?.Song.TempoMap;

    private void OnProjectChanged(ChangeScope scope)
    {
        HasBeatGrid = Project?.Song.TempoMap.HasGrid == true;
        SyncBeatSections();
        SyncSections();
        OnPropertyChanged(nameof(DurationSeconds));
        Changed?.Invoke(this, scope);
    }

    // Updates cards in place so a text box being edited keeps its focus.
    private void SyncBeatSections()
    {
        TempoMap map = Project?.Song.TempoMap ?? new TempoMap();
        int count = map.HasGrid ? map.Sections.Length : 0;
        while (BeatSections.Count > count)
            BeatSections.RemoveAt(BeatSections.Count - 1);
        while (BeatSections.Count < count)
            BeatSections.Add(new BeatSectionItemViewModel(this));
        for (int i = 0; i < count; i++)
            BeatSections[i].Sync(i, map);
    }

    // Updates rows in place so a text box being edited keeps its focus.
    private void SyncSections()
    {
        var sections = Project?.Song.Sections ?? [];
        for (int i = Sections.Count - 1; i >= 0; i--)
        {
            if (!sections.Any(s => s.Id == Sections[i].Id))
                Sections.RemoveAt(i);
        }

        for (int i = 0; i < sections.Length; i++)
        {
            SectionItemViewModel? item = Sections.FirstOrDefault(s => s.Id == sections[i].Id);
            if (item is null)
            {
                item = new SectionItemViewModel(this, sections[i].Id);
                Sections.Insert(Math.Min(i, Sections.Count), item);
            }
            else if (Sections.IndexOf(item) != i)
            {
                Sections.Move(Sections.IndexOf(item), i);
            }
            item.Sync(sections[i], Project!.Song.TempoMap);
        }

        if (selectedSection is { } selected && !sections.Any(s => s.Id == selected))
            SelectedSection = null;
    }
}

/// <summary>A tempo to try, shown as a button after detection.</summary>
public sealed record TempoChoice(double Bpm, string Label);
