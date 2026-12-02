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
        viewModel.DisplaySettings.PropertyChanged += OnDisplaySettingsChanged;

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

    private double menuWidth = double.NaN;

    /// <summary>Full screen collapses the menu column (and its splitter) and puts it back at its width after.</summary>
    private void OnDisplaySettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Stages.Visualise.DisplaySettingsViewModel.IsFullscreen) || viewModel is null)
            return;
        Grid root = this.FindControl<Grid>("Root")!;
        ColumnDefinition menu = root.ColumnDefinitions[0], gap = root.ColumnDefinitions[1];
        if (viewModel.DisplaySettings.IsFullscreen)
        {
            menuWidth = menu.ActualWidth > 0 ? menu.ActualWidth : menu.Width.Value;
            menu.MinWidth = 0;
            menu.Width = new GridLength(0);
            gap.Width = new GridLength(0);
        }
        else
        {
            menu.MinWidth = 56;
            menu.Width = new GridLength(double.IsNaN(menuWidth) ? 60 : menuWidth);
            gap.Width = new GridLength(8);
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (viewModel is null || IsTyping())
            return;

        // Copy and paste drum hits; pasting puts them at the playhead, on the grid step it's in.
        if (e.KeyModifiers == KeyModifiers.Control && viewModel.CurrentPage == AppPage.Drums && !IsInList())
        {
            if (e.Key == Key.C)
                e.Handled = viewModel.Drums.CopySelection();
            else if (e.Key == Key.V)
                e.Handled = viewModel.Drums.Paste();
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None)
            return;

        switch (e.Key)
        {
            case Key.Escape when viewModel.DisplaySettings.IsFullscreen:
                viewModel.DisplaySettings.IsFullscreen = false;
                e.Handled = true;
                break;
            case Key.Space:
                viewModel.Workspace.Transport.TogglePlay();
                e.Handled = true;
                break;
            // On the Drum overlay page, Left and Right move the selected drum symbols to the row after or before.
            case Key.Left or Key.Right when viewModel.CurrentPage == AppPage.DrumOverlay && viewModel.DrumOverlay.HasSelectedHits && !IsInList():
                e.Handled = viewModel.DrumOverlay.MoveRows(e.Key == Key.Right ? -1 : +1);
                break;
            // On the display pages, the arrow keys move the selected words up or down a row (like the Up/Down buttons).
            case Key.Up or Key.Down when viewModel.CurrentPageViewModel is VisualisePage && !IsInList():
                e.Handled = viewModel.Selected.MoveByKey(e.Key == Key.Up ? -1 : +1);
                break;
            case Key.Delete or Key.Back when viewModel.CurrentPage == AppPage.Drums && viewModel.Drums.HasSelection:
                viewModel.Drums.DeleteSelection();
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

    /// <summary>True when a list, drop-down or number box has focus, so its own arrow keys win.</summary>
    private bool IsInList() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Avalonia.Visual focused
        && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Avalonia.Controls.Primitives.SelectingItemsControl>(focused, includeSelf: true) is not null
        || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is NumericUpDown or Slider;

    private bool IsTyping() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;
}
