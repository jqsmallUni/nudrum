using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Platform;
using Wordrum.App.Shell;
using Wordrum.App.Stages;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Workspace;
using Wordrum.Core.Time;

namespace Wordrum.App;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly Dictionary<AppPage, object> pages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageViewModel))]
    private AppPage currentPage = AppPage.BeatMap;

    public MainViewModel(IPlatform platform)
    {
        Workspace = new ProjectWorkspace(platform);
        ProjectStage = new ProjectStageViewModel(Workspace);
        BeatGrid = new BeatGridViewModel(Workspace);
        pages = new()
        {
            [AppPage.BeatMap] = BeatGrid,
            [AppPage.Syllables] = new TranscribePage("Syllables",
                "Syllable transcription arrives in Phase 4: type or paste the lyrics, split them into syllables, then place each syllable's onset and length on this timeline.", BeatGrid),
            [AppPage.Drums] = new TranscribePage("Drums",
                "Drum transcription arrives in Phase 6: kick, snare and hi-hat lanes on this timeline, with quantise and swing.", BeatGrid),
            [AppPage.Lyrics] = new VisualisePage("Lyrics",
                "The verse display arrives in Phase 2. This panel will edit the selected syllable: timing, sound, rhyme group, style and transition.", BeatGrid),
            [AppPage.Ruler] = new VisualisePage("Ruler",
                "Ruler keyframes (screen width, loop width, placement) arrive with the verse display in Phase 2.", BeatGrid),
            [AppPage.DrumEffects] = new VisualisePage("Drum effects",
                "Drum hit effects arrive in Phase 6, once drums are transcribed.", BeatGrid),
            [AppPage.Background] = new VisualisePage("Background",
                "Background, canvas size and default typography arrive with the verse display in Phase 2.", BeatGrid),
            [AppPage.Settings] = ProjectStage,
            [AppPage.Debug] = new DebugPage(),
            [AppPage.LegacyDisplay] = new LegacyDisplayPage(),
        };

        Workspace.Transport.PropertyChanged += OnTransportChanged;
        Workspace.ProjectChanged += (_, _) => OnPositionChanged();
        Workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ProjectWorkspace.Title) or nameof(ProjectWorkspace.Project))
                OnPropertyChanged(nameof(ProjectLabel));
        };
    }

    public ProjectWorkspace Workspace { get; }

    public ProjectStageViewModel ProjectStage { get; }

    public BeatGridViewModel BeatGrid { get; }

    /// <summary>The view model the centre and inspector show; the window picks a view for it by type.</summary>
    public object CurrentPageViewModel => pages[CurrentPage];

    public string ProjectLabel => Workspace.Project is { } project ? $"{project.Meta.Name}.wordrum" : "No project open";

    /// <summary>"0:42.180".</summary>
    public string PositionTime => TimeSpan.FromSeconds(Workspace.Transport.PositionSeconds).ToString(@"m\:ss\.fff");

    /// <summary>"Bar 12 · beat 3", or why there isn't one.</summary>
    public string PositionBar
    {
        get
        {
            if (Workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
                return "No beat grid";
            double seconds = Workspace.Transport.PositionSeconds;
            if (map.SectionIndexAtSeconds(seconds) < 0)
                return seconds < map.Sections[0].DownbeatSeconds ? "Before bar 1" : "Outside the beat map";
            BarPosition position = map.BarAt(map.TickAt(seconds));
            return $"Bar {position.Bar} · beat {position.BeatInBar + 1}";
        }
    }

    /// <summary>"92 BPM · 4/4" at the playhead.</summary>
    public string TempoText
    {
        get
        {
            if (Workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
                return "— BPM";
            BeatSection section = map.Sections[map.NearestSectionIndex(Workspace.Transport.PositionSeconds)];
            return $"{section.Bpm:0.#} BPM · {section.Numerator}/{section.Denominator}";
        }
    }

    /// <summary>"1:23.456 | bar 12, beat 3", or just the time when there's no beat grid.</summary>
    public string PositionText
    {
        get
        {
            double seconds = Workspace.Transport.PositionSeconds;
            string time = TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.fff");
            if (Workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
                return time;

            Tick tick = map.TickAt(seconds);
            if (tick < Tick.Zero)
                return $"{time} | before the first beat";
            BarPosition position = map.BarAt(tick);
            return $"{time} | bar {position.Bar}, beat {position.BeatInBar + 1}";
        }
    }

    [RelayCommand]
    private void SeekToStart() => Workspace.Transport.Seek(0);

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.PositionSeconds))
            OnPositionChanged();
    }

    private void OnPositionChanged()
    {
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(PositionTime));
        OnPropertyChanged(nameof(PositionBar));
        OnPropertyChanged(nameof(TempoText));
    }

    public void Dispose() => Workspace.Dispose();
}
