using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Wordrum.App.Shell;
using Wordrum.App.Views;
using Wordrum.App.Workspace;

namespace Wordrum.App;

public partial class MainWindow : Window, IWorkspaceUi
{
    private const double ExpandedMenuWidth = 150;

    private readonly MainViewModel? viewModel;
    private bool frameLoopRunning;
    private bool closeConfirmed;

    // For the XAML previewer only.
    public MainWindow() => InitializeComponent();

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Workspace.AttachUi(this);
        viewModel.Workspace.Transport.PropertyChanged += OnTransportChanged;

        // Tunnel, so Space and T reach us before any focused control. Space is swallowed on key-up too, because
        // buttons and check boxes act on Space when it is released.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnPreviewKeyUp, RoutingStrategies.Tunnel);
        // Dragging the menu wide enough shows the labels beside the icons.
        Menu.SizeChanged += (_, e) => Menu.Classes.Set("expanded", e.NewSize.Width >= ExpandedMenuWidth);
        Closing += OnClosing;
        Opened += async (_, _) => await viewModel.Workspace.OpenStartupProjectAsync();
    }

    public Task<SaveChoice> AskToSaveChangesAsync(string projectName) =>
        new SaveChangesDialog(projectName).ShowDialog<SaveChoice>(this);

    // While playing, read the audio clock once per rendered frame.
    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.IsPlaying) && viewModel!.Workspace.Transport.IsPlaying && !frameLoopRunning)
        {
            frameLoopRunning = true;
            RequestAnimationFrame(OnFrame);
        }
    }

    private void OnFrame(TimeSpan _)
    {
        Transport transport = viewModel!.Workspace.Transport;
        transport.Refresh();
        if (transport.IsPlaying)
            RequestAnimationFrame(OnFrame);
        else
            frameLoopRunning = false;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (viewModel is null || e.KeyModifiers != KeyModifiers.None || IsTyping())
            return;

        switch (e.Key)
        {
            case Key.Space:
                viewModel.Workspace.Transport.TogglePlay();
                e.Handled = true;
                break;
            case Key.T when viewModel.CurrentPage == AppPage.BeatMap:
                viewModel.BeatGrid.Tap();
                e.Handled = true;
                break;
        }
    }

    private void OnPreviewKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && !IsTyping())
            e.Handled = true;
    }

    private bool IsTyping() => FocusManager?.GetFocusedElement() is TextBox;

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (closeConfirmed || viewModel is null)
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
