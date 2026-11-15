using Avalonia.Controls;
using Avalonia.VisualTree;
using Wordrum.App.ViewModels;

namespace Wordrum.App.Views;

public partial class DebugOutputView : UserControl
{
    private readonly DebugOutputViewModel viewModel = new();

    public DebugOutputView()
    {
        InitializeComponent();
        DataContext = viewModel;
        DetachedFromVisualTree += (_, _) => viewModel.Dispose();
    }
}
