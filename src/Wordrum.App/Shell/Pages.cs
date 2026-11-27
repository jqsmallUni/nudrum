using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Stages.Export;
using Wordrum.App.Stages.Visualise;
using Wordrum.App.Workspace;

namespace Wordrum.App.Shell;

/// <summary>The menu destinations. Transcribe pages fill the centre with the timeline; Visualise pages show the verse above it.</summary>
public enum AppPage
{
    BeatMap,
    Syllables,
    Drums,
    Lyrics,
    Placement,
    DrumEffects,
    Background,
    Export,
    Settings,
    Debug
}

/// <summary>The Drums page: the timeline with a lane per drum voice, and the kit, grid and selection inspector.</summary>
public sealed record DrumsPage(BeatGridViewModel Timeline, Wordrum.App.Stages.Drums.DrumsViewModel Drums);

/// <summary>A transcription page that isn't built yet: the full-screen timeline plus an inspector explaining what's coming.</summary>
public sealed record TranscribePage(string Title, string Coming, BeatGridViewModel Timeline);

/// <summary>Which inspector a Visualise page shows.</summary>
public enum VisualiseMode
{
    Lyrics,
    Placement,
    DrumEffects,
    Background,
    Export
}

/// <summary>
/// A visualise mode: the verse display above the timeline, with that mode's inspector. <see cref="Coming"/> describes
/// what the mode will add in later phases.
/// </summary>
public sealed record VisualisePage(
    string Title,
    VisualiseMode Mode,
    string Coming,
    BeatGridViewModel Timeline,
    DisplayEngine Display,
    DisplaySettingsViewModel Settings,
    ExportViewModel Export,
    VerseSelectionViewModel Selected,
    StylesViewModel Styles,
    DrumEffectsViewModel DrumEffects)
{
    public bool IsExport => Mode == VisualiseMode.Export;
    public bool IsLyrics => Mode == VisualiseMode.Lyrics;
    public bool IsPlacement => Mode == VisualiseMode.Placement;
    public bool IsBackground => Mode == VisualiseMode.Background;
    public bool IsDrumEffects => Mode == VisualiseMode.DrumEffects;
}

public sealed class DebugPage;

/// <summary>
/// Two-way binding between a menu radio button and <see cref="MainViewModel.CurrentPage"/>: checked when the page
/// matches the parameter, and selecting it sets the page. Unchecking does nothing, since another item gets checked.
/// </summary>
public sealed class PageEqualsConverter : IValueConverter
{
    public static readonly PageEqualsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : BindingOperations.DoNothing;
}
