using System.Text.Json;
using Wordrum.App.Platform;
using Wordrum.Core.Model;

namespace Wordrum.Desktop.Platform;

/// <summary>The shared word list in <c>%APPDATA%\Wordrum\wordlist.json</c>, saved on every change.</summary>
public sealed class FileSharedWordList : ISharedWordList
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string path;
    private readonly Dictionary<string, WordListEntry> entries;

    public FileSharedWordList(string? path = null)
    {
        this.path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wordrum", "wordlist.json");
        entries = Load(this.path);
    }

    public IReadOnlyDictionary<string, WordListEntry> Entries => entries;

    public void Set(string key, WordListEntry? entry)
    {
        if (entry is null)
            entries.Remove(key);
        else
            entries[key] = entry;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new SortedDictionary<string, WordListEntry>(entries, StringComparer.Ordinal), Options));
    }

    private static Dictionary<string, WordListEntry> Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, WordListEntry>>(File.ReadAllText(path), Options) is { } loaded)
                return new Dictionary<string, WordListEntry>(loaded, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"The shared word list couldn't be read: {e.Message}");
        }
        return new Dictionary<string, WordListEntry>(StringComparer.Ordinal);
    }
}
