using Wordrum.Core.Model;

namespace Wordrum.Core.Editing;

public enum ChangeKind
{
    Edit,
    Undo,
    Redo,
    Replace
}

public sealed class ProjectChangedEventArgs(ChangeScope scope, ChangeKind kind) : EventArgs
{
    public ChangeScope Scope { get; } = scope;
    public ChangeKind Kind { get; } = kind;
}

/// <summary>
/// The open project: the current snapshot plus undo/redo history. Undo is a stack of snapshots, which is cheap
/// because the model is immutable. Use from the UI thread only; readers on other threads take <see cref="Current"/>.
/// </summary>
public sealed class ProjectSession
{
    public const int DefaultUndoLimit = 500;

    private readonly List<HistoryEntry> undoStack = [];
    private readonly List<HistoryEntry> redoStack = [];
    private readonly int undoLimit;
    private Project savedSnapshot;

    public ProjectSession(Project project, int undoLimit = DefaultUndoLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(undoLimit);
        Current = project;
        savedSnapshot = project;
        this.undoLimit = undoLimit;
    }

    public Project Current { get; private set; }

    public bool IsDirty => !ReferenceEquals(Current, savedSnapshot);
    public bool CanUndo => undoStack.Count > 0;
    public bool CanRedo => redoStack.Count > 0;
    public string? UndoName => CanUndo ? undoStack[^1].Name : null;
    public string? RedoName => CanRedo ? redoStack[^1].Name : null;

    public event EventHandler<ProjectChangedEventArgs>? Changed;

    /// <summary>Applies the command. Returns false, and records nothing, when the command changed nothing.</summary>
    public bool Execute(IEditCommand command)
    {
        Project before = Current;
        Project after = command.Apply(before);
        if (ReferenceEquals(before, after))
            return false;

        undoStack.Add(new HistoryEntry(command.Name, command.Scope, before, after));
        if (undoStack.Count > undoLimit)
            undoStack.RemoveAt(0);
        redoStack.Clear();

        Current = after;
        Changed?.Invoke(this, new ProjectChangedEventArgs(command.Scope, ChangeKind.Edit));
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;

        HistoryEntry entry = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        redoStack.Add(entry);
        Current = entry.Before;
        Changed?.Invoke(this, new ProjectChangedEventArgs(entry.Scope, ChangeKind.Undo));
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;

        HistoryEntry entry = redoStack[^1];
        redoStack.RemoveAt(redoStack.Count - 1);
        undoStack.Add(entry);
        Current = entry.After;
        Changed?.Invoke(this, new ProjectChangedEventArgs(entry.Scope, ChangeKind.Redo));
        return true;
    }

    /// <summary>Records that <see cref="Current"/> is what's on disk.</summary>
    public void MarkSaved() => savedSnapshot = Current;

    /// <summary>Swaps in a different project (e.g. after opening a file) and clears the history.</summary>
    public void Replace(Project project)
    {
        undoStack.Clear();
        redoStack.Clear();
        Current = project;
        savedSnapshot = project;
        Changed?.Invoke(this, new ProjectChangedEventArgs(ChangeScope.All, ChangeKind.Replace));
    }

    private sealed record HistoryEntry(string Name, ChangeScope Scope, Project Before, Project After);
}
