using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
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
        if (oldStyle.Colour != newStyle.Colour && pendingColour is null)
        {
            OnPropertyChanged(nameof(Colour));
            OnPropertyChanged(nameof(Swatch));
            OnPropertyChanged(nameof(PickerColour));
        }
        if (oldStyle.Mode != newStyle.Mode)
            OnPropertyChanged(nameof(Mode));
        if (oldStyle.Padding != newStyle.Padding)
            OnPropertyChanged(nameof(PaddingPercent));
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

    private Color? pendingColour;
    private Avalonia.Threading.DispatcherTimer? colourTimer;

    /// <summary>
    /// The colour wheel's colour. Dragging around the wheel sends many colours; the swatch follows at once, and the colour
    /// is saved (and the display updated) as one undoable change once it stops changing.
    /// </summary>
    public Color PickerColour
    {
        get => pendingColour ?? (Color.TryParse(style.Colour, out Color c) ? c : Colors.White);
        set
        {
            if (value == PickerColour)
                return;
            pendingColour = value;
            OnPropertyChanged(nameof(Swatch));
            colourTimer ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(350), Avalonia.Threading.DispatcherPriority.Normal, (_, _) => CommitColour());
            colourTimer.Stop();
            colourTimer.Start();
        }
    }

    /// <summary>Saves a colour picked on the wheel.</summary>
    public void CommitColour()
    {
        colourTimer?.Stop();
        if (pendingColour is not { } c)
            return;
        pendingColour = null;
        string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        if (!string.Equals(hex, style.Colour, StringComparison.OrdinalIgnoreCase))
            owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Colour = hex }));
    }

    public HighlightMode Mode
    {
        get => style.Mode;
        set
        {
            if (value != style.Mode)
                owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Mode = value }, "Change rhyme highlight"));
        }
    }

    public decimal PaddingPercent
    {
        get => Math.Round((decimal)style.Padding * 100, 2);
        set => owner.Execute(VerseCommands.SetRhymeStyle(Id, s => s with { Padding = (double)value / 100 }, "Change rhyme padding"));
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

    public RowMode[] RowModes { get; } = Enum.GetValues<RowMode>();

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
    private RowMode rowMode;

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
                return "Not shown (outside every verse or not yet timed).";
            int k = scene.Rows[run.Row].Frame.K + 1;
            bool pinned = workspace.Project?.Visualisation.Layout.WordRows.GetValueOrDefault(first.Id)?.RowChoice is not null;
            return $"Row {k} of its verse ({(pinned ? "pinned" : "chosen automatically")}).";
        }
    }

    /// <summary>Up and Down are offered for words on a single row.</summary>
    public bool IsSimple => RowMode == RowMode.Simple;

    /// <summary>Why some of the words couldn't move, after Up or Down.</summary>
    [ObservableProperty]
    private string moveMessage = "";

    partial void OnRowModeChanged(RowMode value)
    {
        OnPropertyChanged(nameof(IsSimple));
        ApplyRows();
    }

    /// <summary>Moves the selected words up a row (to the row before), pinning them there.</summary>
    [RelayCommand]
    private void MoveUp() => MoveRows(-1);

    /// <summary>Moves the selected words down a row (to the row after), pinning them there.</summary>
    [RelayCommand]
    private void MoveDown() => MoveRows(+1);

    /// <summary>The Up and Down arrow keys: moves the selection a row when it's on a single row. True if handled.</summary>
    public bool MoveByKey(int delta)
    {
        if (Selection.IsEmpty || !IsSimple)
            return false;
        MoveRows(delta);
        return true;
    }

    /// <summary>
    /// Pins each selected word one row before or after the row it's on now, within its verse. A word only moves to a row
    /// it can be seen on (at least partly); the others stay where they are.
    /// </summary>
    private void MoveRows(int delta)
    {
        if (Selection.IsEmpty || workspace.Project is not { } project)
            return;
        CompiledScene scene = display.Scene;
        double wordGap = Math.Max(0, scene.Display.WordGapBeats);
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
            int target = now.Frame.K + delta;
            double start = word.Syllables[0].Onset.Beats;
            double end = Math.Max(start, word.Syllables[^1].End.Beats - wordGap);
            bool shown = target >= 0 && scene.Rows.Any(r => r.Section == now.Section && r.Frame.K == target && r.Frame.Shows(start, end));
            if (shown)
                choices[word.Id] = target;
            else
                stuck++;
        }
        if (choices.Count > 0)
            Execute(VerseCommands.SetWordRowChoices(choices, delta < 0 ? "Move up a row" : "Move down a row"));
        MoveMessage = stuck == 0 ? ""
            : choices.Count == 0 ? $"Can't move {(delta < 0 ? "up" : "down")}: there's no row {(delta < 0 ? "above" : "below")} where {(stuck == 1 ? "it" : "they")} would be on screen."
            : $"{stuck} word{(stuck == 1 ? "" : "s")} couldn't move {(delta < 0 ? "up" : "down")}: no row {(delta < 0 ? "above" : "below")} shows {(stuck == 1 ? "it" : "them")}.";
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
        RowMode songDefault = workspace.Project!.Visualisation.Look.LyricDisplay.RowMode;
        Execute(VerseCommands.SetWordRows([.. Selection.Words.Select(w => w.Id)], RowMode == songDefault ? null : RowMode, PinRow ? (int)PinnedRow - 1 : null,
            RowMode == RowMode.Loop ? "Show on every row" : PinRow ? "Pin row" : "Unpin row"));
    }

    private int? CurrentRow()
    {
        if (Selection.Words is not [var first, ..])
            return null;
        CompiledScene scene = display.Scene;
        GlyphRun? run = scene.Runs.FirstOrDefault(r => r.Word == first.Id && r.IsPrimary);
        return run is null ? null : scene.Rows[run.Row].Frame.K + 1;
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

            // The first selected word's row settings stand for the selection.
            WordRow? row = Selection.Words is [var first, ..] && project is not null ? project.Visualisation.Layout.WordRows.GetValueOrDefault(first.Id) : null;
            RowMode = row?.Mode ?? project?.Visualisation.Look.LyricDisplay.RowMode ?? RowMode.Simple;
            PinRow = row?.RowChoice is not null;
            PinnedRow = (row?.RowChoice ?? 0) + 1;
        }
        finally
        {
            syncing = false;
        }
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsSimple));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectionRhyme));
        OnPropertyChanged(nameof(RowSummary));
        NewGroupCommand.NotifyCanExecuteChanged();
    }
}
