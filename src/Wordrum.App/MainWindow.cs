using Avalonia.Controls;
using Avalonia.Data;

namespace Wordrum.App;

/// <summary>The desktop window: hosts <see cref="MainView"/> and asks to save unsaved changes before closing.</summary>
public sealed class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private bool closeConfirmed;

    public MainWindow(MainViewModel viewModel)
    {
        this.viewModel = viewModel;
        DataContext = viewModel;
        Content = new MainView(viewModel);
        Width = 1360;
        Height = 820;
        MinWidth = 1100;
        MinHeight = 640;
        WindowState = WindowState.Maximized;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Bind(TitleProperty, new Binding("Workspace.Title"));
        Closing += OnClosing;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (closeConfirmed)
            return;

        e.Cancel = true;
        if (await viewModel.Workspace.ConfirmCloseAsync())
        {
            closeConfirmed = true;
            viewModel.Dispose();
            Close();
        }
    }
}
