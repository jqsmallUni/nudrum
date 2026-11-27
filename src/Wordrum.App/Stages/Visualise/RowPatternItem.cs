using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Core.Model;

namespace Wordrum.App.Stages.Visualise;

/// <summary>
/// One row layout in the Placement inspector's list (width, shift, repeat). Rows are updated in place when the project
/// changes, so editing one never rebuilds the list under the control being edited.
/// </summary>
public sealed partial class RowPatternItem : ObservableObject
{
    private readonly DisplaySettingsViewModel owner;
    private RowPattern pattern;

    public RowPatternItem(DisplaySettingsViewModel owner, int index, RowPattern pattern, int firstRow, bool isLast, bool canRemove)
    {
        this.owner = owner;
        this.pattern = pattern;
        Update(index, pattern, firstRow, isLast, canRemove);
    }

    public int Index { get; private set; }

    /// <summary>"Row 1", "Rows 2–4", or "Row 5 on" for the last layout (which repeats for the rest of the song).</summary>
    [ObservableProperty]
    private string label = "";

    [ObservableProperty]
    private bool canRemove;

    public decimal Width
    {
        get => (decimal)pattern.Width;
        set => owner.SetRowPattern(Index, p => p with { Width = Math.Max(RowPattern.MinimumWidth, (double)value) }, "Set row width");
    }

    public decimal Shift
    {
        get => (decimal)pattern.Shift;
        set => owner.SetRowPattern(Index, p => p with { Shift = (double)value }, "Set row shift");
    }

    public decimal Repeat
    {
        get => pattern.Repeat;
        set => owner.SetRowPattern(Index, p => p with { Repeat = Math.Max(1, (int)value) }, "Set row repeat");
    }

    [RelayCommand]
    private void Remove() => owner.RemoveRowPattern(Index);

    /// <summary>Shows another pattern (or the same one at another place in the list) without replacing this item.</summary>
    public void Update(int index, RowPattern newPattern, int firstRow, bool isLast, bool removable)
    {
        Index = index;
        RowPattern old = pattern;
        pattern = newPattern;
        int count = Math.Max(1, newPattern.Repeat);
        Label = isLast ? $"Row {firstRow + 1} on" : count == 1 ? $"Row {firstRow + 1}" : $"Rows {firstRow + 1}–{firstRow + count}";
        CanRemove = removable;
        if (old.Width != newPattern.Width)
            OnPropertyChanged(nameof(Width));
        if (old.Shift != newPattern.Shift)
            OnPropertyChanged(nameof(Shift));
        if (old.Repeat != newPattern.Repeat)
            OnPropertyChanged(nameof(Repeat));
    }
}
