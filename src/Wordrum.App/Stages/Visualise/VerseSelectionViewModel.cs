using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Scene;
using GlyphRun = Wordrum.Layout.Scene.GlyphRun;

namespace Wordrum.App.Stages.Visualise;

/// <summary>
/// One rhyme group in the Rhymes list: its colour and how it's highlighted, all editable. Items are updated in place
/// (<see cref="Update"/>) rather than rebuilt, so a dropdown being used isn't destroyed by the edit it makes.
/// </summary>
public sealed partial class RhymeGroupItem(VerseSelectionViewModel owner, RhymeGroup group, RhymeStyle style) : ObservableObject
{
    private RhymeGroup group = group;
    private RhymeStyle style = style;

    public RhymeGroupId Id { get; } = group.Id;

    public int Members => group.Members.Length;

    public static HighlightMode[] HighlightModes { get; } = Enum.GetValues<HighlightMode>();

    /// <summary>Takes the group's latest state, raising change notifications only for what changed.</summary>
    public void Update(RhymeGroup newGroup, RhymeStyle newStyle)
    {
        RhymeGroup oldGroup = group;
        RhymeStyle oldStyle = style;
        group = newGroup;
        style = newStyle;
        if (oldGroup.Name != newGroup.Name)
            OnPropertyChanged(nameof(Name));
        if (oldGroup.Members.Length != newGroup.Members.Length)
        {
            OnPropertyChanged(nameof(Members));
            OnPropertyChanged(nameof(Summary));
        }
        if (oldStyle.Colour != newStyle.Colour)
        {
            OnPropertyChanged(nameof(Colour));
            OnPropertyChanged(nameof(Swatch));
        }
        if (oldStyle.Mode != newStyle.Mode)
            OnPropertyChanged(nameof(Mode));
        if (oldStyle.Visible != newStyle.Visible)
            OnPropertyChanged(nameof(Visible));
    }

    public string Name
    {
        get => group.Name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != group.Name)
                owner.Execute(VerseCommands.RenameRhymeGroup(Id, value.Trim()));
        }
    }

    public string Colour
    {
        get => style.Colour;
        set
        {
            if (Color.TryParse(value?.Trim(), out Color c))
                owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Colour = $"#{c.R:X2}{c.G:X2}{c.B:X2}" }));
            else
                OnPropertyChanged();
        }
    }

    public IBrush Swatch => Color.TryParse(style.Colour, out Color c) ? new SolidColorBrush(c) : Brushes.Gray;

    public HighlightMode Mode
    {
        get => style.Mode;
        set
        {
            if (value != style.Mode)
                owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Mode = value }, "Change rhyme highlight"));
        }
    }

    public bool Visible
    {
        get => style.Visible;
        set
        {
            if (value != style.Visible)
                owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Visible = value }, value ? "Show rhyme" : "Hide rhyme"));
        }
    }

    public string Summary => $"{Members} syllable{(Members == 1 ? "" : "s")}";

    public override string ToString() => group.Name;

    [RelayCommand]
    private void Delete() => owner.Execute(VerseCommands.DeleteRhymeGroup(Id));

    /// <summary>Puts the selected syllables in this group.</summary>
    [RelayCommand]
    private void AddSelection() => owner.AssignSelection(Id);
}

/// <summary>
/// The Lyrics inspector's view of the display selection (Docs/PLAN.md §8, Lyrics mode): the selected words' row mode
/// and pinned row, their rhyme group, and the list of rhyme groups with their looks.
/// </summary>
public sealed partial class VerseSelectionViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly DisplayEngine display;
    private bool syncing;

    public VerseSelectionViewModel(ProjectWorkspace workspace, DisplayEngine display, VerseSelection selection)
    {
        this.workspace = workspace;
        this.display = display;
        Selection = selection;
        selection.Changed += (_, _) =>
        {
            MoveMessage = "";
            Refresh();
        };
        display.SceneChanged += (_, _) => OnPropertyChanged(nameof(RowSummary));
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace || (e.Scope & (ChangeScope.Rhymes | ChangeScope.Look | ChangeScope.Layout | ChangeScope.Lyrics)) != 0)
                Refresh();
        };
        Refresh();
    }

    public VerseSelection Selection { get; }

    public ObservableCollection<RhymeGroupItem> Groups { get; } = [];

    public HighlightMode[] HighlightModes { get; } = Enum.GetValues<HighlightMode>();

    public bool HasSelection => !Selection.IsEmpty;

    /// <summary>"block · clock (2 syllables)" or a hint.</summary>
    public string SelectionText
    {
        get
        {
            if (Selection.IsEmpty || workspace.Project is not { } project)
                return "Click a syllable on the display to select it. Shift+click adds more; double-click selects a whole word.";
            var texts = project.Song.Lyrics.AllSyllables().Where(s => Selection.Syllables.Contains(s.Id)).Select(s => s.Text).ToList();
            string shown = string.Join(" · ", texts.Take(8)) + (texts.Count > 8 ? " …" : "");
            return $"{shown}  ({texts.Count} syllable{(texts.Count == 1 ? "" : "s")}, {Selection.Words.Count} word{(Selection.Words.Count == 1 ? "" : "s")})";
        }
    }

    // ---------- Rows ----------

    [ObservableProperty]
    private bool pinRow;

    [ObservableProperty]
    private decimal pinnedRow = 1;

    /// <summary>Where the first selected word sits now: "Row 3 of its verse (chosen automatically)".</summary>
    public string RowSummary
    {
        get
        {
            if (Selection.IsEmpty || Selection.Words is not [var first, ..])
                return "";
            CompiledScene scene = display.Scene;
            GlyphRun? run = scene.Runs.FirstOrDefault(r => r.Word == first.Id && r.IsPrimary);
            if (run is null)
                return "Not shown (outside every section or not yet timed).";
            int k = scene.Rows[run.Row].IndexInSection + 1;
            bool pinned = workspace.Project?.Visualisation.Layout.WordRows.GetValueOrDefault(first.Id)?.RowChoice is not null;
            return $"Row {k} of its section ({(pinned ? "pinned" : "chosen automatically")}).";
        }
    }

    /// <summary>Why some of the words couldn't move, after Up or Down.</summary>
    [ObservableProperty]
    private string moveMessage = "";

    /// <summary>Moves the selected words up a row (to the row before), pinning them there.</summary>
    [RelayCommand]
    private void MoveUp() => MoveRows(-1);

    /// <summary>Moves the selected words down a row (to the row after), pinning them there.</summary>
    [RelayCommand]
    private void MoveDown() => MoveRows(+1);

    /// <summary>The Up and Down arrow keys: moves the selection a row. True if handled.</summary>
    public bool MoveByKey(int delta)
    {
        if (Selection.IsEmpty)
            return false;
        MoveRows(delta);
        return true;
    }

    /// <summary>
    /// Pins each selected word one row before or after the row it's on now, within its section. Words may go to rows where
    /// they're off screen; only the first and last rows of the verse stop them.
    /// </summary>
    private void MoveRows(int delta)
    {
        if (Selection.IsEmpty || workspace.Project is not { } project)
            return;
        CompiledScene scene = display.Scene;
        var choices = new Dictionary<WordId, int>();
        int stuck = 0;
        foreach (Word word in Selection.Words)
        {
            GlyphRun? run = scene.Runs.FirstOrDefault(r => r.Word == word.Id && r.IsPrimary);
            if (run is null || word.Syllables.IsEmpty)
            {
                stuck++;
                continue;
            }
            CompiledRow now = scene.Rows[run.Row];
            int target = now.IndexInSection + delta;
            bool exists = target >= 0 && scene.Rows.Any(r => r.Section == now.Section && r.IndexInSection == target);
            if (exists)
                choices[word.Id] = target;
            else
                stuck++;
        }
        if (choices.Count > 0)
            Execute(VerseCommands.SetWordRowChoices(choices, delta < 0 ? "Move up a row" : "Move down a row"));
        MoveMessage = stuck == 0 ? ""
            : choices.Count == 0 ? $"Can't move {(delta < 0 ? "up: this is the section's first row" : "down: this is the section's last row")}."
            : $"{stuck} word{(stuck == 1 ? "" : "s")} couldn't move {(delta < 0 ? "up past the section's first row" : "down past the section's last row")}.";
    }

    partial void OnPinRowChanged(bool value)
    {
        // Pinning starts from the row the word is on now, so nothing jumps.
        if (value && !syncing && CurrentRow() is int now)
        {
            syncing = true;
            PinnedRow = now;
            syncing = false;
        }
        ApplyRows();
    }

    partial void OnPinnedRowChanged(decimal value)
    {
        if (PinRow)
            ApplyRows();
    }

    private void ApplyRows()
    {
        if (syncing || Selection.IsEmpty)
            return;
        Execute(VerseCommands.SetWordRows([.. Selection.Words.Select(w => w.Id)], PinRow ? (int)PinnedRow - 1 : null, PinRow ? "Pin row" : "Unpin row"));
    }

    private int? CurrentRow()
    {
        if (Selection.Words is not [var first, ..])
            return null;
        CompiledScene scene = display.Scene;
        GlyphRun? run = scene.Runs.FirstOrDefault(r => r.Word == first.Id && r.IsPrimary);
        return run is null ? null : scene.Rows[run.Row].IndexInSection + 1;
    }

    // ---------- Notes (dragging edges on the display, split and merge) ----------

    /// <summary>The selected syllable, when exactly one is selected and it has a note; its edges can be dragged.</summary>
    public Syllable? SingleSyllable =>
        Selection.Syllables.Count == 1 && workspace.Project is { } project
            ? project.Song.Lyrics.AllSyllables().FirstOrDefault(s => s.Id == Selection.Syllables.First() && s.IsPlaced)
            : null;

    /// <summary>Moves the start or end of a syllable's note (and the neighbouring note that touches it) to a beat.</summary>
    public void MoveNoteEdge(SyllableId syllable, bool start, double beat)
    {
        if (workspace.Project is { } project && RhythmCommands.NoteOf(project, syllable) is int note)
            Execute(RhythmCommands.MoveNoteEdge(note, start, Tick.FromBeats(beat)));
    }

    /// <summary>Splits the selected syllable's note in two. The lyrics follow the rhythm, so later syllables move along one note.</summary>
    [RelayCommand(CanExecute = nameof(CanSplit))]
    private void SplitNote()
    {
        if (SingleSyllable is { } syllable && workspace.Project is { } project && RhythmCommands.NoteOf(project, syllable.Id) is int note)
            Execute(RhythmCommands.Subdivide(note, note, 2));
    }

    private bool CanSplit() => SingleSyllable is not null;

    /// <summary>Merges the notes from the first selected syllable's to the last's into one.</summary>
    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void MergeNotes()
    {
        if (workspace.Project is not { } project)
            return;
        int[] notes = [.. Selection.Syllables.Select(id => RhythmCommands.NoteOf(project, id)).OfType<int>().Order()];
        if (notes.Length >= 2)
            Execute(RhythmCommands.Subdivide(notes[0], notes[^1], 1));
    }

    private bool CanMerge() => Selection.Syllables.Count >= 2;

    // ---------- Styles ----------

    internal const string FollowSong = "Follow the song";

    /// <summary>"Follow the song" and every style.</summary>
    public ObservableCollection<StyleChoice> StyleChoices { get; } = [];

    [ObservableProperty]
    private StyleChoice? ownStyle;

    [ObservableProperty]
    private StyleChoice? ownPreStyle;

    [ObservableProperty]
    private StyleChoice? ownActiveStyle;

    [ObservableProperty]
    private StyleChoice? ownPostStyle;

    partial void OnOwnStyleChanged(StyleChoice? value) => SetOwnStyle(value, (d, id) => d with { Style = id });
    partial void OnOwnPreStyleChanged(StyleChoice? value) => SetOwnStyle(value, (d, id) => d with { PreStyle = id });
    partial void OnOwnActiveStyleChanged(StyleChoice? value) => SetOwnStyle(value, (d, id) => d with { ActiveStyle = id });
    partial void OnOwnPostStyleChanged(StyleChoice? value) => SetOwnStyle(value, (d, id) => d with { PostStyle = id });

    private void SetOwnStyle(StyleChoice? value, Func<SyllableDisplay, StyleId?, SyllableDisplay> change)
    {
        if (syncing || value is null || Selection.IsEmpty)
            return;
        Execute(StyleCommands.SetSyllableStyles([.. Selection.Syllables], d => change(d, value.Id)));
    }

    // ---------- Transition and lead-in ----------
    // The selected syllables' own transition and lead-in; "the song's" (null) follows the Entrance settings.

    /// <summary>A transition the selection can use; a null kind follows the song's.</summary>
    public sealed record TransitionChoice(TransitionKind? Kind, string Name)
    {
        public override string ToString() => Name;
    }

    public TransitionChoice[] TransitionChoices { get; } =
        [new(null, "The song's"), .. Enum.GetValues<TransitionKind>().Select(k => new TransitionChoice(k, k.ToString()))];

    [ObservableProperty]
    private TransitionChoice? ownTransition;

    partial void OnOwnTransitionChanged(TransitionChoice? value)
    {
        if (syncing || value is null || Selection.IsEmpty)
            return;
        Execute(StyleCommands.SetSyllableTransition([.. Selection.Syllables], value.Kind));
    }

    /// <summary>Whether the selection has its own lead-in (otherwise it uses the song's).</summary>
    [ObservableProperty]
    private bool ownLeadIn;

    /// <summary>The selection's own lead-in, in beats.</summary>
    [ObservableProperty]
    private decimal leadInBeats;

    partial void OnOwnLeadInChanged(bool value) => ApplyLeadIn();

    partial void OnLeadInBeatsChanged(decimal value)
    {
        if (OwnLeadIn)
            ApplyLeadIn();
    }

    private void ApplyLeadIn()
    {
        if (syncing || Selection.IsEmpty)
            return;
        Execute(LyricsCommands.SetLeadIns([.. Selection.Syllables], OwnLeadIn ? Tick.FromBeats(Math.Max(0, (double)LeadInBeats)) : null));
    }

    /// <summary>Shows the first selected syllable's transition and lead-in (it stands for the selection).</summary>
    private void SyncTiming(Project? project)
    {
        Syllable? first = project?.Song.Lyrics.AllSyllables().FirstOrDefault(s => Selection.Syllables.Contains(s.Id));
        TransitionKind? kind = first is null ? null : project!.Visualisation.Look.LyricDisplay.SyllableOverrides.GetValueOrDefault(first.Id)?.Transition;
        OwnTransition = TransitionChoices.First(c => c.Kind == kind);
        OwnLeadIn = first?.LeadIn is not null;
        LeadInBeats = Math.Round((decimal)(first?.LeadIn?.Beats ?? project?.Visualisation.Look.LyricDisplay.DefaultLeadInBeats ?? 0.2), 3);
    }

    private void SyncStyles(Project? project)
    {
        Typography typography = project?.Visualisation.Look.Typography ?? new Typography();
        var choices = new List<StyleChoice> { new(null, FollowSong) };
        choices.AddRange((typography.Styles.IsDefaultOrEmpty ? [StyleResolver.Style(typography, null)] : typography.Styles.ToArray())
            .Select(s => new StyleChoice(s.Id, s.Name.Length > 0 ? s.Name : "Unnamed")));
        StylesViewModel.SyncChoices(StyleChoices, choices);
        StyleChoice Choice(StyleId? id) => StyleChoices.FirstOrDefault(c => c.Id == id) ?? StyleChoices[0];

        // The first selected syllable's styles stand for the selection.
        SyllableDisplay? own = Selection.Syllables.Count > 0 && project is not null
            ? project.Song.Lyrics.AllSyllables().Where(s => Selection.Syllables.Contains(s.Id))
                .Select(s => project.Visualisation.Look.LyricDisplay.SyllableOverrides.GetValueOrDefault(s.Id)).FirstOrDefault()
            : null;
        OwnStyle = Choice(own?.Style);
        OwnPreStyle = Choice(own?.PreStyle);
        OwnActiveStyle = Choice(own?.ActiveStyle);
        OwnPostStyle = Choice(own?.PostStyle);
    }

    // ---------- Rhymes ----------

    /// <summary>The selection's rhyme group, when all of it is in one.</summary>
    public string SelectionRhyme
    {
        get
        {
            if (Selection.IsEmpty || workspace.Project is not { } project)
                return "";
            var groups = project.Song.Rhymes.Where(g => g.Members.Any(m => Selection.Syllables.Contains(m.SyllableId))).ToList();
            return groups.Count switch
            {
                0 => "Not in a rhyme group.",
                1 => $"In \"{groups[0].Name}\".",
                _ => $"In {groups.Count} rhyme groups."
            };
        }
    }

    public void AssignSelection(RhymeGroupId group)
    {
        if (!Selection.IsEmpty)
            Execute(VerseCommands.SetRhymeGroup([.. Selection.Syllables], group, "Add to rhyme group"));
    }

    [RelayCommand]
    private void NewGroup()
    {
        if (!Selection.IsEmpty)
            Execute(VerseCommands.NewRhymeGroup([.. Selection.Syllables]));
    }

    [RelayCommand]
    private void RemoveFromGroups()
    {
        if (!Selection.IsEmpty)
            Execute(VerseCommands.SetRhymeGroup([.. Selection.Syllables], null, "Remove from rhyme group"));
    }

    [RelayCommand]
    private void ClearSelection() => Selection.Set([]);

    /// <summary>
    /// Suggests rhyme groups for every verse by vowel sound, as one undoable edit. Replaces earlier suggestions;
    /// syllables you put in a group stay where they are.
    /// </summary>
    [RelayCommand]
    private void SuggestRhymes()
    {
        if (workspace.Project is not { } project)
            return;
        var suggestions = Workspace.RhymeSuggestions.For(project, display.SharedWords);
        int members = suggestions.Sum(s => s.Members.Count);
        bool changed = Execute(VerseCommands.ApplyRhymeSuggestions(suggestions));
        workspace.Report(suggestions.Count == 0
            ? "No rhymes found to suggest: they need stressed syllables with the same vowel within two bars."
            : changed
                ? $"Suggested {suggestions.Count} rhyme group{(suggestions.Count == 1 ? "" : "s")} ({members} syllables). Your own groups are kept; Undo takes the suggestions back."
                : "The suggestions are already applied.");
    }

    /// <summary>Takes out every suggested (automatic) rhyme member, keeping the ones you placed.</summary>
    [RelayCommand]
    private void ClearSuggestedRhymes() => Execute(VerseCommands.ClearSuggestedRhymes());

    public bool Execute(IEditCommand command) => workspace.Execute(command);

    /// <summary>
    /// Brings the Rhymes list up to date in place: existing rows are updated, new groups added and deleted ones
    /// removed. Rebuilding the list would destroy the control the user is editing mid-click.
    /// </summary>
    private void SyncGroups(Project? project)
    {
        IReadOnlyList<RhymeGroup> groups = project is null ? [] : project.Song.Rhymes;
        var keep = groups.Select(g => g.Id).ToHashSet();
        for (int i = Groups.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Groups[i].Id))
                Groups.RemoveAt(i);
        }
        for (int i = 0; i < groups.Count; i++)
        {
            RhymeGroup group = groups[i];
            RhymeStyle style = project!.Visualisation.Look.Typography.RhymeStyles.FirstOrDefault(s => s.Group == group.Id) ?? new RhymeStyle { Group = group.Id };
            int at = -1;
            for (int j = 0; j < Groups.Count; j++)
            {
                if (Groups[j].Id == group.Id)
                {
                    at = j;
                    break;
                }
            }
            if (at < 0)
            {
                Groups.Insert(Math.Min(i, Groups.Count), new RhymeGroupItem(this, group, style));
                continue;
            }
            Groups[at].Update(group, style);
            if (at != i && i < Groups.Count)
                Groups.Move(at, i);
        }
    }

    private void Refresh()
    {
        syncing = true;
        try
        {
            Project? project = workspace.Project;
            SyncGroups(project);
            SyncStyles(project);
            SyncTiming(project);

            // The first selected word's row settings stand for the selection.
            WordRow? row = Selection.Words is [var first, ..] && project is not null ? project.Visualisation.Layout.WordRows.GetValueOrDefault(first.Id) : null;
            PinRow = row?.RowChoice is not null;
            PinnedRow = (row?.RowChoice ?? 0) + 1;
        }
        finally
        {
            syncing = false;
        }
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectionRhyme));
        OnPropertyChanged(nameof(RowSummary));
        NewGroupCommand.NotifyCanExecuteChanged();
        SplitNoteCommand.NotifyCanExecuteChanged();
        MergeNotesCommand.NotifyCanExecuteChanged();
    }
}
