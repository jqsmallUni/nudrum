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

    /// <summary>
    /// Loop: like the lyrics' loop mode, each hit is also drawn on every other row of its section that shows its beat
    /// on screen (in the padding at either end), not only on its own row.
    /// </summary>
    public bool Loop { get; set; }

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

    /// <summary>A short upright stroke with rounded ends.</summary>
    Line,

    /// <summary>An eight-pointed cog with a round hole in the middle.</summary>
    Cog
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

    /// <summary>
    /// Takes the colour of the word being sung when the hit plays: its rhyme colour, or its text colour. Hits with no
    /// word under them use <see cref="Colour"/>.
    /// </summary>
    public bool WordColour { get; set; }

    /// <summary>How opaque the symbol is, 0..1 (a hit's velocity dims it further).</summary>
    public double Opacity { get; set; } = 1;

    /// <summary>A glow around the symbol in its own colour: how strong, 0..1 (0: none).</summary>
    public double Glow { get; set; }

    /// <summary>How far the glow spreads, in text sizes.</summary>
    public double GlowRadius { get; set; } = 0.042;

    /// <summary>
    /// How blurred the symbol is, in text sizes (0: sharp), as Figma's layer blur measures it: the Gaussian's deviation is
    /// half this.
    /// </summary>
    public double Blur { get; set; }

    /// <summary>How far it's turned as it comes in, in degrees; it swings a little past upright, then settles.</summary>
    public double SpinDegrees { get; set; }

    /// <summary>
    /// Leaves with its row: fades out as the next row of words starts, even before its lifetime is up.
    /// </summary>
    public bool FadeWithRow { get; set; }

    /// <summary>The symbol's height, in text sizes.</summary>
    public double Size { get; set; } = 0.3;

    /// <summary>Where it sits: how far below the words' baseline, in text sizes (negative is above it).</summary>
    public double Y { get; set; } = 0.45;

    /// <summary>How long it stays after its hit, in beats; it fades out over the last quarter. 0: it stays for good.</summary>
    public double LifetimeBeats { get; set; } = 4;

    /// <summary>A lifetime of 0: the symbol stays for good (unless it leaves with its row).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LivesForever => LifetimeBeats <= 0;

    /// <summary>
    /// How fast it is moving as it comes in, in text sizes per beat: up (positive) or down along <see cref="InVelocityY"/>,
    /// right (positive) or left along <see cref="InVelocityX"/>. It slows to a stop at its place over
    /// <see cref="InBeats"/>, so it starts half that distance away. Both 0: it appears in place.
    /// </summary>
    public double InVelocityY { get; set; } = 0.65;

    public double InVelocityX { get; set; } = 1.13;

    /// <summary>How long the entrance takes, in beats.</summary>
    public double InBeats { get; set; } = 0.3;

    /// <summary>
    /// How much it overshoots as it pops in: it grows from small to this much bigger than its size (0.5: 50%), dips a
    /// little under, then settles, all in about a fifth of a second. 0: it appears at its size.
    /// </summary>
    public double Pop { get; set; } = 0.5;

    /// <summary>
    /// A voice's symbol until the user changes it, after the drum hit animation designs (Wordrum – Drum Hit Animations):
    /// the snare a white cog near the top of the words, the hi-hat a thin tick in the colour of the word it falls in,
    /// the kick a white dot on the baseline. Snares and kicks invert what's behind them and glow; all of them pop or
    /// slide in from the lower left and leave with their row. Other voices get a star, each a step further below.
    /// </summary>
    public static DrumSymbol DefaultFor(DrumKind kind, int lane) => kind switch
    {
        DrumKind.Kick => new DrumSymbol
        {
            Shape = DrumSymbolShape.Dot, Colour = "#FFFFFF", Invert = true, Size = 0.14, Y = 0.04,
            Glow = 0.35, GlowRadius = 0.042, Blur = 0.011, Pop = 0.5, InVelocityX = 1.13, InVelocityY = 0.65, InBeats = 0.3,
            FadeWithRow = true, LifetimeBeats = 16
        },
        DrumKind.Snare => new DrumSymbol
        {
            Shape = DrumSymbolShape.Cog, Colour = "#FFFFFF", Invert = true, Size = 0.22, Y = -0.72,
            Glow = 0.35, GlowRadius = 0.042, Blur = 0.011, Pop = 0.5, SpinDegrees = -25, InVelocityX = 1.13, InVelocityY = 0.65, InBeats = 0.3,
            FadeWithRow = true, LifetimeBeats = 16
        },
        DrumKind.HiHat => new DrumSymbol
        {
            Shape = DrumSymbolShape.Line, WordColour = true, Colour = "#F3F0EE", Opacity = 0.65, Size = 0.12, Y = -0.67,
            Glow = 0.25, GlowRadius = 0.042, Blur = 0.0056, Pop = 0, InVelocityX = 1.35, InVelocityY = 0.78, InBeats = 0.25,
            FadeWithRow = true, LifetimeBeats = 16
        },
        _ => new DrumSymbol { Shape = DrumSymbolShape.Star, Size = 0.18, Y = 0.3 + 0.3 * Math.Max(0, lane - 3), FadeWithRow = true, LifetimeBeats = 16 }
    };
}
