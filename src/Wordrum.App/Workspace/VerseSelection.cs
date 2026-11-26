using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Workspace;

/// <summary>
/// The syllables selected on the verse display (Docs/PLAN.md §8, Verse editor). Shared by the display, which draws
/// outlines around them, and the Lyrics inspector, which edits them. Cleared when another project opens; syllables that
/// no longer exist drop out.
/// </summary>
public sealed class VerseSelection
{
    private readonly ProjectWorkspace workspace;

    public VerseSelection(ProjectWorkspace workspace)
    {
        this.workspace = workspace;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace)
            {
                Set([]);
                return;
            }
            if ((e.Scope & ChangeScope.Lyrics) != 0 && workspace.Project is { } project)
            {
                var alive = project.Song.Lyrics.AllSyllables().Select(s => s.Id).ToHashSet();
                if (Syllables.Any(s => !alive.Contains(s)))
                    Set(Syllables.Where(alive.Contains));
            }
        };
    }

    public ImmutableHashSet<SyllableId> Syllables { get; private set; } = [];

    public bool IsEmpty => Syllables.IsEmpty;

    public event EventHandler? Changed;

    public void Set(IEnumerable<SyllableId> syllables)
    {
        ImmutableHashSet<SyllableId> next = [.. syllables];
        if (next.SetEquals(Syllables))
            return;
        Syllables = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Toggle(SyllableId syllable) =>
        Set(Syllables.Contains(syllable) ? Syllables.Remove(syllable) : Syllables.Add(syllable));

    /// <summary>The whole word a syllable belongs to.</summary>
    public void SelectWord(SyllableId syllable)
    {
        if (workspace.Project?.Song.Lyrics.AllWords().FirstOrDefault(w => w.Syllables.Any(s => s.Id == syllable)) is { } word)
            Set(word.Syllables.Select(s => s.Id));
    }

    /// <summary>The words the selected syllables belong to, in lyric order.</summary>
    public IReadOnlyList<Word> Words =>
        workspace.Project is { } project
            ? [.. project.Song.Lyrics.AllWords().Where(w => w.Syllables.Any(s => Syllables.Contains(s.Id)))]
            : [];
}
