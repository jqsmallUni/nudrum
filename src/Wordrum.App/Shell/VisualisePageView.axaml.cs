using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Wordrum.App.Stages.Visualise;

namespace Wordrum.App.Shell;

public partial class VisualisePageView : InspectorPage
{
    private DisplaySettingsViewModel? settings;

    public VisualisePageView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch((DataContext as VisualisePage)?.Settings);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch((DataContext as VisualisePage)?.Settings);
        if (settings is { IsFullscreen: true })
            SetFullscreen(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(null);
    }

    /// <summary>Follows the full-screen switch, collapsing or restoring the timeline and inspector.</summary>
    private void Watch(DisplaySettingsViewModel? next)
    {
        if (ReferenceEquals(settings, next))
            return;
        if (settings is not null)
            settings.PropertyChanged -= OnSettingsChanged;
        settings = next;
        if (settings is not null)
            settings.PropertyChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DisplaySettingsViewModel.IsFullscreen) && settings is not null)
            SetFullscreen(settings.IsFullscreen);
    }
}
