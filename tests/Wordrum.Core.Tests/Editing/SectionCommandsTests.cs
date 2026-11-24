using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class SectionCommandsTests
{
    private static Project TwoSections()
    {
        Project project = Project.CreateNew("A");
        project = ProjectCommands.AddSection("Verse 1", Tick.Zero, Tick.FromBeats(32)).Apply(project);
        return ProjectCommands.AddSection("Verse 2", Tick.FromBeats(32), Tick.FromBeats(64)).Apply(project);
    }

    [Fact]
    public void Update_changes_one_section_and_keeps_order()
    {
        Project project = TwoSections();
        SectionId first = project.Song.Sections[0].Id;

        Project moved = ProjectCommands.UpdateSection(first, s => s with { Start = Tick.FromBeats(64), End = Tick.FromBeats(96) }).Apply(project);

        Assert.Equal(["Verse 2", "Verse 1"], moved.Song.Sections.Select(s => s.Name));
    }

    [Fact]
    public void Update_ignores_empty_sections_and_unknown_ids()
    {
        Project project = TwoSections();
        SectionId first = project.Song.Sections[0].Id;

        Assert.Same(project, ProjectCommands.UpdateSection(first, s => s with { End = s.Start }).Apply(project));
        Assert.Same(project, ProjectCommands.UpdateSection(new SectionId(999), s => s with { Name = "X" }).Apply(project));
    }

    [Fact]
    public void Delete_removes_by_id()
    {
        Project project = TwoSections();

        Project after = ProjectCommands.DeleteSection(project.Song.Sections[1].Id).Apply(project);

        Assert.Equal(["Verse 1"], after.Song.Sections.Select(s => s.Name));
        Assert.Same(after, ProjectCommands.DeleteSection(new SectionId(999)).Apply(after));
    }

    [Fact]
    public async Task Content_hash_is_lowercase_sha256()
    {
        using var stream = new MemoryStream("abc"u8.ToArray());

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await ContentHash.Sha256Async(stream));
    }
}
