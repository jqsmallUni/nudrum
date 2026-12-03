using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Analysis.Language;
using Wordrum.App.Platform;
using Wordrum.App.Stages.BeatGrid;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using LyricsTextFormat = Wordrum.Core.Editing.LyricsText;

namespace Wordrum.App.Stages.Syllables;

public enum SoundPart
{
    Onset,
    Nucleus,
    Coda
}

/// <summary>One syllable of the word being edited in the sound editor.</summary>
public sealed class DraftSyllable(SyllableId id, string spelling, List<string> onset, string nucleus, List<string> coda, int stress, bool isSelected)
{
    public SyllableId Id { get; } = id;
    public string Spelling { get; } = spelling;
    public List<string> Onset { get; } = onset;
    public string Nucleus { get; set; } = nucleus;
    public List<string> Coda { get; } = coda;
    public int Stress { get; set; } = stress;

    /// <summary>The syllable of the selected note (the others are the rest of its word).</summary>
    public bool IsSelected { get; } = isSelected;

    public SyllableSound ToSound() => new([.. Onset], Nucleus, [.. Coda], Stress);
}

/// <summary>A verse to jump to: its name, where it starts on the grid and in the audio.</summary>
public sealed record VerseLink(string Name, Tick Start, double Seconds)
{
    public override string ToString() => Name;
}

/// <summary>A word whose split or sound should be checked.</summary>
public sealed record FlaggedWord(string Word, string Problem, SyllableId FirstSyllable)
{
    public override string ToString() => Problem;
}

/// <summary>One note of the rhythm as the grid draws it: its syllable (if sung and filled), and whether it is selected.</summary>
/// <param name="Stressed">The syllable is stressed (its own correction, else its pronunciation).</param>
public sealed record RhythmCell(int Index, RhythmNote Note, Syllable? Syllable, bool Flagged, bool Stressed = false);

/// <summary>
/// The Syllables page (Docs/PLAN.md §8, Lyrics and Alignment): the lyrics as text, the Transcriber-style rhythm the
/// syllables are poured into, and the selected syllable's sound. Every change is an undoable command.
/// </summary>
public sealed partial class SyllablesViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly ISharedWordList shared;
    private readonly Pronouncer pronouncer = new();
    private Dictionary<SyllableId, (WordReading Reading, int Index, Word Word)> readings = [];

    [ObservableProperty]
    private string lyricsText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionText), nameof(SlideText), nameof(SelectedSyllable), nameof(SelectedWord), nameof(SelectionStressed))]
    [NotifyCanExecuteChangedFor(nameof(SplitCommand), nameof(ToggleRestCommand), nameof(NudgeCommand), nameof(InterpolateCommand),
        nameof(CopyPreviousCommand), nameof(ResetSlideCommand), nameof(ToggleSelectionStressCommand), nameof(ToggleFixedCommand))]
    private (int First, int Last)? selection;

    [ObservableProperty]
    private bool alsoShared;

    public SyllablesViewModel(ProjectWorkspace workspace, ISharedWordList shared, BeatGridViewModel timeline)
    {
        this.workspace = workspace;
        this.shared = shared;
        Timeline = timeline;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace)
                Selection = null;
            if (e.Kind == ChangeKind.Replace || (e.Scope & (ChangeScope.Lyrics | ChangeScope.TempoMap | ChangeScope.Sections)) != 0)
                Refresh();
        };
        Refresh();
    }

    public BeatGridViewModel Timeline { get; }

    public ProjectWorkspace Workspace => workspace;

    public bool HasProject => workspace.HasProject;

    /// <summary>The rhythm's notes with their syllables, for the grid.</summary>
    public IReadOnlyList<RhythmCell> Cells { get; private set; } = [];

    public ObservableCollection<FlaggedWord> Flagged { get; } = [];

    /// <summary>Raised when the cells change, so the grid redraws.</summary>
    public event EventHandler? CellsChanged;

    public bool HasSelection => Selection is not null;

    /// <summary>"3 notes · bar 5" or a hint.</summary>
    public string SelectionText
    {
        get
        {
            if (Selection is not { } s || workspace.Project is not { } project || s.Last >= Cells.Count)
                return "Click a note in the grid; Shift+click to select several.";
            int count = s.Last - s.First + 1;
            BarPosition bar = project.Song.TempoMap.BarAt(Cells[s.First].Note.Start);
            return $"{count} note{(count == 1 ? "" : "s")} · bar {bar.Bar}, beat {bar.BeatInBar + 1}";
        }
    }

    /// <summary>The first selected note's slide: "+12 ms · 0.02 beats".</summary>
    public string SlideText
    {
        get
        {
            if (Selection is not { } s || s.First >= Cells.Count || workspace.Project is not { } project)
                return "";
            RhythmNote note = Cells[s.First].Note;
            double ms = SlideMs(project, note);
            return note.IsRest ? "Rest" : $"Timing {(ms >= 0 ? "+" : "")}{ms:0} ms · {note.Slide.Beats:+0.###;-0.###;0} beats" + (note.IsFixed ? " · fixed" : note.IsDoubtful ? " · doubtful: check by ear" : "");
        }
    }

    /// <summary>The first sung, filled note's syllable in the selection.</summary>
    public Syllable? SelectedSyllable =>
        Selection is { } s ? Cells.Skip(s.First).Take(s.Last - s.First + 1).Select(c => c.Syllable).FirstOrDefault(x => x is not null) : null;

    public string SelectedWord => SelectedSyllable is { } syllable && readings.TryGetValue(syllable.Id, out var r)
        ? $"\"{r.Word.Text}\" · {Describe(r.Reading.Source)}"
        : "";

    // ---------- Lyrics text ----------

    private bool refreshing;

    // The text box updates this when it loses focus; that's when the lyrics are applied.
    partial void OnLyricsTextChanged(string value)
    {
        if (!refreshing)
            ApplyLyrics();
    }

    /// <summary>Applies the edited lyrics text.</summary>
    [RelayCommand]
    public void ApplyLyrics()
    {
        if (workspace.Project is null)
            return;
        workspace.Execute(LyricsCommands.SetText(LyricsText, AutoSplit));
        Refresh();
    }

    private IReadOnlyList<string> AutoSplit(string word, IReadOnlyDictionary<string, WordListEntry> songList) =>
        [.. pronouncer.Read(word, songList, shared.Entries).Syllables.Select(s => s.Spelling)];

    // ---------- Rhythm ----------

    public void Select(int index, bool extend)
    {
        if (index < 0 || index >= Cells.Count)
        {
            Selection = null;
            return;
        }
        Selection = extend && Selection is { } s ? (Math.Min(s.First, index), Math.Max(s.Last, index)) : (index, index);
        LoadDraft();
    }

    /// <summary>When the first selected note is sung (grid + slide), in seconds; null with no selection.</summary>
    public double? SelectionStartSeconds =>
        Selection is { } s && s.First < Cells.Count && workspace.Project is { } project
            ? project.Song.TempoMap.SecondsAt(Cells[s.First].Note.Start + Cells[s.First].Note.Slide)
            : null;

    /// <summary>Moves the selection to the previous or next note.</summary>
    public void Step(int direction)
    {
        int at = Selection is { } s ? (direction < 0 ? s.First : s.Last) + direction : 0;
        Select(Math.Clamp(at, 0, Math.Max(0, Cells.Count - 1)), extend: false);
    }

    private bool CanEditSelection() => Selection is not null;

    // ---------- Select all, reset, copy and paste ----------

    /// <summary>Copied notes, kept for the session so they can be pasted into another verse or project.</summary>
    private static RhythmCommands.RhythmPattern? clipboard;

    /// <summary>Selects every note (Ctrl+A).</summary>
    public void SelectAll()
    {
        if (Cells.Count == 0)
            return;
        Selection = (0, Cells.Count - 1);
        LoadDraft();
    }

    /// <summary>Clears the selected notes to one rest per bar, or per selected part of a bar (Delete).</summary>
    public void ResetSelection()
    {
        if (Selection is not { } s)
            return;
        int before = Cells.Count;
        if (workspace.Execute(RhythmCommands.ResetNotes(s.First, s.Last)))
            Selection = (s.First, Math.Max(s.First, s.Last + Cells.Count - before));
    }

    /// <summary>Copies the selected notes: their lengths, rests and timing (Ctrl+C).</summary>
    public void CopySelection()
    {
        if (Selection is not { } s)
            return;
        clipboard = RhythmCommands.Copy([.. Cells.Select(c => c.Note)], s.First, s.Last);
        if (clipboard is { } copied)
            workspace.Report($"Copied {copied.Notes.Length} note{(copied.Notes.Length == 1 ? "" : "s")} ({copied.Length.Beats:0.##} beats). Select where they go and press Ctrl+V.");
    }

    /// <summary>Pastes the copied notes from the first selected note, replacing what they cover (Ctrl+V).</summary>
    public void PasteAtSelection()
    {
        if (clipboard is not { } pattern)
        {
            workspace.Report("Nothing copied yet: select notes and press Ctrl+C first.");
            return;
        }
        if (Selection is not { } s)
        {
            workspace.Report("Select the note the pasted notes should start at.");
            return;
        }
        int before = Cells.Count;
        Tick start = Cells[s.First].Note.Start;
        if (!workspace.Execute(RhythmCommands.Paste(s.First, pattern)))
            return;
        int last = Cells.ToList().FindLastIndex(c => c.Note.Start < start + pattern.Length);
        Selection = (s.First, Math.Max(s.First, last));
        Tick pasted = Cells[Selection!.Value.Last].Note.End - start;
        if (pasted < pattern.Length)
            workspace.Report($"Pasted {pasted.Beats:0.##} of {pattern.Length.Beats:0.##} beats: the rest would have run past the end of these notes.");
    }

    // ---------- Stress ----------

    /// <summary>A syllable's stress: its own correction if it has one, else how its word is pronounced.</summary>
    private int StressOf(Syllable syllable) =>
        syllable.SoundOverride?.Stress ?? (readings.TryGetValue(syllable.Id, out var r) && r.Index < r.Reading.Syllables.Length ? r.Reading.Syllables[r.Index].Sound.Stress : 0);

    /// <summary>The sung syllables of the selected notes.</summary>
    private IReadOnlyList<Syllable> SelectedSyllables =>
        Selection is { } s ? [.. Cells.Skip(s.First).Take(s.Last - s.First + 1).Select(c => c.Syllable).OfType<Syllable>()] : [];

    /// <summary>True when every selected syllable is stressed (the Stressed button shows pressed).</summary>
    public bool SelectionStressed => SelectedSyllables is { Count: > 0 } selected && selected.All(x => StressOf(x) > 0);

    /// <summary>
    /// Stresses the selected syllables, or unstresses them when they're all stressed already (S). Each change is the
    /// syllable's own correction, kept only where it differs from how the word is pronounced. One undoable edit.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void ToggleSelectionStress()
    {
        IReadOnlyList<Syllable> selected = SelectedSyllables;
        if (selected.Count == 0)
            return;
        int stress = SelectionStressed ? 0 : 1;
        var changes = new Dictionary<SyllableId, SyllableSoundOverride?>();
        foreach (Syllable syllable in selected)
        {
            int pronounced = readings.TryGetValue(syllable.Id, out var r) && r.Index < r.Reading.Syllables.Length ? r.Reading.Syllables[r.Index].Sound.Stress : 0;
            SyllableSoundOverride sound = (syllable.SoundOverride ?? new SyllableSoundOverride()) with { Stress = (stress > 0) == (pronounced > 0) ? null : stress };
            changes[syllable.Id] = sound is { Onset: null, Nucleus: null, Coda: null, Stress: null } ? null : sound;
        }
        workspace.Execute(LyricsCommands.SetSoundOverrides(changes, stress > 0 ? "Stress syllables" : "Unstress syllables"));
        LoadDraft();
    }

    /// <summary>2–9 splits the selection into that many equal notes; 1 merges it into one.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Split(int parts)
    {
        if (Selection is not { } s)
            return;
        if (workspace.Execute(RhythmCommands.Subdivide(s.First, s.Last, parts)))
            Selection = (s.First, s.First + parts - 1);
    }

    /// <summary>For buttons: "2" splits into two.</summary>
    [RelayCommand]
    private void SplitBy(string parts)
    {
        if (int.TryParse(parts, out int n))
            Split(n);
    }

    /// <summary>For buttons: "-10" nudges 10 ms earlier.</summary>
    [RelayCommand]
    private void NudgeBy(string milliseconds)
    {
        if (int.TryParse(milliseconds, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int ms))
            Nudge(ms);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void ToggleRest()
    {
        if (Selection is { } s)
            workspace.Execute(RhythmCommands.ToggleRest(s.First, s.Last));
    }

    /// <summary>Nudges the selection's timing by <paramref name="milliseconds"/>, converted to ticks at the tempo there.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Nudge(int milliseconds)
    {
        if (Selection is not { } s || workspace.Project is not { } project || s.First >= Cells.Count)
            return;
        double beatSeconds = 60 / project.Song.TempoMap.BpmAt(Cells[s.First].Note.Start);
        long ticks = (long)Math.Round(milliseconds / 1000.0 / beatSeconds * Tick.PerBeat);
        if (ticks == 0)
            ticks = Math.Sign(milliseconds);
        workspace.Execute(RhythmCommands.NudgeSlide(s.First, s.Last, new Tick(ticks)));
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void Interpolate()
    {
        if (Selection is { } s)
            workspace.Execute(RhythmCommands.InterpolateSlide(s.First, s.Last));
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void CopyPrevious()
    {
        if (Selection is { } s)
            workspace.Execute(RhythmCommands.CopySlideFromPrevious(s.First, s.Last));
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private void ResetSlide()
    {
        if (Selection is { } s)
            workspace.Execute(RhythmCommands.SetSlide(s.First, s.Last, Tick.Zero));
    }

    /// <summary>
    /// Selects the next (or, with <paramref name="direction"/> -1, previous) note the aligner wasn't sure of after the
    /// selection, wrapping around (N, Shift+N).
    /// </summary>
    public void SelectDoubtful(int direction)
    {
        var doubtful = Cells.Where(c => c.Note.IsDoubtful && !c.Note.IsFixed && !c.Note.IsRest).Select(c => c.Index).ToList();
        if (doubtful.Count == 0)
        {
            workspace.Report("No doubtful notes: the aligner was sure of everything it placed (or you've fixed them).");
            return;
        }
        int from = Selection?.First ?? (direction > 0 ? -1 : Cells.Count);
        int next = direction > 0
            ? doubtful.FirstOrDefault(i => i > from, doubtful[0])
            : doubtful.LastOrDefault(i => i < from, doubtful[^1]);
        Select(next, false);
        workspace.Report($"Doubtful note {doubtful.IndexOf(next) + 1} of {doubtful.Count}. Listen: if it's wrong, move it (that fixes it); if it's right, press F to fix it as it is.");
    }

    /// <summary>
    /// Fixes the selected notes' timing so aligning the verse again keeps them and aligns the rest around them, or
    /// unfixes them (F). Editing a note's timing fixes it anyway.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void ToggleFixed()
    {
        if (Selection is { } s)
            workspace.Execute(RhythmCommands.ToggleFixed(s.First, s.Last));
    }

    // ---------- Verses ----------

    /// <summary>The verses (song sections), to jump to.</summary>
    public ObservableCollection<VerseLink> Verses { get; } = [];

    /// <summary>Asks the view to scroll the grid to a bar.</summary>
    public event EventHandler<int>? ScrollToBarRequested;

    /// <summary>Moves the playhead to the verse's start, selects its first note and scrolls the grid there.</summary>
    [RelayCommand]
    private void GoToVerse(VerseLink? verse)
    {
        if (verse is null || workspace.Project is not { } project)
            return;
        workspace.Transport.Seek(verse.Seconds);
        int first = Cells.ToList().FindIndex(c => c.Note.End > verse.Start);
        if (first >= 0)
            Select(first, extend: false);
        ScrollToBarRequested?.Invoke(this, project.Song.TempoMap.BarAt(verse.Start).Bar);
    }

    // ---------- Sounds ----------
    //
    // The selected note's word is edited as a draft: each sound can be swapped, consonants added or removed, and the
    // stress moved. The draft is then applied to this occurrence only, or to the word everywhere.

    private readonly List<DraftSyllable> draft = [];

    /// <summary>The selected word's syllables as they're being edited.</summary>
    public IReadOnlyList<DraftSyllable> Draft => draft;

    public bool HasDraft => draft.Count > 0;

    /// <summary>True once the draft differs from the word's current sounds.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyHereCommand), nameof(ApplyEverywhereCommand))]
    private bool draftEdited;

    /// <summary>Raised when the draft is reloaded or edited, so the sound editor redraws.</summary>
    public event EventHandler? DraftChanged;

    public void SetSound(int syllable, SoundPart part, int index, string arpabet)
    {
        if (!ValidPart(syllable, part, index))
            return;
        DraftSyllable s = draft[syllable];
        if (part == SoundPart.Nucleus)
            s.Nucleus = arpabet;
        else
            (part == SoundPart.Onset ? s.Onset : s.Coda)[index] = arpabet;
        Edited();
    }

    /// <summary>Removes a consonant, or the vowel (a syllable sung with no vowel, e.g. a held "mm").</summary>
    public void RemoveSound(int syllable, SoundPart part, int index)
    {
        if (!ValidPart(syllable, part, index))
            return;
        DraftSyllable s = draft[syllable];
        if (part == SoundPart.Nucleus)
        {
            // Without a vowel the syllable is just its consonants, kept in order.
            s.Onset.AddRange(s.Coda);
            s.Coda.Clear();
            s.Nucleus = "";
            s.Stress = 0;
        }
        else
        {
            (part == SoundPart.Onset ? s.Onset : s.Coda).RemoveAt(index);
        }
        Edited();
    }

    /// <summary>Adds a consonant at the start of the syllable (onset) or its end (coda).</summary>
    public void AddSound(int syllable, SoundPart part, string arpabet)
    {
        if (syllable < 0 || syllable >= draft.Count || part == SoundPart.Nucleus)
            return;
        if (part == SoundPart.Onset)
            draft[syllable].Onset.Insert(0, arpabet);
        else
            draft[syllable].Coda.Add(arpabet);
        Edited();
    }

    /// <summary>Stresses or unstresses this syllable on its own; any number of a word's syllables can be stressed.</summary>
    public void ToggleStress(int syllable)
    {
        if (syllable < 0 || syllable >= draft.Count)
            return;
        draft[syllable].Stress = draft[syllable].Stress == 0 ? 1 : 0;
        Edited();
    }

    /// <summary>
    /// Sets a syllable's vowel. The schwas (ə, ɚ) are unstressed by nature, so picking one unstresses the syllable;
    /// picking ʌ or ɝ on an unstressed syllable gives it light (secondary) stress so it isn't shown as a schwa.
    /// </summary>
    public void SetVowel(int syllable, string arpabet, bool unstressedForm)
    {
        if (syllable < 0 || syllable >= draft.Count)
            return;
        DraftSyllable s = draft[syllable];
        s.Nucleus = arpabet;
        if (unstressedForm)
            s.Stress = 0;
        else if (s.Stress == 0 && arpabet is "AH" or "ER")
            s.Stress = 2;
        Edited();
    }

    private bool ValidPart(int syllable, SoundPart part, int index) =>
        syllable >= 0 && syllable < draft.Count && (part == SoundPart.Nucleus
            || index >= 0 && index < (part == SoundPart.Onset ? draft[syllable].Onset.Count : draft[syllable].Coda.Count));

    private void Edited()
    {
        DraftEdited = true;
        DraftChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CanApply() => DraftEdited;

    /// <summary>Applies the draft to this occurrence of the word only (e.g. a vowel bent to make a rhyme land).</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyHere()
    {
        var changes = new Dictionary<SyllableId, SyllableSoundOverride?>();
        foreach (DraftSyllable s in draft)
        {
            bool same = readings.TryGetValue(s.Id, out var r) && r.Reading.Syllables[r.Index].Sound.ToString() == s.ToSound().ToString();
            changes[s.Id] = same ? null : new SyllableSoundOverride { Onset = [.. s.Onset], Nucleus = s.Nucleus, Coda = [.. s.Coda], Stress = s.Stress };
        }
        workspace.Execute(LyricsCommands.SetSoundOverrides(changes, "Change sound here"));
        LoadDraft();
    }

    /// <summary>Applies the draft to every occurrence of the word in the song (its word list entry), and optionally the shared list.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyEverywhere()
    {
        if (SelectedSyllable is not { } syllable || !readings.TryGetValue(syllable.Id, out var r))
            return;
        var entry = new WordListEntry(string.Join('-', draft.Select(s => s.Spelling)).ToLowerInvariant(),
            SyllableSound.FormatWord(draft.Select(s => s.ToSound())));
        string key = LyricsTextFormat.Key(r.Word.Text);
        workspace.Execute(LyricsCommands.SetWordListEntry(key, entry));
        workspace.Execute(LyricsCommands.SetSoundOverrides(draft.ToDictionary(s => s.Id, _ => (SyllableSoundOverride?)null), "Clear sound changes"));
        if (AlsoShared)
            shared.Set(key, entry);
        Refresh();
    }

    /// <summary>Adds the selected word's current split and sound to the shared word list used by all songs.</summary>
    [RelayCommand]
    private void AddWordToShared()
    {
        if (SelectedSyllable is not { } syllable || !readings.TryGetValue(syllable.Id, out var r))
            return;
        string key = LyricsTextFormat.Key(r.Word.Text);
        shared.Set(key, new WordListEntry(r.Reading.Split.ToLowerInvariant(), SyllableSound.FormatWord(r.Reading.Syllables.Select(s => s.Sound))));
        workspace.Report($"Added \"{key}\" to your shared word list; other songs will split and sound it the same way.");
        Refresh();
    }

    /// <summary>Throws away this occurrence's own sound changes and any unapplied edits.</summary>
    [RelayCommand]
    private void ResetSound()
    {
        if (draft.Count > 0)
            workspace.Execute(LyricsCommands.SetSoundOverrides(draft.ToDictionary(s => s.Id, _ => (SyllableSoundOverride?)null), "Reset sound"));
        LoadDraft();
    }

    public void ShowFlagged(FlaggedWord flagged)
    {
        int index = Cells.ToList().FindIndex(c => c.Syllable?.Id == flagged.FirstSyllable);
        if (index >= 0)
            Select(index, extend: false);
    }

    /// <summary>Loads the selected note's word into the draft.</summary>
    private void LoadDraft()
    {
        draft.Clear();
        if (SelectedSyllable is { } selected && readings.TryGetValue(selected.Id, out var r))
        {
            foreach (Syllable s in r.Word.Syllables)
            {
                if (SoundOf(s) is not { } sound)
                    continue;
                draft.Add(new DraftSyllable(s.Id, s.Text, [.. sound.Onset], sound.Nucleus, [.. sound.Coda], sound.Stress, s.Id == selected.Id));
            }
        }
        DraftEdited = false;
        OnPropertyChanged(nameof(HasDraft));
        DraftChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A syllable's sound: the reading's, with the syllable's own corrections applied.</summary>
    public SyllableSound? SoundOf(Syllable syllable)
    {
        if (!readings.TryGetValue(syllable.Id, out var r))
            return null;
        SyllableSound sound = r.Reading.Syllables[r.Index].Sound;
        if (syllable.SoundOverride is { } o)
        {
            sound = new SyllableSound(
                o.Onset is { } onset ? [.. onset] : sound.Onset,
                o.Nucleus ?? sound.Nucleus,
                o.Coda is { } coda ? [.. coda] : sound.Coda,
                o.Stress ?? sound.Stress);
        }
        return sound;
    }

    // ---------- Refresh ----------

    private void Refresh()
    {
        Project? project = workspace.Project;
        OnPropertyChanged(nameof(HasProject));
        if (project is null)
        {
            refreshing = true;
            LyricsText = "";
            refreshing = false;
            Cells = [];
            Flagged.Clear();
            CellsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        refreshing = true;
        LyricsText = LyricsTextFormat.Format(project.Song.Lyrics);
        refreshing = false;

        // Readings of every word, from the song's split.
        readings = [];
        var flagged = new List<FlaggedWord>();
        foreach (Word word in project.Song.Lyrics.AllWords())
        {
            if (word.Syllables.IsDefaultOrEmpty)
                continue;
            WordReading reading = pronouncer.ReadSplit(word.Text, [.. word.Syllables.Select(s => s.Text)], project.Song.WordList, shared.Entries);
            for (int i = 0; i < word.Syllables.Length; i++)
                readings[word.Syllables[i].Id] = (reading, i, word);
            if (reading.Problem is { } problem && !flagged.Any(f => string.Equals(f.Word, word.Text, StringComparison.OrdinalIgnoreCase)))
                flagged.Add(new FlaggedWord(word.Text, problem, word.Syllables[0].Id));
        }
        Flagged.Clear();
        foreach (FlaggedWord f in flagged)
            Flagged.Add(f);

        Verses.Clear();
        TempoMap map = project.Song.TempoMap;
        foreach (Section section in project.Song.Sections)
            Verses.Add(new VerseLink(section.Name.Length > 0 ? section.Name : "Verse", section.Start, map.SecondsAt(section.Start)));
        if (Verses.Count == 0 && map.HasGrid)
            Verses.Add(new VerseLink("Bar 1", Tick.Zero, map.SecondsAt(Tick.Zero)));

        // Cells: the rhythm (with a default note per empty bar), each sung note with the syllable poured into it.
        ImmutableArray<RhythmNote> rhythm = RhythmCommands.Effective(project);
        Syllable[] syllables = [.. project.Song.Lyrics.AllSyllables()];
        var cells = new List<RhythmCell>(rhythm.Length);
        int k = 0;
        for (int i = 0; i < rhythm.Length; i++)
        {
            Syllable? syllable = !rhythm[i].IsRest && k < syllables.Length ? syllables[k] : null;
            if (!rhythm[i].IsRest)
                k++;
            cells.Add(new RhythmCell(i, rhythm[i], syllable, syllable is not null && readings.TryGetValue(syllable.Id, out var r) && r.Reading.IsFlagged,
                syllable is not null && StressOf(syllable) > 0));
        }
        Cells = cells;
        OnPropertyChanged(nameof(SelectionStressed));
        if (Selection is { } s && s.Last >= cells.Count)
            Selection = cells.Count == 0 ? null : (Math.Min(s.First, cells.Count - 1), cells.Count - 1);
        UnplacedCount = syllables.Count(x => !x.IsPlaced);
        OnPropertyChanged(nameof(UnplacedText));
        OnPropertyChanged(nameof(HasUnplaced));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SlideText));
        OnPropertyChanged(nameof(SelectedSyllable));
        OnPropertyChanged(nameof(SelectedWord));
        LoadDraft();
        CellsChanged?.Invoke(this, EventArgs.Empty);
    }

    public int UnplacedCount { get; private set; }

    public bool HasUnplaced => UnplacedCount > 0;

    /// <summary>"12 syllables have no note yet — split notes to make room." when the rhythm is short.</summary>
    public string UnplacedText => UnplacedCount == 0 ? ""
        : $"{UnplacedCount} syllable{(UnplacedCount == 1 ? " has" : "s have")} no note yet. Split notes (2–9), or add or lengthen a verse on the Beat map page.";

    internal static double SlideMs(Project project, RhythmNote note) =>
        note.Slide.Beats * 60 / project.Song.TempoMap.BpmAt(note.Start) * 1000;

    private static string Describe(ReadingSource source) => source switch
    {
        ReadingSource.WordList => "from this song's word list",
        ReadingSource.SharedWordList => "from your shared word list",
        ReadingSource.Dictionary => "from the dictionary",
        _ => "guessed: check it"
    };
}
