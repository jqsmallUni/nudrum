using Avalonia;

namespace Wordrum.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Also used by the Avalonia XAML previewer.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Wordrum.App.App>()
        .UsePlatformDetect()
        .LogToTrace();
}
