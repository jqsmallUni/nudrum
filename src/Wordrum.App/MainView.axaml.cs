using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Wordrum.App.Shell;
using Wordrum.App.Views;
using Wordrum.App.Workspace;

namespace Wordrum.App;

/// <summary>
/// The whole editor. On desktop it fills <see cref="MainWindow"/>; in the browser it is the page's single view.
/// It runs the playback frame loop, the keyboard shortcuts, and the file pickers and prompts the workspace needs.
/// </summary>
public partial class MainView : UserControl, IWorkspaceUi
{
    private const double ExpandedMenuWidth = 150;

    private readonly MainViewModel? viewModel;
    private bool frameLoopRunning;
    private bool startupOpened;

    // For the XAML previewer only.
    public MainView() => InitializeComponent();

    public MainView(MainViewModel viewModel)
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
    }

    public MainViewModel? ViewModel => viewModel;

    public IStorageProvider StorageProvider =>
        TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("The view isn't shown yet.");

    /// <summary>A dialog on desktop. The browser has no windows to own one, and nothing to lose by closing, so it discards.</summary>
    public Task<SaveChoice> AskToSaveChangesAsync(string projectName) =>
        TopLevel.GetTopLevel(this) is Window window
            ? new SaveChangesDialog(projectName).ShowDialog<SaveChoice>(window)
            : Task.FromResult(SaveChoice.Discard);

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (viewModel is not null && !startupOpened)
        {
            startupOpened = true;
            Focusable = true;
            Focus();
            await viewModel.Workspace.OpenStartupProjectAsync();
        }
    }

    // While playing, read the audio clock once per rendered frame.
    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.IsPlaying) && viewModel!.Workspace.Transport.IsPlaying && !frameLoopRunning
            && TopLevel.GetTopLevel(this) is { } topLevel)
        {
            frameLoopRunning = true;
            topLevel.RequestAnimationFrame(OnFrame);
        }
    }

    private void OnFrame(TimeSpan _)
    {
        Transport transport = viewModel!.Workspace.Transport;
        transport.Refresh();
        if (transport.IsPlaying && TopLevel.GetTopLevel(this) is { } topLevel)
            topLevel.RequestAnimationFrame(OnFrame);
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

    private bool IsTyping() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;
}
