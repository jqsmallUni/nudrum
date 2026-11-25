using System.Text.Json;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Finds <c>ffmpeg.exe</c>. FFmpeg isn't bundled: the user installs it (for example <c>winget install Gyan.FFmpeg</c>)
/// or points Wordrum at it once, and the choice is remembered in <c>%APPDATA%\Wordrum\settings.json</c>.
/// Search order: the remembered path, next to Wordrum.exe, PATH, winget's package folder, <c>C:\ffmpeg\bin</c>.
/// </summary>
public sealed class FfmpegLocator(string? settingsFile = null)
{
    private const string ExeName = "ffmpeg.exe";

    private readonly string settingsFile = settingsFile ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wordrum", "settings.json");

    public string? Find()
    {
        foreach (string? candidate in Candidates())
        {
            if (candidate is not null && File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    /// <summary>Remembers a user-chosen <c>ffmpeg.exe</c>. Returns false when the file isn't there.</summary>
    public bool Remember(string path)
    {
        if (!File.Exists(path))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
        File.WriteAllText(settingsFile, JsonSerializer.Serialize(new Dictionary<string, string> { ["ffmpegPath"] = path }));
        return true;
    }

    private IEnumerable<string?> Candidates()
    {
        yield return RememberedPath();
        yield return Path.Combine(AppContext.BaseDirectory, ExeName);

        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return SafeCombine(folder.Trim('"'), ExeName);

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "Microsoft", "WinGet", "Links", ExeName);
        string packages = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(packages))
        {
            foreach (string package in Directory.EnumerateDirectories(packages, "*FFmpeg*").Order())
            {
                foreach (string build in Directory.EnumerateDirectories(package).OrderDescending())
                    yield return Path.Combine(build, "bin", ExeName);
            }
        }
        yield return @"C:\ffmpeg\bin\" + ExeName;
    }

    private string? RememberedPath()
    {
        try
        {
            if (!File.Exists(settingsFile))
                return null;
            var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(settingsFile));
            return settings?.GetValueOrDefault("ffmpegPath");
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? SafeCombine(string folder, string file)
    {
        try
        {
            return Path.Combine(folder, file);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
