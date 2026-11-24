using Avalonia;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop;

internal static class Program
{
    /// <param name="args">Optionally the path of a <c>.wordrum</c> project folder to open.</param>
    [STAThread]
    public static void Main(string[] args)
    {
        Wordrum.App.App.Platform = new DesktopPlatform(args.Length > 0 ? args[0] : null);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the Avalonia XAML previewer.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Wordrum.App.App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
