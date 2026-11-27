using System.Collections.Immutable;

namespace Wordrum.Core.Model;

/// <summary>
/// How drum hits show on the display (Docs/PLAN.md §5): each voice of the kit has an effect that plays briefly at
/// each of its hits. Only voices the user changed are stored; the rest use <see cref="DrumEffect.DefaultFor"/>.
/// </summary>
public sealed record DrumDisplay
{
    /// <summary>Whether drum effects are drawn at all.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Each voice's own effect, for voices the user changed.</summary>
    public ImmutableDictionary<DrumVoiceId, DrumEffect> Effects { get; set; } = ImmutableDictionary<DrumVoiceId, DrumEffect>.Empty;

    /// <summary>A voice's effect: its own, or the default for its kind.</summary>
    public DrumEffect EffectFor(DrumVoice voice) =>
        Effects is not null && Effects.TryGetValue(voice.Id, out DrumEffect? effect) ? effect : DrumEffect.DefaultFor(voice.Kind);
}

public enum DrumEffectKind
{
    /// <summary>The voice shows nothing.</summary>
    None,

    /// <summary>A soft glow that blooms and fades.</summary>
    Flash,

    /// <summary>A ring that expands outwards and thins as it fades.</summary>
    Shockwave,

    /// <summary>A burst of small dots flying outwards.</summary>
    Particles
}

/// <summary>Where an effect sits vertically.</summary>
public enum DrumAnchorY
{
    /// <summary>On the row being sung (its baseline, plus <see cref="DrumEffect.OffsetY"/>).</summary>
    ActiveRow,

    /// <summary>At <see cref="DrumEffect.FixedY"/> down the screen.</summary>
    Fixed
}

/// <summary>Where an effect sits horizontally.</summary>
public enum DrumAnchorX
{
    /// <summary>Anywhere across the camera's width, different for every hit.</summary>
    Random,

    /// <summary>Where the hit's beat falls on the active row.</summary>
    Beat,

    /// <summary>At <see cref="DrumEffect.FixedX"/> across the screen.</summary>
    Fixed
}

/// <summary>
/// One voice's effect. Lengths are fractions of the canvas height (positions across, of its width), so effects look
/// the same at any size. Every hit gets its own random variation, the same on every playback and export.
/// </summary>
public sealed record DrumEffect
{
    public DrumEffectKind Kind { get; set; } = DrumEffectKind.Flash;

    /// <summary>The effect's colour (#RRGGBB or #AARRGGBB); null uses the voice's colour.</summary>
    public string? Colour { get; set; }

    /// <summary>How big the effect grows: its radius, as a fraction of the canvas height.</summary>
    public double Size { get; set; } = 0.12;

    /// <summary>How long each hit's effect lasts, in seconds.</summary>
    public double Lifetime { get; set; } = 0.35;

    /// <summary>How strong the effect is at its peak, 0..1 (its opacity). A hit's velocity scales it further.</summary>
    public double Intensity { get; set; } = 0.8;

    /// <summary>How much each hit varies in position, size and shape, 0..1.</summary>
    public double Randomness { get; set; } = 0.4;

    /// <summary>How many dots a Particles burst has (at full velocity).</summary>
    public int Count { get; set; } = 14;

    /// <summary>A Shockwave ring's starting thickness, as a fraction of the canvas height.</summary>
    public double Thickness { get; set; } = 0.012;

    public DrumAnchorY AnchorY { get; set; } = DrumAnchorY.ActiveRow;

    /// <summary>With <see cref="DrumAnchorY.ActiveRow"/>: how far below the row's baseline, as a fraction of the canvas height (negative is above).</summary>
    public double OffsetY { get; set; } = -0.03;

    /// <summary>With <see cref="DrumAnchorY.Fixed"/>: the height, as a fraction of the canvas height from the top.</summary>
    public double FixedY { get; set; } = 0.5;

    public DrumAnchorX AnchorX { get; set; } = DrumAnchorX.Random;

    /// <summary>With <see cref="DrumAnchorX.Fixed"/>: the position, as a fraction of the canvas width from the left.</summary>
    public double FixedX { get; set; } = 0.5;

    /// <summary>The effect a voice starts with: kicks a shockwave, snares a flash, hi-hats small particles.</summary>
    public static DrumEffect DefaultFor(DrumKind kind) => kind switch
    {
        DrumKind.Kick => new DrumEffect { Kind = DrumEffectKind.Shockwave, Size = 0.16, Lifetime = 0.4, AnchorX = DrumAnchorX.Beat },
        DrumKind.Snare => new DrumEffect { Kind = DrumEffectKind.Flash, Size = 0.14, Lifetime = 0.3, Intensity = 0.9 },
        DrumKind.HiHat => new DrumEffect { Kind = DrumEffectKind.Particles, Size = 0.08, Lifetime = 0.25, Count = 8, Intensity = 0.7 },
        _ => new DrumEffect()
    };
}
