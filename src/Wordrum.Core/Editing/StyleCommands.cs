using System.Collections.Immutable;
using Wordrum.Core.Model;

namespace Wordrum.Core.Editing;

/// <summary>Lyric styles, their fonts, and which style syllables use when. Each is one undoable command.</summary>
public static class StyleCommands
{
    /// <summary>Adds a style: a copy of <paramref name="from"/> (or the base style) with a new name.</summary>
    public static IEditCommand AddStyle(string name, StyleId? from = null) => new EditCommand(
        $"Add style \"{name}\"",
        ChangeScope.Look | ChangeScope.Meta,
        project =>
        {
            project = WithBase(project);
            Typography typography = project.Visualisation.Look.Typography;
            LyricStyle source = StyleResolver.Style(typography, from);
            project = project.AllocateId(out int id);
            return WithTypography(project, typography with { Styles = typography.Styles.Add(source with { Id = new StyleId(id), Name = name }) });
        });

    public static IEditCommand UpdateStyle(StyleId id, Func<LyricStyle, LyricStyle> update, string name = "Edit style") => new EditCommand(
        name,
        ChangeScope.Look,
        project =>
        {
            Typography typography = project.Visualisation.Look.Typography;
            int i = typography.Styles.IsDefault ? -1 : typography.Styles.Select(s => s.Id).ToList().IndexOf(id);
            if (i < 0)
                return project;
            LyricStyle updated = update(typography.Styles[i]);
            return updated == typography.Styles[i] ? project : WithTypography(project, typography with { Styles = typography.Styles.SetItem(i, updated) });
        });

    /// <summary>Deletes a style (never the base style). Everything that used it goes back to following the song.</summary>
    public static IEditCommand DeleteStyle(StyleId id) => new EditCommand(
        "Delete style",
        ChangeScope.Look,
        project =>
        {
            Typography typography = project.Visualisation.Look.Typography;
            if (typography.Styles.IsDefaultOrEmpty || typography.Styles[0].Id == id || !typography.Styles.Any(s => s.Id == id))
                return project;
            StyleId? Clear(StyleId? s) => s == id ? null : s;
            LyricDisplay display = project.Visualisation.Look.LyricDisplay;
            var overrides = ImmutableDictionary.CreateBuilder<SyllableId, SyllableDisplay>();
            foreach ((SyllableId syllable, SyllableDisplay own) in display.SyllableOverrides)
            {
                var cleared = new SyllableDisplay { Style = Clear(own.Style), PreStyle = Clear(own.PreStyle), ActiveStyle = Clear(own.ActiveStyle), PostStyle = Clear(own.PostStyle) };
                if (!cleared.IsEmpty)
                    overrides[syllable] = cleared;
            }
            display = display with
            {
                PreStyle = Clear(display.PreStyle),
                ActiveStyle = Clear(display.ActiveStyle),
                PostStyle = Clear(display.PostStyle),
                StressedStyle = Clear(display.StressedStyle),
                SyllableOverrides = overrides.ToImmutable()
            };
            project = WithTypography(project, typography with { Styles = typography.Styles.RemoveAll(s => s.Id == id) });
            return project with { Visualisation = project.Visualisation with { Look = project.Visualisation.Look with { LyricDisplay = display } } };
        });

    /// <summary>
    /// Sets a style's font: an installed family, a font file, or neither (the built-in font). The font is added to the
    /// project's fonts the first time it's used.
    /// </summary>
    public static IEditCommand SetFont(StyleId style, string? family, string? path = null) => new EditCommand(
        "Change font",
        ChangeScope.Look | ChangeScope.Meta,
        project =>
        {
            project = WithBase(project);
            FontId? font = null;
            if (!string.IsNullOrEmpty(family) || !string.IsNullOrEmpty(path))
            {
                Typography typography = project.Visualisation.Look.Typography;
                ImmutableArray<FontRef> fonts = typography.Fonts.IsDefault ? [] : typography.Fonts;
                FontRef? existing = fonts.FirstOrDefault(f => string.IsNullOrEmpty(path)
                    ? string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase) && f.Path.Length == 0
                    : string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    project = project.AllocateId(out int id);
                    existing = new FontRef { Id = new FontId(id), Family = path is null ? family ?? "" : "", Path = path ?? "" };
                    project = WithTypography(project, typography with { Fonts = fonts.Add(existing) });
                }
                font = existing.Id;
            }
            StyleId target = style == default ? project.Visualisation.Look.Typography.Styles[0].Id : style;
            return UpdateStyle(target, s => s with { Font = font }).Apply(project);
        });

    /// <summary>Points fonts at new files (font id → path), e.g. once they've been copied into the project package.</summary>
    public static IEditCommand SetFontPaths(IReadOnlyDictionary<FontId, string> paths) => new EditCommand(
        "Copy fonts into the project",
        ChangeScope.Look,
        project =>
        {
            Typography typography = project.Visualisation.Look.Typography;
            if (typography.Fonts.IsDefaultOrEmpty || !typography.Fonts.Any(f => paths.ContainsKey(f.Id)))
                return project;
            return WithTypography(project, typography with
            {
                Fonts = [.. typography.Fonts.Select(f => paths.TryGetValue(f.Id, out string? path) ? f with { Path = path } : f)]
            });
        });

    /// <summary>The song's style for a phase (null: syllables keep their own style).</summary>
    public static IEditCommand SetPhaseStyle(SyllablePhase phase, StyleId? style) => SetDisplay(
        "Set phase style",
        d => phase switch
        {
            SyllablePhase.Pre => d with { PreStyle = style },
            SyllablePhase.Active => d with { ActiveStyle = style },
            _ => d with { PostStyle = style }
        });

    public static IEditCommand SetStressedStyle(StyleId? style) => SetDisplay("Set stressed style", d => d with { StressedStyle = style });

    /// <summary>Changes the selected syllables' own styles. Syllables left with no style of their own are dropped from the list.</summary>
    public static IEditCommand SetSyllableStyles(IReadOnlyCollection<SyllableId> syllables, Func<SyllableDisplay, SyllableDisplay> change, string name = "Set syllable style") => SetDisplay(
        name,
        d =>
        {
            var overrides = d.SyllableOverrides;
            foreach (SyllableId syllable in syllables)
            {
                SyllableDisplay updated = change(overrides.GetValueOrDefault(syllable) ?? new SyllableDisplay());
                overrides = updated.IsEmpty ? overrides.Remove(syllable) : overrides.SetItem(syllable, updated);
            }
            return d with { SyllableOverrides = overrides };
        });

    /// <summary>Sets the syllables' own transition, or with null makes them follow the song's again.</summary>
    public static IEditCommand SetSyllableTransition(IReadOnlyCollection<SyllableId> syllables, TransitionKind? transition) =>
        SetSyllableStyles(syllables, d => d with { Transition = transition }, transition is null ? "Use the song's transition" : $"Transition: {transition}");

    private static IEditCommand SetDisplay(string name, Func<LyricDisplay, LyricDisplay> change) => new EditCommand(
        name,
        ChangeScope.Look,
        project =>
        {
            LyricDisplay before = project.Visualisation.Look.LyricDisplay;
            LyricDisplay after = change(before);
            return after == before || (after with { SyllableOverrides = before.SyllableOverrides } == before && after.SyllableOverrides.SequenceEqual(before.SyllableOverrides))
                ? project
                : project with { Visualisation = project.Visualisation with { Look = project.Visualisation.Look with { LyricDisplay = after } } };
        });

    /// <summary>Makes sure the base style exists with an id, so other styles can be added after it.</summary>
    private static Project WithBase(Project project)
    {
        Typography typography = project.Visualisation.Look.Typography;
        if (!typography.Styles.IsDefaultOrEmpty)
            return project;
        project = project.AllocateId(out int id);
        return WithTypography(project, typography with { Styles = [StyleResolver.Style(typography, null) with { Id = new StyleId(id), Name = "Base" }] });
    }

    private static Project WithTypography(Project project, Typography typography) => project with
    {
        Visualisation = project.Visualisation with { Look = project.Visualisation.Look with { Typography = typography } }
    };
}
