using Wordrum.Core.Model;

namespace Wordrum.App.Platform;

/// <summary>
/// The user's word fixes shared by every song (Docs/PLAN.md §4): a word added here is split and sounded the same way
/// in all projects, unless a song's own word list says otherwise.
/// </summary>
public interface ISharedWordList
{
    IReadOnlyDictionary<string, WordListEntry> Entries { get; }

    /// <summary>Adds or replaces a word; null removes it.</summary>
    void Set(string key, WordListEntry? entry);
}

/// <summary>A shared word list that lasts only while the app runs (the browser, and tests).</summary>
public sealed class InMemorySharedWordList : ISharedWordList
{
    private readonly Dictionary<string, WordListEntry> entries = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, WordListEntry> Entries => entries;

    public void Set(string key, WordListEntry? entry)
    {
        if (entry is null)
            entries.Remove(key);
        else
            entries[key] = entry;
    }
}
