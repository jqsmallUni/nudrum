using Avalonia;
using Avalonia.Controls;

namespace Wordrum.App.Shell;

/// <summary>
/// A page laid out as centre | splitter | inspector, in a Grid named "PageGrid" with three columns. Dragging the
/// splitter resizes the inspector, and the width carries over to every other page (each page view is recreated when
/// navigated to, so the width lives here rather than in the view).
/// </summary>
public abstract class InspectorPage : UserControl
{
    public const double DefaultInspectorWidth = 300;
    public const double MinimumInspectorWidth = 220;
    public const double MaximumInspectorWidth = 640;

    private static double inspectorWidth = DefaultInspectorWidth;

    private Grid? PageGrid => this.FindControl<Grid>("PageGrid");

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (PageGrid is { ColumnDefinitions.Count: 3 } grid)
        {
            ColumnDefinition column = grid.ColumnDefinitions[2];
            column.MinWidth = MinimumInspectorWidth;
            column.MaxWidth = MaximumInspectorWidth;
            column.Width = new GridLength(inspectorWidth);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (PageGrid is { ColumnDefinitions.Count: 3 } grid && grid.ColumnDefinitions[2].ActualWidth > 0)
            inspectorWidth = grid.ColumnDefinitions[2].ActualWidth;
    }
}
