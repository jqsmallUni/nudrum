using Avalonia.Controls;
using Wordrum.App.Shell;

namespace Wordrum.App.Stages.Syllables;

public partial class SyllablesPageView : InspectorPage
{
    private SyllablesViewModel? attached;

    public SyllablesPageView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (attached is not null)
            attached.ScrollToBarRequested -= OnScrollToBar;
        attached = DataContext as SyllablesViewModel;
        if (attached is not null)
            attached.ScrollToBarRequested += OnScrollToBar;
    }

    /// <summary>Brings a bar's row to the top of the grid.</summary>
    private void OnScrollToBar(object? sender, int bar)
    {
        GridScroller.Offset = GridScroller.Offset.WithY(Grid.RowTop(bar));
        Grid.Focus();
    }

    private void OnFlaggedSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is SyllablesViewModel vm && sender is ListBox { SelectedItem: FlaggedWord flagged })
            vm.ShowFlagged(flagged);
    }
}
