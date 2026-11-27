using System.Collections.Immutable;
using Wordrum.Core.Model;

namespace Wordrum.Core.Editing;

/// <summary>The Verse editor's edits to words' rows and to rhyme groups (Docs/PLAN.md §5, §8).</summary>
public static class VerseCommands
{
    /// <summary>
    /// Pins the words to a row (0-based, within their section), or with null unpins them so the row choice decides. A
    /// word without a pin is removed from <see cref="VisualLayout.WordRows"/>, which only lists words the user changed.
    /// </summary>
    public static IEditCommand SetWordRows(IReadOnlyCollection<WordId> words, int? rowChoice, string name = "Change rows") => new EditCommand(
        name,
        ChangeScope.Layout,
        project =>
        {
            ImmutableDictionary<WordId, WordRow> rows = project.Visualisation.Layout.WordRows;
            foreach (WordId word in words)
                rows = rowChoice is null ? rows.Remove(word) : rows.SetItem(word, new WordRow { RowChoice = rowChoice });
            return WithRows(project, rows);
        });

    /// <summary>Pins each word to its own row (0-based, within its section), in one undoable edit.</summary>
    public static IEditCommand SetWordRowChoices(IReadOnlyDictionary<WordId, int> rowChoices, string name = "Move rows") => new EditCommand(
        name,
        ChangeScope.Layout,
        project =>
        {
            ImmutableDictionary<WordId, WordRow> rows = project.Visualisation.Layout.WordRows;
            foreach ((WordId word, int choice) in rowChoices)
                rows = rows.SetItem(word, new WordRow { RowChoice = choice });
            return WithRows(project, rows);
        });

    /// <summary>Unpins every word, in one undoable edit.</summary>
    public static IEditCommand ClearPins() => new EditCommand(
        "Unpin all words",
        ChangeScope.Layout,
        project => WithRows(project, ImmutableDictionary<WordId, WordRow>.Empty));

    private static Project WithRows(Project project, ImmutableDictionary<WordId, WordRow> rows) =>
        rows == project.Visualisation.Layout.WordRows || (rows.IsEmpty && project.Visualisation.Layout.WordRows.IsEmpty)
            ? project
            : project with { Visualisation = project.Visualisation with { Layout = project.Visualisation.Layout with { WordRows = rows } } };

    /// <summary>
    /// Puts the syllables in a rhyme group (taking them out of any other), or with null takes them out of every group.
    /// Groups left empty are removed along with their style.
    /// </summary>
    public static IEditCommand SetRhymeGroup(IReadOnlyCollection<SyllableId> syllables, RhymeGroupId? group, string name = "Change rhyme") => new EditCommand(
        name,
        ChangeScope.Rhymes | ChangeScope.Look,
        project =>
        {
            var set = new HashSet<SyllableId>(syllables);
            ImmutableArray<RhymeGroup> groups = [.. project.Song.Rhymes.Select(g => g with
            {
                Members = [.. g.Members.Where(m => !set.Contains(m.SyllableId)),
                    .. g.Id == group ? syllables.Select(s => new RhymeMember(s, Source.Manual)) : []]
            })];
            return WithRhymes(project, groups);
        });

    /// <summary>A new rhyme group holding the syllables, with a colour that isn't in use yet.</summary>
    public static IEditCommand NewRhymeGroup(IReadOnlyCollection<SyllableId> syllables, string? colour = null) => new EditCommand(
        "New rhyme group",
        ChangeScope.Rhymes | ChangeScope.Look | ChangeScope.Meta,
        project =>
        {
            project = project.AllocateId(out int id);
            var groupId = new RhymeGroupId(id);
            var used = new HashSet<string>(project.Visualisation.Look.Typography.RhymeStyles.Select(s => s.Colour), StringComparer.OrdinalIgnoreCase);
            string pick = colour ?? Palette.FirstOrDefault(c => !used.Contains(c)) ?? Palette[project.Song.Rhymes.Length % Palette.Length];
            var set = new HashSet<SyllableId>(syllables);
            ImmutableArray<RhymeGroup> groups =
            [
                .. project.Song.Rhymes.Select(g => g with { Members = [.. g.Members.Where(m => !set.Contains(m.SyllableId))] }),
                new RhymeGroup { Id = groupId, Name = $"Rhyme {project.Song.Rhymes.Length + 1}", Members = [.. syllables.Select(s => new RhymeMember(s))] }
            ];
            Typography typography = project.Visualisation.Look.Typography;
            project = project with
            {
                Visualisation = project.Visualisation with
                {
                    Look = project.Visualisation.Look with
                    {
                        Typography = typography with { RhymeStyles = typography.RhymeStyles.Add(new RhymeStyle { Group = groupId, Colour = pick }) }
                    }
                }
            };
            return WithRhymes(project, groups);
        });

    /// <summary>Changes how a rhyme group looks; adds a style for a group that has none.</summary>
    public static IEditCommand SetRhymeStyle(RhymeGroupId group, Func<RhymeStyle, RhymeStyle> update, string name = "Change rhyme colour") => new EditCommand(
        name,
        ChangeScope.Look,
        project =>
        {
            Typography typography = project.Visualisation.Look.Typography;
            int i = typography.RhymeStyles.IndexOf(typography.RhymeStyles.FirstOrDefault(s => s.Group == group));
            RhymeStyle current = i >= 0 ? typography.RhymeStyles[i] : new RhymeStyle { Group = group };
            RhymeStyle updated = update(current) with { Group = group };
            if (i >= 0 && updated == current)
                return project;
            ImmutableArray<RhymeStyle> styles = i >= 0 ? typography.RhymeStyles.SetItem(i, updated) : typography.RhymeStyles.Add(updated);
            return project with
            {
                Visualisation = project.Visualisation with
                {
                    Look = project.Visualisation.Look with { Typography = typography with { RhymeStyles = styles } }
                }
            };
        });

    public static IEditCommand RenameRhymeGroup(RhymeGroupId group, string newName) => new EditCommand(
        "Rename rhyme group",
        ChangeScope.Rhymes,
        project =>
        {
            ImmutableArray<RhymeGroup> groups = [.. project.Song.Rhymes.Select(g => g.Id == group ? g with { Name = newName } : g)];
            return groups.SequenceEqual(project.Song.Rhymes) ? project : project with { Song = project.Song with { Rhymes = groups } };
        });

    /// <summary>Moves every member of <paramref name="from"/> into <paramref name="into"/> and removes <paramref name="from"/>.</summary>
    public static IEditCommand MergeRhymeGroups(RhymeGroupId from, RhymeGroupId into) => new EditCommand(
        "Merge rhyme groups",
        ChangeScope.Rhymes | ChangeScope.Look,
        project =>
        {
            RhymeGroup? source = project.Song.Rhymes.FirstOrDefault(g => g.Id == from);
            if (source is null || from == into || project.Song.Rhymes.All(g => g.Id != into))
                return project;
            ImmutableArray<RhymeGroup> groups = [.. project.Song.Rhymes.Select(g => g.Id == into
                ? g with { Members = [.. g.Members, .. source.Members.Where(m => g.Members.All(x => x.SyllableId != m.SyllableId))] }
                : g.Id == from ? g with { Members = [] } : g)];
            return WithRhymes(project, groups);
        });

    public static IEditCommand DeleteRhymeGroup(RhymeGroupId group) => new EditCommand(
        "Delete rhyme group",
        ChangeScope.Rhymes | ChangeScope.Look,
        project => WithRhymes(project, [.. project.Song.Rhymes.Select(g => g.Id == group ? g with { Members = [] } : g)]));

    /// <summary>Distinct, readable highlight colours offered to new groups.</summary>
    public static readonly string[] Palette =
    [
        "#E07A5F", "#3D9BE9", "#F2C14E", "#81B29A", "#C77DFF", "#F28482", "#4CC9F0", "#FFB703", "#90BE6D", "#B5838D"
    ];

    /// <summary>The rhymes, with empty groups (and their styles) removed.</summary>
    private static Project WithRhymes(Project project, ImmutableArray<RhymeGroup> groups)
    {
        ImmutableArray<RhymeGroup> kept = [.. groups.Where(g => !g.Members.IsEmpty)];
        var alive = new HashSet<RhymeGroupId>(kept.Select(g => g.Id));
        Typography typography = project.Visualisation.Look.Typography;
        ImmutableArray<RhymeStyle> styles = [.. typography.RhymeStyles.Where(s => alive.Contains(s.Group))];
        bool same = kept.Length == project.Song.Rhymes.Length && kept.Zip(project.Song.Rhymes).All(p => p.First.Id == p.Second.Id && p.First.Members.SequenceEqual(p.Second.Members))
            && styles.Length == typography.RhymeStyles.Length;
        if (same)
            return project;
        return project with
        {
            Song = project.Song with { Rhymes = kept },
            Visualisation = project.Visualisation with
            {
                Look = project.Visualisation.Look with { Typography = typography with { RhymeStyles = styles } }
            }
        };
    }
}
