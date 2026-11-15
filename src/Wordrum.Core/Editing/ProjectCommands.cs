using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Editing;

/// <summary>Basic commands. Each stage adds its own as it is built.</summary>
public static class ProjectCommands
{
    public static IEditCommand Rename(string name) => new EditCommand(
        "Rename project",
        ChangeScope.Meta,
        project => project.Meta.Name == name ? project : project with { Meta = project.Meta with { Name = name } });

    public static IEditCommand SetTempoMap(TempoMap tempoMap) => new EditCommand(
        "Edit beat grid",
        ChangeScope.TempoMap,
        project => project with { Song = project.Song with { TempoMap = tempoMap } });

    public static IEditCommand AddSection(string name, Tick start, Tick end, DisplayBreak displayBreak = DisplayBreak.Continue) => new EditCommand(
        "Add section",
        ChangeScope.Sections | ChangeScope.Meta,
        project =>
        {
            if (end <= start)
                throw new ArgumentException("A section must end after it starts.", nameof(end));

            project = project.AllocateId(out int id);
            var section = new Section { Id = new SectionId(id), Name = name, Start = start, End = end, DisplayBreak = displayBreak };
            var sections = project.Song.Sections.Add(section).Sort((a, b) => a.Start.CompareTo(b.Start));
            return project with { Song = project.Song with { Sections = sections } };
        });

    public static IEditCommand MoveSyllable(SyllableId id, Tick onset, Tick duration) => new EditCommand(
        "Move syllable",
        ChangeScope.Lyrics,
        project =>
        {
            Lyrics lyrics = project.Song.Lyrics.UpdateSyllable(id, syllable => syllable with
            {
                Onset = onset,
                Duration = duration,
                Source = Source.Manual
            });
            return ReferenceEquals(lyrics, project.Song.Lyrics) ? project : project with { Song = project.Song with { Lyrics = lyrics } };
        });
}
