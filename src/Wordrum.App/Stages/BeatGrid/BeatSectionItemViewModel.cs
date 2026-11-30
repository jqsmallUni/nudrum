using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.BeatGrid;

/// <summary>
/// One beat section's card in the inspector: time signature, tempo, downbeat and bars, plus tapping and "downbeat at
/// playhead". Every edit goes through <see cref="BeatGridViewModel.TryUpdateBeatSection"/>, which rejects overlaps;
/// <see cref="Sync"/> refreshes the card from the project without issuing edits.
/// </summary>
public sealed partial class BeatSectionItemViewModel(BeatGridViewModel owner) : ObservableObject
{
    private bool syncing;

    [ObservableProperty]
    private int index;

    [ObservableProperty]
    private string title = "";

    [ObservableProperty]
    private string summary = "";

    [ObservableProperty]
    private decimal numerator = 4;

    [ObservableProperty]
    private decimal denominator = 4;

    [ObservableProperty]
    private string bpmText = "";

    [ObservableProperty]
    private string downbeatText = "";

    [ObservableProperty]
    private decimal bars = 1;

    [ObservableProperty]
    private bool canDelete;

    public BeatGridViewModel Owner { get; } = owner;

    internal void Sync(int sectionIndex, TempoMap map)
    {
        syncing = true;
        try
        {
            BeatSection s = map.Sections[sectionIndex];
            int firstBar = map.StartBar(sectionIndex);
            Index = sectionIndex;
            Title = $"Beat section {sectionIndex + 1}" + (s.Source == Wordrum.Core.Source.Auto ? " (auto)" : "");
            Summary = $"Bars {firstBar}–{firstBar + s.Bars - 1} · {FormatTime(s.DownbeatSeconds)} to {FormatTime(s.EndSeconds)}";
            Numerator = s.Numerator;
            Denominator = s.Denominator;
            BpmText = s.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
            DownbeatText = FormatTime(s.DownbeatSeconds);
            Bars = s.Bars;
            CanDelete = map.Sections.Length > 1;
        }
        finally
        {
            syncing = false;
        }
    }

    partial void OnNumeratorChanged(decimal value) =>
        Edit(s => s with { Numerator = (int)value }, "Change time signature");

    partial void OnDenominatorChanged(decimal value) =>
        Edit(s => s with { Denominator = (int)value }, "Change time signature");

    partial void OnBarsChanged(decimal value) =>
        Edit(s => s with { Bars = (int)value }, "Change bars");

    partial void OnBpmTextChanged(string value)
    {
        if (syncing)
            return;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm))
        {
            Owner.Reject($"“{value}” isn't a tempo. Enter a BPM between {TempoMap.MinimumBpm} and {TempoMap.MaximumBpm}.");
            return;
        }
        Edit(s => s with { BeatSeconds = 60 / bpm }, "Change tempo");
    }

    partial void OnDownbeatTextChanged(string value)
    {
        if (syncing)
            return;
        if (ParseTime(value) is not { } seconds)
        {
            Owner.Reject($"“{value}” isn't a time. Use seconds (12.5) or minutes and seconds (0:12.500).");
            return;
        }
        Edit(s => s with { DownbeatSeconds = seconds }, "Move downbeat");
    }

    [RelayCommand]
    private void Tap() => Owner.Tap();

    [RelayCommand]
    private void ApplyTaps() => Owner.ApplyTapsTo(Index);

    /// <summary>Moves this section's downbeat to the playhead, at the tempo in the BPM box.</summary>
    [RelayCommand]
    private void DownbeatAtPlayhead()
    {
        double playhead = Owner.Workspace.Transport.PositionSeconds;
        Owner.TryUpdateBeatSection(Index, s => s with { DownbeatSeconds = playhead }, "Move downbeat to playhead");
    }

    [RelayCommand]
    private void Delete() => Owner.DeleteBeatSection(Index);

    [RelayCommand]
    private void InsertBefore() => Owner.InsertBeatSectionBefore(Index);

    private void Edit(Func<BeatSection, BeatSection> change, string name)
    {
        if (!syncing)
            Owner.TryUpdateBeatSection(Index, change, name);
    }

    internal static string FormatTime(double seconds) =>
        seconds < 0 ? "-" + TimeSpan.FromSeconds(-seconds).ToString(@"m\:ss\.fff") : TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.fff");

    /// <summary>"12.5", "12.5 s", "0:12.500" or "1:02.25".</summary>
    internal static double? ParseTime(string text)
    {
        text = text.Trim().TrimEnd('s', 'S').Trim();
        string[] parts = text.Split(':');
        if (parts.Length == 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double s))
            return s;
        if (parts.Length == 2 && int.TryParse(parts[0], out int m) && m >= 0
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) && sec >= 0 && sec < 60)
            return m * 60 + sec;
        return null;
    }
}
