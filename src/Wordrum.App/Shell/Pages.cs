using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Wordrum.App.Stages.BeatGrid;

namespace Wordrum.App.Shell;

/// <summary>The menu destinations. Transcribe pages fill the centre with the timeline; Visualise pages show the verse above it.</summary>
public enum AppPage
{
    BeatMap,
    Syllables,
    Drums,
    Lyrics,
    Ruler,
    DrumEffects,
    Background,
    Settings,
    Debug,
    LegacyDisplay
}

/// <summary>A transcription page that isn't built yet: the full-screen timeline plus an inspector explaining what's coming.</summary>
public sealed record TranscribePage(string Title, string Coming, BeatGridViewModel Timeline);

/// <summary>A visualise mode: the verse stage above the timeline, with that mode's inspector.</summary>
public sealed record VisualisePage(string Title, string Coming, BeatGridViewModel Timeline);

public sealed class DebugPage;

public sealed class LegacyDisplayPage;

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
