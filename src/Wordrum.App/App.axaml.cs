using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Wordrum.App.Platform;

namespace Wordrum.App;

public partial class App : Application
{
    /// <summary>Set by the platform head before the app starts.</summary>
    public static IPlatform? Platform { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            IPlatform platform = Platform ?? throw new InvalidOperationException("App.Platform must be set by the platform head before starting.");
            desktop.MainWindow = new MainWindow(new MainViewModel(platform));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
