using Avalonia.Controls;
using Avalonia.VisualTree;
using rapdrumMAUI.ViewModels;

namespace rapdrumMAUI.Views;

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
