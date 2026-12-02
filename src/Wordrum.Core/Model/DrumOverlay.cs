using System.Collections.Immutable;

namespace Wordrum.Core.Model;

/// <summary>
/// The drum transcript drawn into the lyrics as the song plays (Docs/PLAN.md §5): every hit is a small symbol at its
/// beat on the row of words that holds that beat, at a height of its own voice's. A symbol arrives as its hit plays,
/// holds, then fades. Only voices the user changed are stored; the rest use <see cref="DrumSymbol.DefaultFor"/>.
/// </summary>
public sealed record DrumOverlay
{
    /// <summary>Whether the overlay is drawn at all.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Each voice's own symbol, for voices the user changed.</summary>
    public ImmutableDictionary<DrumVoiceId, DrumSymbol> Symbols { get; set; } = ImmutableDictionary<DrumVoiceId, DrumSymbol>.Empty;

    /// <summary>A voice's symbol: its own, or the default for its kind and <paramref name="lane"/> (its place in the kit, from 0).</summary>
    public DrumSymbol SymbolFor(DrumVoice voice, int lane) =>
        Symbols is not null && Symbols.TryGetValue(voice.Id, out DrumSymbol? symbol) ? symbol : DrumSymbol.DefaultFor(voice.Kind, lane);

    /// <summary>A voice's symbol, finding its lane in <paramref name="kit"/>.</summary>
    public DrumSymbol SymbolFor(DrumVoice voice, IReadOnlyList<DrumVoice> kit)
    {
        int lane = 0;
        while (lane < kit.Count && kit[lane].Id != voice.Id)
            lane++;
        return SymbolFor(voice, lane < kit.Count ? lane : 0);
    }
}

public enum DrumSymbolShape
{
    /// <summary>The voice isn't drawn.</summary>
    None,
    Dot,
    Square,
    Diamond,
    Star,

    /// <summary>A short upright stroke.</summary>
    Line
}

/// <summary>
/// How one voice's hits are drawn. Sizes, heights and speeds are in text sizes (the lyrics' base style's font size), so
/// the overlay keeps its place against the words however big they are; times are in beats. A symbol's x is always its
/// hit's beat on screen, moving with the words.
/// </summary>
public sealed record DrumSymbol
{
    public DrumSymbolShape Shape { get; set; } = DrumSymbolShape.Dot;

    /// <summary>Drawn as an outline instead of filled.</summary>
    public bool Outline { get; set; }

    /// <summary>
    /// Drawn inverted against what's behind it (a difference blend), so it stays visible across the words. Best with
    /// white.
    /// </summary>
    public bool Invert { get; set; }

    /// <summary>The colour (#RRGGBB or #AARRGGBB); null uses the voice's colour.</summary>
    public string? Colour { get; set; }

    /// <summary>The symbol's height, in text sizes.</summary>
    public double Size { get; set; } = 0.3;

    /// <summary>Where it sits: how far below the words' baseline, in text sizes (negative is above it).</summary>
    public double Y { get; set; } = 0.45;

    /// <summary>How long it stays after its hit, in beats. It fades out over the last quarter.</summary>
    public double LifetimeBeats { get; set; } = 4;

    /// <summary>
    /// How fast it is moving as it comes in, in text sizes per beat: up (positive) or down along <see cref="InVelocityY"/>,
    /// right (positive) or left along <see cref="InVelocityX"/>. It slows to a stop at its place over
    /// <see cref="InBeats"/>, so it starts half that distance away. Both 0: it appears in place.
    /// </summary>
    public double InVelocityY { get; set; } = 1.6;

    public double InVelocityX { get; set; }

    /// <summary>How long the entrance takes, in beats.</summary>
    public double InBeats { get; set; } = 0.25;

    /// <summary>How much it swells as its hit plays (0.8: 80% bigger, settling back over a moment).</summary>
    public double Pop { get; set; } = 0.8;

    /// <summary>
    /// A voice's symbol until the user changes it, after the drum overlay sketches: the kick a solid square below the
    /// words, the snare an open diamond above them, the hi-hat a small inverted dot through them. Other voices get a
    /// star, each a step further below.
    /// </summary>
    public static DrumSymbol DefaultFor(DrumKind kind, int lane) => kind switch
    {
        DrumKind.Kick => new DrumSymbol { Shape = DrumSymbolShape.Square, Size = 0.3, Y = 0.45 },
        DrumKind.Snare => new DrumSymbol { Shape = DrumSymbolShape.Diamond, Outline = true, Size = 0.39, Y = -1.25 },
        DrumKind.HiHat => new DrumSymbol { Shape = DrumSymbolShape.Dot, Invert = true, Colour = "#FFFFFF", Size = 0.17, Y = -0.42 },
        _ => new DrumSymbol { Shape = DrumSymbolShape.Star, Size = 0.33, Y = 0.9 + 0.4 * Math.Max(0, lane - 3) }
    };
}
