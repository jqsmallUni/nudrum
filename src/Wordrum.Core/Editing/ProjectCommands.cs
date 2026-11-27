using System.Collections.Immutable;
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

    /// <summary>Replaces the beat grid, moving every tick so it keeps pointing at the same music (see <see cref="TempoRemap"/>).</summary>
    public static IEditCommand SetTempoMap(TempoMap tempoMap) => new EditCommand(
        "Edit beat grid",
        TempoRemap.Scope,
        project => TempoRemap.Apply(project, tempoMap));

    public static IEditCommand AddSection(string name, Tick start, Tick end, DisplayBreak displayBreak = DisplayBreak.Continue) => new EditCommand(
        "Add section",
        ChangeScope.Sections | ChangeScope.Lyrics | ChangeScope.Meta,
        project =>
        {
            if (end <= start)
                throw new ArgumentException("A section must end after it starts.", nameof(end));

            project = project.AllocateId(out int id);
            var section = new Section { Id = new SectionId(id), Name = name, Start = start, End = end, DisplayBreak = displayBreak };
            var sections = project.Song.Sections.Add(section).Sort((a, b) => a.Start.CompareTo(b.Start));
            return RhythmCommands.Pour(project with { Song = project.Song with { Sections = sections } });
        });

    public static IEditCommand SetAudio(AudioSource? audio) => new EditCommand(
        "Import audio",
        ChangeScope.Audio,
        project => project with { Song = project.Song with { Audio = audio } });

    /// <summary>Sets, replaces or (with null) removes a stem.</summary>
    public static IEditCommand SetStem(StemKind kind, StemFile? file, string? name = null) => new EditCommand(
        name ?? (file is null ? $"Remove {kind.ToString().ToLowerInvariant()} stem" : $"Set {kind.ToString().ToLowerInvariant()} stem"),
        ChangeScope.Audio,
        project =>
        {
            if (project.Song.Audio is not { } audio || audio.Stems[kind] == file)
                return project;
            return project with { Song = project.Song with { Audio = audio with { Stems = audio.Stems.With(kind, file) } } };
        });

    /// <summary>Changes one section. Sections are re-sorted by start; an edit that would make a section empty is ignored.</summary>
    public static IEditCommand UpdateSection(SectionId id, Func<Section, Section> update, string name = "Edit section") => new EditCommand(
        name,
        ChangeScope.Sections | ChangeScope.Lyrics,
        project =>
        {
            var sections = project.Song.Sections;
            int i = 0;
            while (i < sections.Length && sections[i].Id != id)
                i++;
            if (i == sections.Length)
                return project;

            Section updated = update(sections[i]);
            if (updated == sections[i] || updated.End <= updated.Start)
                return project;

            var sorted = sections.SetItem(i, updated).Sort((a, b) => a.Start.CompareTo(b.Start));
            return RhythmCommands.Pour(project with { Song = project.Song with { Sections = sorted } });
        });

    public static IEditCommand DeleteSection(SectionId id) => new EditCommand(
        "Delete section",
        ChangeScope.Sections | ChangeScope.Lyrics,
        project =>
        {
            var sections = project.Song.Sections.RemoveAll(s => s.Id == id);
            return sections.Length == project.Song.Sections.Length ? project : RhythmCommands.Pour(project with { Song = project.Song with { Sections = sections } });
        });

    /// <summary>Changes the song-wide lyric display settings.</summary>
    public static IEditCommand SetLyricDisplay(Func<LyricDisplay, LyricDisplay> update, string name = "Edit lyric display") => new EditCommand(
        name,
        ChangeScope.Look,
        project =>
        {
            VisualLook look = project.Visualisation.Look;
            LyricDisplay updated = update(look.LyricDisplay);
            return updated == look.LyricDisplay
                ? project
                : project with { Visualisation = project.Visualisation with { Look = look with { LyricDisplay = updated } } };
        });

    /// <summary>Changes the default lyric style (the first one), creating it when the project has none yet.</summary>
    public static IEditCommand SetDefaultStyle(Func<LyricStyle, LyricStyle> update, string name = "Edit lyric style") => new EditCommand(
        name,
        ChangeScope.Look | ChangeScope.Meta,
        project =>
        {
            Typography typography = project.Visualisation.Look.Typography;
            ImmutableArray<LyricStyle> styles = typography.Styles.IsDefault ? [] : typography.Styles;
            LyricStyle current = styles.IsEmpty ? new LyricStyle { Name = "Base" } : styles[0];
            LyricStyle updated = update(current);
            if (updated == current)
                return project;

            if (styles.IsEmpty)
            {
                project = project.AllocateId(out int id);
                styles = [updated with { Id = new StyleId(id) }];
            }
            else
            {
                styles = styles.SetItem(0, updated);
            }

            return project with
            {
                Visualisation = project.Visualisation with
                {
                    Look = project.Visualisation.Look with { Typography = typography with { Styles = styles } }
                }
            };
        });

    /// <summary>Changes the canvas size or background.</summary>
    public static IEditCommand SetCanvas(Func<CanvasSettings, CanvasSettings> update, string name = "Edit canvas") => new EditCommand(
        name,
        ChangeScope.Layout,
        project =>
        {
            VisualLayout layout = project.Visualisation.Layout;
            CanvasSettings updated = update(layout.Canvas);
            return updated == layout.Canvas
                ? project
                : project with { Visualisation = project.Visualisation with { Layout = layout with { Canvas = updated } } };
        });

    /// <summary>Changes the ruler tracks.</summary>
    public static IEditCommand SetPlacement(Func<PlacementSettings, PlacementSettings> update, string name = "Edit placement") => new EditCommand(
        name,
        ChangeScope.Layout,
        project =>
        {
            VisualLayout layout = project.Visualisation.Layout;
            PlacementSettings updated = update(layout.Placement);
            return updated == layout.Placement
                ? project
                : project with { Visualisation = project.Visualisation with { Layout = layout with { Placement = updated } } };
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
