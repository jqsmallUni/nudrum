using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Platform;
using Wordrum.App.Shell;
using Wordrum.App.Stages;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Stages.Export;
using Wordrum.App.Stages.Syllables;
using Wordrum.App.Stages.Visualise;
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
        Display = new DisplayEngine(Workspace, platform.BackgroundRunner, platform.SharedWordList);
        DisplaySettings = new DisplaySettingsViewModel(Workspace);
        Export = new ExportViewModel(Workspace, Display, platform);
        Selection = new VerseSelection(Workspace);
        Selected = new VerseSelectionViewModel(Workspace, Display, Selection);
        Styles = new StylesViewModel(Workspace);
        Syllables = new SyllablesViewModel(Workspace, platform.SharedWordList, BeatGrid);
        Drums = new Wordrum.App.Stages.Drums.DrumsViewModel(Workspace, BeatGrid);
        DrumOverlay = new DrumOverlayViewModel(Workspace, Display, () => CurrentPage = AppPage.Drums);
        // On the Syllables page, pressing play starts from the first selected note.
        Workspace.Transport.PlayFrom = () => CurrentPage == AppPage.Syllables ? Syllables.SelectionStartSeconds : null;
        pages = new()
        {
            [AppPage.BeatMap] = BeatGrid,
            [AppPage.Syllables] = Syllables,
            [AppPage.Drums] = new DrumsPage(BeatGrid, Drums),
            [AppPage.Lyrics] = new VisualisePage("Lyrics", VisualiseMode.Lyrics,
                "Phase 5 adds selecting syllables on the display, per-syllable styles and transitions, rhyme groups and row choice.", BeatGrid, Display, DisplaySettings, Export, Selected, Styles, DrumOverlay),
            [AppPage.Placement] = new VisualisePage("Placement", VisualiseMode.Placement,
                "Later phases add more placement regimes, and switching between them during a song.", BeatGrid, Display, DisplaySettings, Export, Selected, Styles, DrumOverlay),
            [AppPage.DrumOverlay] = new VisualisePage("Drum overlay", VisualiseMode.DrumOverlay,
                "Later phases add more symbols and animations, and settings that change over the song.", BeatGrid, Display, DisplaySettings, Export, Selected, Styles, DrumOverlay),
            [AppPage.Background] = new VisualisePage("Background", VisualiseMode.Background,
                "Phase 5 adds fonts and keyframed background colour.", BeatGrid, Display, DisplaySettings, Export, Selected, Styles, DrumOverlay),
            [AppPage.Export] = new VisualisePage("Export", VisualiseMode.Export,
                "The browser gets H.264 export through WebCodecs later.", BeatGrid, Display, DisplaySettings, Export, Selected, Styles, DrumOverlay),
            [AppPage.Settings] = ProjectStage,
            [AppPage.Debug] = new DebugPage(),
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

    /// <summary>The Drums page: the kit, its lanes of hits, the grid and the selected hits.</summary>
    public Wordrum.App.Stages.Drums.DrumsViewModel Drums { get; }

    public DrumOverlayViewModel DrumOverlay { get; }

    public BeatGridViewModel BeatGrid { get; }

    /// <summary>Compiles the verse display for the open project; every Visualise page shows its scene.</summary>
    public DisplayEngine Display { get; }

    public DisplaySettingsViewModel DisplaySettings { get; }

    public ExportViewModel Export { get; }

    /// <summary>The syllables selected on the verse display.</summary>
    public VerseSelection Selection { get; }

    public VerseSelectionViewModel Selected { get; }


    public StylesViewModel Styles { get; }

    public SyllablesViewModel Syllables { get; }

    [RelayCommand]
    private void ShowPage(AppPage page) => CurrentPage = page;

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

    public void Dispose()
    {
        Display.Dispose();
        Workspace.Dispose();
    }
}
