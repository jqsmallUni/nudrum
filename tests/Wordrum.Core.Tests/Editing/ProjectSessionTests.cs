using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class ProjectSessionTests
{
    [Fact]
    public void Execute_undo_redo_round_trip()
    {
        var session = new ProjectSession(Project.CreateNew("A"));
        var events = new List<(ChangeScope, ChangeKind)>();
        session.Changed += (_, e) => events.Add((e.Scope, e.Kind));

        Assert.True(session.Execute(ProjectCommands.Rename("B")));
        Assert.Equal("B", session.Current.Meta.Name);
        Assert.True(session.IsDirty);
        Assert.Equal("Rename project", session.UndoName);

        Assert.True(session.Undo());
        Assert.Equal("A", session.Current.Meta.Name);
        Assert.False(session.IsDirty);

        Assert.True(session.Redo());
        Assert.Equal("B", session.Current.Meta.Name);

        Assert.Equal(
            [(ChangeScope.Meta, ChangeKind.Edit), (ChangeScope.Meta, ChangeKind.Undo), (ChangeScope.Meta, ChangeKind.Redo)],
            events);
    }

    [Fact]
    public void A_command_that_changes_nothing_is_not_recorded()
    {
        var session = new ProjectSession(Project.CreateNew("A"));

        Assert.False(session.Execute(ProjectCommands.Rename("A")));
        Assert.False(session.Execute(ProjectCommands.MoveSyllable(new SyllableId(999), Tick.Zero, new Tick(240))));
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void A_new_edit_clears_redo()
    {
        var session = new ProjectSession(Project.CreateNew("A"));
        session.Execute(ProjectCommands.Rename("B"));
        session.Undo();

        session.Execute(ProjectCommands.Rename("C"));

        Assert.False(session.CanRedo);
    }

    [Fact]
    public void History_is_capped_at_the_undo_limit()
    {
        var session = new ProjectSession(Project.CreateNew("A"), undoLimit: 2);
        session.Execute(ProjectCommands.Rename("B"));
        session.Execute(ProjectCommands.Rename("C"));
        session.Execute(ProjectCommands.Rename("D"));

        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.False(session.Undo());
        Assert.Equal("B", session.Current.Meta.Name);
    }

    [Fact]
    public void MarkSaved_and_Replace_reset_dirty_state()
    {
        var session = new ProjectSession(Project.CreateNew("A"));
        session.Execute(ProjectCommands.Rename("B"));
        session.MarkSaved();
        Assert.False(session.IsDirty);

        session.Replace(Project.CreateNew("Other"));
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void AddSection_allocates_ids_and_keeps_sections_sorted()
    {
        var session = new ProjectSession(Project.CreateNew("A"));
        session.Execute(ProjectCommands.AddSection("Verse 2", Tick.FromBeats(16), Tick.FromBeats(32)));
        session.Execute(ProjectCommands.AddSection("Verse 1", Tick.Zero, Tick.FromBeats(16)));

        var sections = session.Current.Song.Sections;
        Assert.Equal(["Verse 1", "Verse 2"], sections.Select(s => s.Name));
        Assert.NotEqual(sections[0].Id, sections[1].Id);
        Assert.Equal(3, session.Current.Meta.NextId);
    }
}
