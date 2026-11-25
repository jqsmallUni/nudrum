using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using Wordrum.Browser.Platform;

[assembly: SupportedOSPlatform("browser")]

namespace Wordrum.Browser;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        // Resolved relative to the .NET runtime's module in _framework/.
        await JSHost.ImportAsync(WebAudio.ModuleName, "../wordrum-audio.js");
        // main.js passes the page's address, so a link can open a verse: ?verse=a.json&audio=a.mp3&lyrics=a.txt
        Uri? page = args.Length > 0 && Uri.TryCreate(args[0], UriKind.Absolute, out Uri? uri) ? uri : null;
        Wordrum.App.App.Platform = new BrowserPlatform(page);
        await BuildAvaloniaApp()
            .WithInterFont()
            .StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Wordrum.App.App>();
}
