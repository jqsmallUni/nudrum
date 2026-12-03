using System.Text.Json;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Remembered desktop choices (where FFmpeg and Demucs are) in <c>%APPDATA%\Wordrum\settings.json</c>: a flat map of
/// strings. Setting one key keeps the others.
/// </summary>
public sealed class DesktopSettings(string? file = null)
{
    public string File { get; } = file ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wordrum", "settings.json");

    public string? Get(string key) => Read().GetValueOrDefault(key);

    public void Set(string key, string value)
    {
        Dictionary<string, string> settings = Read();
        settings[key] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(settings));
    }

    private Dictionary<string, string> Read()
    {
        try
        {
            return System.IO.File.Exists(File)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(System.IO.File.ReadAllText(File)) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
