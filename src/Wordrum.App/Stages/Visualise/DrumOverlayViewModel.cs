using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Stages.Visualise;

/// <summary>A choice in a drop-down: a value with a friendly name.</summary>
public sealed record Choice<T>(T Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Which hits a move applies to: the selected ones, or with them the same hit in other rows.</summary>
public enum DrumMoveScope
{
    /// <summary>Only the selected hits.</summary>
    Selected,

    /// <summary>The selected hits and, in every row, the hits of the same voice at the same place in the row.</summary>
    AllRows,

    /// <summary>As <see cref="AllRows"/>, but only from the earliest selected hit's row on.</summary>
    FollowingRows
}

/// <summary>A voice of the kit in the voice picker.</summary>
public sealed record DrumVoiceChoice(DrumVoiceId Id, string Name, string Colour)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Drum overlay inspector (the Verse editor's Drums mode): pick a voice, then its symbol, where it sits against the
/// words and how it animates. Sizes, heights and speeds are shown in percent of the text size (the lyrics' base font
/// size), times in beats. Symbols clicked on the display are selected here and can be moved to the row before or after
/// (so they show further right or left), alone or with the same hit in every row. Every change is undoable.
/// </summary>
public sealed partial class DrumOverlayViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly DisplayEngine display;
    private readonly Action openDrumsPage;
    private readonly HashSet<DrumHitId> selectedHits = [];

    public DrumOverlayViewModel(ProjectWorkspace workspace, DisplayEngine display, Action openDrumsPage)
    {
        this.workspace = workspace;
        this.display = display;
        this.openDrumsPage = openDrumsPage;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace)
                ClearHits();
            if (e.Kind == ChangeKind.Replace || (e.Scope & (ChangeScope.Drums | ChangeScope.Look)) != 0)
                Refresh();
        };
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectWorkspace.HasProject))
                Refresh();
        };
        Refresh();
    }

    public bool HasProject => workspace.HasProject;

    private Wordrum.Core.Model.Drums Drums => workspace.Project?.Song.Drums ?? new Wordrum.Core.Model.Drums();

    private DrumOverlay Overlay => workspace.Project?.Visualisation.Look.DrumOverlay ?? new DrumOverlay();

    // ---------- Song-wide ----------

    public bool OverlayVisible
    {
        get => Overlay.Visible;
        set => workspace.Execute(DrumCommands.SetOverlayVisible(value));
    }

    /// <summary>Loop: each hit also on every row that shows its beat, as in the lyrics' loop mode.</summary>
    public bool OverlayLoop
    {
        get => Overlay.Loop;
        set => workspace.Execute(DrumCommands.SetOverlayLoop(value));
    }

    public bool HasKit => Voices.Count > 0;

    public bool HasHits => !Drums.Hits.IsDefaultOrEmpty;

    public string KitText => !HasKit
        ? "This song has no drum voices yet. Add a kit and its hits on the Drums page."
        : HasHits ? "" : "No drum hits yet: place them on the Drums page to see the overlay.";

    [RelayCommand]
    private void OpenDrumsPage() => openDrumsPage();

    // ---------- The voice ----------

    public ObservableCollection<DrumVoiceChoice> Voices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoice))]
    private DrumVoiceChoice? selectedVoice;

    public bool HasVoice => SelectedVoice is not null && Voice is not null;

    partial void OnSelectedVoiceChanged(DrumVoiceChoice? value) => RaiseSymbolChanged();

    private DrumVoice? Voice => SelectedVoice is { } choice && !Drums.Kit.IsDefault ? Drums.Kit.FirstOrDefault(v => v.Id == choice.Id) : null;

    private DrumSymbol Symbol => Voice is { } voice ? Overlay.SymbolFor(voice, Drums.Kit) : new DrumSymbol();

    private void Change(Func<DrumSymbol, DrumSymbol> change, string name = "Edit drum symbol")
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.SetSymbol(voice.Id, change, name));
    }

    /// <summary>Whether the voice's symbol is its own (so it can be reset to its default).</summary>
    public bool HasOwnSymbol => Voice is { } voice && Overlay.Symbols.ContainsKey(voice.Id);

    [RelayCommand]
    private void Reset()
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.ResetSymbol(voice.Id));
    }

    [RelayCommand]
    private void CopyAnimationToAll()
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.CopyAnimationToAll(voice.Id));
    }

    // ---------- Symbol ----------

    public static Choice<DrumSymbolShape>[] Shapes { get; } =
    [
        new(DrumSymbolShape.None, "None"),
        new(DrumSymbolShape.Dot, "Dot"),
        new(DrumSymbolShape.Square, "Square"),
        new(DrumSymbolShape.Diamond, "Diamond"),
        new(DrumSymbolShape.Star, "Star"),
        new(DrumSymbolShape.Cog, "Cog"),
        new(DrumSymbolShape.Line, "Line")
    ];

    public Choice<DrumSymbolShape> Shape
    {
        get => Shapes.First(k => k.Value == Symbol.Shape);
        set
        {
            if (value is not null)
                Change(s => s with { Shape = value.Value }, "Set drum symbol");
        }
    }

    public bool IsShown => Symbol.Shape != DrumSymbolShape.None;

    public bool Outline
    {
        get => Symbol.Outline;
        set => Change(s => s with { Outline = value }, value ? "Outline drum symbol" : "Fill drum symbol");
    }

    public bool Invert
    {
        get => Symbol.Invert;
        set => Change(s => s with { Invert = value }, value ? "Invert drum symbol" : "Stop inverting drum symbol");
    }

    /// <summary>The symbol's colour: its own, or the voice's.</summary>
    public string Colour
    {
        get => Symbol.Colour ?? Voice?.Colour ?? "#FFFFFF";
        set
        {
            if (Avalonia.Media.Color.TryParse(value, out _) && value != Colour)
                Change(s => s with { Colour = value }, "Set drum symbol colour");
            else
                OnPropertyChanged();
        }
    }

    public bool HasOwnColour => Symbol.Colour is not null;

    /// <summary>Takes the colour of the word sung as the hit plays (its rhyme colour, else its text colour).</summary>
    public bool WordColour
    {
        get => Symbol.WordColour;
        set => Change(s => s with { WordColour = value }, value ? "Colour drum symbols by word" : "Colour drum symbols by voice");
    }

    public decimal OpacityPercent
    {
        get => Percent(Symbol.Opacity);
        set => Change(s => s with { Opacity = Math.Clamp(Fraction(value), 0, 1) });
    }

    public decimal GlowPercent
    {
        get => Percent(Symbol.Glow);
        set => Change(s => s with { Glow = Math.Clamp(Fraction(value), 0, 1) });
    }

    /// <summary>How far the glow spreads, in percent of the text size.</summary>
    public decimal GlowRadiusPercent
    {
        get => Percent(Symbol.GlowRadius);
        set => Change(s => s with { GlowRadius = Math.Max(0, Fraction(value)) });
    }

    /// <summary>How soft the edges are, in percent of the text size.</summary>
    public decimal BlurPercent
    {
        get => Percent(Symbol.Blur);
        set => Change(s => s with { Blur = Math.Max(0, Fraction(value)) });
    }

    public decimal SpinDegrees
    {
        get => (decimal)Math.Round(Symbol.SpinDegrees, 1);
        set => Change(s => s with { SpinDegrees = (double)value });
    }

    public bool FadeWithRow
    {
        get => Symbol.FadeWithRow;
        set => Change(s => s with { FadeWithRow = value }, value ? "Drum symbols leave with their row" : "Drum symbols stay for their lifetime");
    }

    [RelayCommand]
    private void UseVoiceColour() => Change(s => s with { Colour = null }, "Use the voice's colour");

    /// <summary>The symbol's height, in percent of the text size.</summary>
    public decimal SizePercent
    {
        get => Percent(Symbol.Size);
        set => Change(s => s with { Size = Math.Max(0.005, Fraction(value)) });
    }

    /// <summary>How far below the words' baseline, in percent of the text size (negative is above).</summary>
    public decimal YPercent
    {
        get => Percent(Symbol.Y);
        set => Change(s => s with { Y = Fraction(value) });
    }

    // ---------- Animation ----------

    public decimal LifetimeBeats
    {
        get => (decimal)Math.Round(Symbol.LifetimeBeats, 3);
        set => Change(s => s with { LifetimeBeats = value <= 0 ? 0 : Math.Max(0.05, (double)value) });   // 0: for good
    }

    /// <summary>The upward speed as it comes in, in percent of the text size per beat (negative comes in moving down).</summary>
    public decimal InVelocityYPercent
    {
        get => Percent(Symbol.InVelocityY);
        set => Change(s => s with { InVelocityY = Fraction(value) });
    }

    /// <summary>The rightward speed as it comes in, in percent of the text size per beat (negative comes in moving left).</summary>
    public decimal InVelocityXPercent
    {
        get => Percent(Symbol.InVelocityX);
        set => Change(s => s with { InVelocityX = Fraction(value) });
    }

    public decimal InBeats
    {
        get => (decimal)Math.Round(Symbol.InBeats, 3);
        set => Change(s => s with { InBeats = Math.Max(0, (double)value) });
    }

    public decimal PopPercent
    {
        get => Percent(Symbol.Pop);
        set => Change(s => s with { Pop = Math.Max(0, Fraction(value)) });
    }

    private static decimal Percent(double fraction) => Math.Round((decimal)fraction * 100, 2);

    private static double Fraction(decimal percent) => (double)percent / 100;

    // ---------- Selected symbols (picked on the display) ----------

    public IReadOnlySet<DrumHitId> SelectedHits => selectedHits;

    public bool HasSelectedHits => selectedHits.Count > 0;

    /// <summary>Raised when the selected symbols change, so the display redraws their outlines.</summary>
    public event EventHandler? HitSelectionChanged;

    public string SelectedHitsText => selectedHits.Count switch
    {
        0 => "Click symbols on the display to select them (Shift+click for more), then move them to the row before or after.",
        1 => "1 drum symbol selected.",
        _ => $"{selectedHits.Count} drum symbols selected."
    };

    /// <summary>Selects a symbol's hit; with <paramref name="extend"/> it's added to (or taken out of) the selection. Its voice is picked too.</summary>
    public void SelectHit(DrumHitId hit, bool extend)
    {
        if (!extend)
            selectedHits.Clear();
        if (extend && selectedHits.Contains(hit))
            selectedHits.Remove(hit);
        else
            selectedHits.Add(hit);
        if (!Drums.Hits.IsDefault && Drums.Hits.FirstOrDefault(h => h.Id == hit) is { } picked && Voices.FirstOrDefault(v => v.Id == picked.VoiceId) is { } voice)
            SelectedVoice = voice;
        OnHitSelectionChanged();
    }

    public void ClearHits()
    {
        if (selectedHits.Count == 0)
            return;
        selectedHits.Clear();
        OnHitSelectionChanged();
    }

    public static Choice<DrumMoveScope>[] MoveScopes { get; } =
    [
        new(DrumMoveScope.Selected, "The selected symbols"),
        new(DrumMoveScope.AllRows, "The same hits in all rows"),
        new(DrumMoveScope.FollowingRows, "The same hits in this and later rows")
    ];

    [ObservableProperty]
    private Choice<DrumMoveScope> moveScope = MoveScopes[0];

    /// <summary>Moves the symbols to the row before, where their beats show further right.</summary>
    [RelayCommand]
    private void MoveRight() => MoveRows(-1);

    /// <summary>Moves the symbols to the row after, where their beats show further left.</summary>
    [RelayCommand]
    private void MoveLeft() => MoveRows(+1);

    [RelayCommand]
    private void ResetRows()
    {
        if (selectedHits.Count > 0)
            workspace.Execute(DrumCommands.ResetHitRows([.. HitsToMove()]));
    }

    /// <summary>Moves the symbols by rows (the arrow keys). Returns false when nothing is selected.</summary>
    public bool MoveRows(int rows)
    {
        if (selectedHits.Count == 0)
            return false;
        workspace.Execute(DrumCommands.MoveHitRows([.. HitsToMove()], rows));
        return true;
    }

    /// <summary>
    /// The hits a move applies to: the selected ones and, for the wider scopes, every hit of the same voice at the same
    /// place in its default row (the same snare on the 4 of every row), in all rows or from the first selected one on.
    /// </summary>
    public IReadOnlyCollection<DrumHitId> HitsToMove()
    {
        if (MoveScope.Value == DrumMoveScope.Selected || display.Scene.Drums is not { } track)
            return selectedHits;
        var scene = display.Scene;
        var places = new HashSet<(DrumVoiceId, long)>();
        int firstRow = int.MaxValue;
        foreach (var hit in track.Events.Where(e => selectedHits.Contains(e.Hit)))
        {
            if (Wordrum.Rendering.DrumSymbols.DefaultPlace(scene, hit) is not { } place)
                continue;
            places.Add((hit.Voice, Key(place.BeatInRow)));
            firstRow = Math.Min(firstRow, place.Row);
        }
        var hits = new HashSet<DrumHitId>(selectedHits);
        foreach (var hit in track.Events)
        {
            if (Wordrum.Rendering.DrumSymbols.DefaultPlace(scene, hit) is { } place
                && places.Contains((hit.Voice, Key(place.BeatInRow)))
                && (MoveScope.Value == DrumMoveScope.AllRows || place.Row >= firstRow))
                hits.Add(hit.Hit);
        }
        return hits;

        static long Key(double beatInRow) => (long)Math.Round(beatInRow * 960);
    }

    private void OnHitSelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelectedHits));
        OnPropertyChanged(nameof(SelectedHitsText));
        HitSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------- Refresh ----------

    private void Refresh()
    {
        DrumVoiceId? keep = SelectedVoice?.Id;
        DrumVoiceChoice[] voices = Drums.Kit.IsDefaultOrEmpty ? [] : [.. Drums.Kit.Select(v => new DrumVoiceChoice(v.Id, v.Name, v.Colour))];
        if (!voices.SequenceEqual(Voices))
        {
            Voices.Clear();
            foreach (DrumVoiceChoice voice in voices)
                Voices.Add(voice);
        }
        SelectedVoice = Voices.FirstOrDefault(v => v.Id == keep) ?? Voices.FirstOrDefault();

        // Hits that no longer exist leave the selection.
        var existing = Drums.Hits.IsDefault ? [] : Drums.Hits.Select(h => h.Id).ToHashSet();
        if (selectedHits.RemoveWhere(id => !existing.Contains(id)) > 0)
            OnHitSelectionChanged();
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(HasKit));
        OnPropertyChanged(nameof(HasHits));
        OnPropertyChanged(nameof(KitText));
        OnPropertyChanged(nameof(OverlayVisible));
        OnPropertyChanged(nameof(OverlayLoop));
        OnPropertyChanged(nameof(HasVoice));
        RaiseSymbolChanged();
    }

    private void RaiseSymbolChanged()
    {
        foreach (string name in (string[])[
            nameof(HasOwnSymbol), nameof(Shape), nameof(IsShown), nameof(Outline), nameof(Invert), nameof(Colour), nameof(HasOwnColour),
            nameof(SizePercent), nameof(YPercent), nameof(LifetimeBeats), nameof(InVelocityYPercent), nameof(InVelocityXPercent),
            nameof(InBeats), nameof(PopPercent), nameof(WordColour), nameof(OpacityPercent), nameof(GlowPercent), nameof(GlowRadiusPercent),
            nameof(BlurPercent), nameof(SpinDegrees), nameof(FadeWithRow)])
            OnPropertyChanged(name);
    }
}
