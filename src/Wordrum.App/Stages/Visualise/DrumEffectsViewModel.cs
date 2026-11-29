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
/// The Drum effects inspector (Verse editor, Drums mode): pick a voice, then its effect, look and where it appears.
/// Lengths are shown in percent of the screen's height (positions across, of its width). Every change is undoable.
/// </summary>
public sealed partial class DrumEffectsViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private readonly Action openDrumsPage;

    public DrumEffectsViewModel(ProjectWorkspace workspace, Action openDrumsPage)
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

    private DrumDisplay Display => workspace.Project?.Visualisation.Look.DrumDisplay ?? new DrumDisplay();

    // ---------- Song-wide ----------

    public bool EffectsVisible
    {
        get => Display.Visible;
        set => workspace.Execute(DrumCommands.SetEffectsVisible(value));
    }

    public bool HasKit => Voices.Count > 0;

    public bool HasHits => !Drums.Hits.IsDefaultOrEmpty;

    public string KitText => !HasKit
        ? "This song has no drum voices yet. Add a kit and its hits on the Drums page."
        : HasHits ? "" : "No drum hits yet: place them on the Drums page to see the effects.";

    [RelayCommand]
    private void OpenDrumsPage() => openDrumsPage();

    // ---------- The voice ----------

    public ObservableCollection<DrumVoiceChoice> Voices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoice))]
    private DrumVoiceChoice? selectedVoice;

    public bool HasVoice => SelectedVoice is not null && Voice is not null;

    partial void OnSelectedVoiceChanged(DrumVoiceChoice? value) => RaiseEffectChanged();

    private DrumVoice? Voice => SelectedVoice is { } choice && !Drums.Kit.IsDefault ? Drums.Kit.FirstOrDefault(v => v.Id == choice.Id) : null;

    private DrumEffect Effect => Voice is { } voice ? Display.EffectFor(voice, Drums.Kit) : new DrumEffect();

    private void Change(Func<DrumEffect, DrumEffect> change, string name = "Edit drum effect")
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.SetEffect(voice.Id, change, name));
    }

    /// <summary>Whether the voice's effect is its own (so it can be reset to its kind's default).</summary>
    public bool HasOwnEffect => Voice is { } voice && Display.Effects.ContainsKey(voice.Id);

    [RelayCommand]
    private void Reset()
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.ResetEffect(voice.Id));
    }

    [RelayCommand]
    private void CopyToAll()
    {
        if (Voice is { } voice)
            workspace.Execute(DrumCommands.CopyEffectToAll(voice.Id));
    }

    // ---------- Effect ----------

    public static Choice<DrumEffectKind>[] Kinds { get; } =
    [
        new(DrumEffectKind.None, "None"),
        new(DrumEffectKind.Point, "Point"),
        new(DrumEffectKind.Flash, "Flash"),
        new(DrumEffectKind.Shockwave, "Shockwave"),
        new(DrumEffectKind.Particles, "Particles")
    ];

    public Choice<DrumEffectKind> Kind
    {
        get => Kinds.First(k => k.Value == Effect.Kind);
        set
        {
            if (value is not null)
                Change(e => e with { Kind = value.Value }, "Set drum effect");
        }
    }

    public bool ShowsEffect => Effect.Kind != DrumEffectKind.None;
    public bool IsParticles => Effect.Kind == DrumEffectKind.Particles;
    public bool IsShockwave => Effect.Kind == DrumEffectKind.Shockwave;

    /// <summary>Points hold their size; for the other kinds the size is how far they reach.</summary>
    public string SizeLabel => Effect.Kind == DrumEffectKind.Point ? "Dot size (%)" : "Size (%)";

    /// <summary>The effect's colour: its own, or the voice's.</summary>
    public string Colour
    {
        get => Effect.Colour ?? Voice?.Colour ?? "#FFFFFF";
        set
        {
            if (Avalonia.Media.Color.TryParse(value, out _) && value != Colour)
                Change(e => e with { Colour = value }, "Set drum effect colour");
            else
                OnPropertyChanged();
        }
    }

    public bool HasOwnColour => Effect.Colour is not null;

    [RelayCommand]
    private void UseVoiceColour() => Change(e => e with { Colour = null }, "Use the voice's colour");

    public decimal SizePercent
    {
        get => Percent(Effect.Size);
        set => Change(e => e with { Size = Fraction(value) });
    }

    public decimal Lifetime
    {
        get => (decimal)Math.Round(Effect.Lifetime, 3);
        set => Change(e => e with { Lifetime = Math.Max(0.02, (double)value) });
    }

    public decimal IntensityPercent
    {
        get => Percent(Effect.Intensity);
        set => Change(e => e with { Intensity = Math.Clamp(Fraction(value), 0, 1) });
    }

    public decimal RandomnessPercent
    {
        get => Percent(Effect.Randomness);
        set => Change(e => e with { Randomness = Math.Clamp(Fraction(value), 0, 1) });
    }

    public decimal Count
    {
        get => Effect.Count;
        set => Change(e => e with { Count = Math.Max(1, (int)value) });
    }

    public decimal ThicknessPercent
    {
        get => Percent(Effect.Thickness);
        set => Change(e => e with { Thickness = Math.Max(0.0005, Fraction(value)) });
    }

    // ---------- Where it appears ----------

    public static Choice<DrumAnchorY>[] VerticalAnchors { get; } =
    [
        new(DrumAnchorY.ActiveRow, "On the active row"),
        new(DrumAnchorY.Fixed, "At a fixed height")
    ];

    public static Choice<DrumAnchorX>[] HorizontalAnchors { get; } =
    [
        new(DrumAnchorX.Random, "Anywhere (random)"),
        new(DrumAnchorX.Beat, "At the hit's beat"),
        new(DrumAnchorX.Fixed, "At a fixed position")
    ];

    public Choice<DrumAnchorY> AnchorY
    {
        get => VerticalAnchors.First(a => a.Value == Effect.AnchorY);
        set
        {
            if (value is not null)
                Change(e => e with { AnchorY = value.Value }, "Set drum effect anchor");
        }
    }

    public Choice<DrumAnchorX> AnchorX
    {
        get => HorizontalAnchors.First(a => a.Value == Effect.AnchorX);
        set
        {
            if (value is not null)
                Change(e => e with { AnchorX = value.Value }, "Set drum effect anchor");
        }
    }

    public bool IsOnActiveRow => Effect.AnchorY == DrumAnchorY.ActiveRow;
    public bool IsFixedY => Effect.AnchorY == DrumAnchorY.Fixed;
    public bool IsFixedX => Effect.AnchorX == DrumAnchorX.Fixed;

    /// <summary>How far below the active row's baseline, in percent of the screen height (negative is above).</summary>
    public decimal OffsetYPercent
    {
        get => Percent(Effect.OffsetY);
        set => Change(e => e with { OffsetY = Fraction(value) });
    }

    public decimal FixedYPercent
    {
        get => Percent(Effect.FixedY);
        set => Change(e => e with { FixedY = Math.Clamp(Fraction(value), 0, 1) });
    }

    public decimal FixedXPercent
    {
        get => Percent(Effect.FixedX);
        set => Change(e => e with { FixedX = Math.Clamp(Fraction(value), 0, 1) });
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
        OnPropertyChanged(nameof(EffectsVisible));
        OnPropertyChanged(nameof(HasVoice));
        RaiseEffectChanged();
    }

    private void RaiseEffectChanged()
    {
        foreach (string name in (string[])[
            nameof(HasOwnEffect), nameof(Kind), nameof(ShowsEffect), nameof(IsParticles), nameof(IsShockwave), nameof(SizeLabel), nameof(Colour), nameof(HasOwnColour),
            nameof(SizePercent), nameof(Lifetime), nameof(IntensityPercent), nameof(RandomnessPercent), nameof(Count), nameof(ThicknessPercent),
            nameof(AnchorY), nameof(AnchorX), nameof(IsOnActiveRow), nameof(IsFixedY), nameof(IsFixedX),
            nameof(OffsetYPercent), nameof(FixedYPercent), nameof(FixedXPercent)])
            OnPropertyChanged(name);
    }
}
