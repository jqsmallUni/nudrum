using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Wordrum.App.Platform;

namespace Wordrum.App;

public partial class App : Application
{
    /// <summary>Set by the platform head before the app starts.</summary>
    public static IPlatform? Platform { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        KeepNumberBoxesFilled();
        Wordrum.App.Controls.ColourField.ScreenPicker = Platform?.ScreenColourPicker;
    }

    /// <summary>
    /// Clearing a number box (e.g. deleting its text before typing a new value) leaves it with no value, which no setting
    /// can take ("Could not convert '(null)'"). Every number box goes back to its last value instead.
    /// </summary>
    private static void KeepNumberBoxesFilled() =>
        Avalonia.Controls.NumericUpDown.ValueProperty.Changed.AddClassHandler<Avalonia.Controls.NumericUpDown>((box, e) =>
        {
            if (e.NewValue is null && e.OldValue is decimal previous)
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    box.Value ??= previous;
                    Avalonia.Controls.DataValidationErrors.ClearErrors(box);
                });
        });

    public override void OnFrameworkInitializationCompleted()
    {
        IPlatform platform = Platform ?? throw new InvalidOperationException("App.Platform must be set by the platform head before starting.");
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow(new MainViewModel(platform));
                break;
            case ISingleViewApplicationLifetime singleView: // the browser
                singleView.MainView = new MainView(new MainViewModel(platform));
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
