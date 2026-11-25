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

    public const double DefaultTimelineHeight = 260;
    public const double MinimumTimelineHeight = 120;
    public const double MinimumStageHeight = 120;

    private static double inspectorWidth = DefaultInspectorWidth;
    private static double timelineHeight = DefaultTimelineHeight;

    private Grid? PageGrid => this.FindControl<Grid>("PageGrid");

    /// <summary>Optional: a Grid named "StageGrid" with rows stage | splitter | timeline, whose timeline height is shared by every page.</summary>
    private Grid? StageGrid => this.FindControl<Grid>("StageGrid");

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
        if (StageGrid is { RowDefinitions.Count: 3 } stage)
        {
            stage.RowDefinitions[0].MinHeight = MinimumStageHeight;
            RowDefinition row = stage.RowDefinitions[2];
            row.MinHeight = MinimumTimelineHeight;
            row.Height = new GridLength(timelineHeight);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (PageGrid is { ColumnDefinitions.Count: 3 } grid && grid.ColumnDefinitions[2].ActualWidth > 0)
            inspectorWidth = grid.ColumnDefinitions[2].ActualWidth;
        if (StageGrid is { RowDefinitions.Count: 3 } stage && stage.RowDefinitions[2].ActualHeight > 0)
            timelineHeight = stage.RowDefinitions[2].ActualHeight;
    }
}
