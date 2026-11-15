using Wordrum.Core.Model;

namespace Wordrum.Core.Editing;

/// <summary>Which parts of the project an edit touched, so caches only invalidate what they depend on.</summary>
[Flags]
public enum ChangeScope
{
    None = 0,
    Meta = 1 << 0,
    Audio = 1 << 1,
    TempoMap = 1 << 2,
    Sections = 1 << 3,
    Lyrics = 1 << 4,
    Rhymes = 1 << 5,
    Drums = 1 << 6,
    Layout = 1 << 7,
    Look = 1 << 8,
    All = Meta | Audio | TempoMap | Sections | Lyrics | Rhymes | Drums | Layout | Look
}

/// <summary>
/// One named, undoable edit. Every change to a project goes through a command; the UI never edits model objects directly.
/// <see cref="Apply"/> must be pure and return the same instance when nothing changes.
/// </summary>
public interface IEditCommand
{
    /// <summary>Shown in the undo menu, e.g. "Move onset".</summary>
    string Name { get; }

    ChangeScope Scope { get; }

    Project Apply(Project project);
}

public sealed record EditCommand(string Name, ChangeScope Scope, Func<Project, Project> Transform) : IEditCommand
{
    public Project Apply(Project project) => Transform(project);
}
