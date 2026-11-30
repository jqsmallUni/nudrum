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

/// <summary>A voice of the kit in the voice picker.</summary>
public sealed record DrumVoiceChoice(DrumVoiceId Id, string Name, string Colour)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Drum overlay inspector (the Verse editor's Drums mode): pick a voice, then its symbol, where it sits against the
/// words and how it animates. Sizes, heights and speeds are shown in percent of the text size (the lyrics' base font
/// size), times in beats. Every change is undoable.
/// </summary>
public sealed partial class DrumOverlayViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly Action openDrumsPage;

    public DrumOverlayViewModel(ProjectWorkspace workspace, Action openDrumsPage)
    {
        this.workspace = workspace;
        this.openDrumsPage = openDrumsPage;
        workspace.ProjectChanged += (_, e) =>
        {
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
        set => Change(s => s with { LifetimeBeats = Math.Max(0.05, (double)value) });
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
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(HasKit));
        OnPropertyChanged(nameof(HasHits));
        OnPropertyChanged(nameof(KitText));
        OnPropertyChanged(nameof(OverlayVisible));
        OnPropertyChanged(nameof(HasVoice));
        RaiseSymbolChanged();
    }

    private void RaiseSymbolChanged()
    {
        foreach (string name in (string[])[
            nameof(HasOwnSymbol), nameof(Shape), nameof(IsShown), nameof(Outline), nameof(Invert), nameof(Colour), nameof(HasOwnColour),
            nameof(SizePercent), nameof(YPercent), nameof(LifetimeBeats), nameof(InVelocityYPercent), nameof(InVelocityXPercent),
            nameof(InBeats), nameof(PopPercent)])
            OnPropertyChanged(name);
    }
}
