using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Controls.Timeline;
using Wordrum.App.Workspace;
using Wordrum.Audio;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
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
