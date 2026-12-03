using System.Collections.Immutable;

namespace Wordrum.Core.Model;

/// <summary>
/// How the song looks. <see cref="Layout"/> holds everything tied to the screen's shape, so an aspect-ratio variant
/// can copy <see cref="Look"/> and start a fresh layout (Docs/PLAN.md §5). Later phases extend both halves.
/// </summary>
public sealed record Visualisation
{
    public VisualLayout Layout { get; set; } = new();
    public VisualLook Look { get; set; } = new();
}

public sealed record VisualLayout
{
    public CanvasSettings Canvas { get; set; } = new();

    /// <summary>How lyrics are placed on screen and how the camera moves (see Docs/placement algorithm.txt).</summary>
    public PlacementSettings Placement { get; set; } = new();

    /// <summary>Only words the user pinned to a row. Everything else is laid out automatically on each compile.</summary>
    public ImmutableDictionary<WordId, WordRow> WordRows { get; set; } = ImmutableDictionary<WordId, WordRow>.Empty;

    /// <summary>
    /// Drum hits the user moved to another row of the overlay: how many rows later (positive) or earlier (negative)
    /// than the row it's drawn on by default. An earlier row shows the same beat further right. Only moved hits are
    /// listed.
    /// </summary>
    public ImmutableDictionary<DrumHitId, int> DrumRows { get; set; } = ImmutableDictionary<DrumHitId, int>.Empty;
}

/// <summary>The design size. Exports can render it at any scale.</summary>
public sealed record CanvasSettings
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public string Background { get; set; } = "#000000";
}

/// <summary>The placement regimes a song can use. There is one for now.</summary>
public enum PlacementRegimeKind
{
    /// <summary>Rows of beats stacked downwards, each row shifted against the one before (emulates the old ruler).</summary>
    Standard
}

/// <summary>Which placement regime the song uses, and each regime's own settings.</summary>
public sealed record PlacementSettings
{
    public PlacementRegimeKind Regime { get; set; } = PlacementRegimeKind.Standard;
    public StandardRegimeSettings Standard { get; set; } = new();
}

/// <summary>
/// The standard regime's settings. In its grid, x is in beats and y in rows; (0, 0) is the first row's downbeat.
/// Each row holds <see cref="RowPattern.Width"/> beats and starts <see cref="RowPattern.Shift"/> beats left of where
/// the previous row ended, so a row down shows the same beat <c>Shift</c> beats further left.
/// </summary>
public sealed record StandardRegimeSettings
{
    public const double DefaultCameraWidth = 4;
    public const double DefaultCameraPadding = 0.5;
    public const double DefaultActiveRowPosition = 0.67;

    /// <summary>The row layouts in order; past the end of the list, the last one repeats. Always at least one.</summary>
    public ImmutableArray<RowPattern> Rows { get; set; } = [new RowPattern()];

    /// <summary>How many beats of a row the camera keeps in view.</summary>
    public double CameraWidth { get; set; } = DefaultCameraWidth;

    /// <summary>Extra beats the camera shows left of <see cref="CameraWidth"/>.</summary>
    public double CameraPaddingLeft { get; set; } = DefaultCameraPadding;

    /// <summary>Extra beats the camera shows right of <see cref="CameraWidth"/>.</summary>
    public double CameraPaddingRight { get; set; } = DefaultCameraPadding;

    /// <summary>Simple: each word on one row. Loop: each word also on every other row where the camera shows it.</summary>
    public RowMode RowMode { get; set; } = RowMode.Simple;

    /// <summary>Where the active row's baseline sits, as a fraction of the screen height from the top.</summary>
    public double ActiveRowPosition { get; set; } = DefaultActiveRowPosition;

    /// <summary>
    /// The colour of the vertical lines drawn at every beat of the active row behind the text (#RRGGBB, or #AARRGGBB
    /// for see-through). With whole-beat widths and shifts every row's beats line up on them.
    /// </summary>
    public string BeatLineColour { get; set; } = DefaultBeatLineColour;

    /// <summary>How thick the beat lines are, in pixels of the canvas (0 hides them).</summary>
    public double BeatLineThickness { get; set; } = DefaultBeatLineThickness;

    public const string DefaultBeatLineColour = "#2EF0EEE7";
    public const double DefaultBeatLineThickness = 2;

    /// <summary>The colour of the beat lines on each bar's downbeat (the 1), drawn bolder than the other beats.</summary>
    public string BarLineColour { get; set; } = DefaultBarLineColour;

    /// <summary>How thick the downbeat lines are, in pixels of the canvas (0: drawn like the other beats).</summary>
    public double BarLineThickness { get; set; } = DefaultBarLineThickness;

    public const string DefaultBarLineColour = "#66F0EEE7";
    public const double DefaultBarLineThickness = 4;

    /// <summary>The beat ruler along the bottom of the screen.</summary>
    public BeatRulerSettings Ruler { get; set; } = new();
}

/// <summary>
/// The beat ruler: a strip along the bottom of the screen showing the active row's beats (a tick every half beat,
/// numbered on the beat, the bar number at each bar line) and its syllables (tall ticks for stressed syllables, short
/// for unstressed), lined up under the display. Sizes are fractions of the canvas height; colours are hex.
/// </summary>
public sealed record BeatRulerSettings
{
    public bool Visible { get; set; } = true;

    /// <summary>
    /// How the ruler looks: a grid of faded beat lines behind the active row with the syllables marked below the
    /// words (the default), or the original strip along the bottom of the screen.
    /// </summary>
    public RulerLook Look { get; set; } = RulerLook.Grid;

    /// <summary>With the grid: how each syllable is marked below the words.</summary>
    public SyllableMark SyllableMarks { get; set; } = SyllableMark.Tick;

    /// <summary>
    /// What a bar's downbeat is labelled with: the bar's number (true) or "1", its place in the bar like the other
    /// beats (false).
    /// </summary>
    public bool BarNumbers { get; set; }

    /// <summary>The strip's height, as a fraction of the canvas height.</summary>
    public double Height { get; set; } = 0.08;

    /// <summary>The gap below the strip, as a fraction of the canvas height.</summary>
    public double BottomMargin { get; set; } = 0.03;

    /// <summary>The gap either side of the strip, as a fraction of the canvas height.</summary>
    public double SideMargin { get; set; } = 0.03;

    public string Background { get; set; } = "#0C0D10";
    public string Border { get; set; } = "#22252C";
    public string BarLine { get; set; } = "#8A93A3";
    public string BeatLine { get; set; } = "#7A8291";
    public string OffbeatLine { get; set; } = "#4F5664";
    public string BarLabel { get; set; } = "#E6E8EC";
    public string BeatLabel { get; set; } = "#9AA3B2";
    public string Stressed { get; set; } = "#E6E8EC";
    public string Unstressed { get; set; } = "#6B7280";
    public string Playhead { get; set; } = "#F59E0B";
}

public enum RulerLook
{
    /// <summary>
    /// Faded lines at every beat, 8th and 16th of the active row, stretched up behind the words and fading out at
    /// both ends; beat numbers and the syllables' marks below the words.
    /// </summary>
    Grid,

    /// <summary>A strip along the bottom of the screen with the beats, the syllables and the playhead.</summary>
    Strip
}

/// <summary>How the grid ruler marks each syllable, below the words: stressed ones bright and tall, the rest short and grey.</summary>
public enum SyllableMark
{
    /// <summary>A rounded upright tick.</summary>
    Tick,

    /// <summary>A small diamond; stressed ones glow.</summary>
    Diamond,

    /// <summary>No marks.</summary>
    None
}

/// <summary>How rhyme colours show on the words.</summary>
public enum RhymeLook
{
    /// <summary>A block of the rhyme's colour behind the words (its highlight mode decides the block's shape).</summary>
    Blocks,

    /// <summary>The words themselves in the rhyme's colour.</summary>
    Text
}

/// <summary>One row layout of the standard regime, used for <see cref="Repeat"/> rows in a row.</summary>
public sealed record RowPattern
{
    public const double MinimumWidth = 0.25;

    /// <summary>How many beats the row holds (at least <see cref="MinimumWidth"/>; fractions allowed).</summary>
    public double Width { get; set; } = 4;

    /// <summary>How far left this row starts relative to where the previous row ended, in beats (fractions allowed).</summary>
    public double Shift { get; set; } = 4;

    /// <summary>How many consecutive rows use this layout (at least 1).</summary>
    public int Repeat { get; set; } = 1;
}

public enum RowMode
{
    /// <summary>Each word is drawn on one row.</summary>
    Simple,

    /// <summary>Each word is also drawn on every other row where the camera shows it.</summary>
    Loop
}

public sealed record WordRow
{
    /// <summary>A pinned row (0-based, within the word's section). Null lets the row choice decide.</summary>
    public int? RowChoice { get; set; }
}

public sealed record VisualLook
{
    public Typography Typography { get; set; } = new();
    public LyricDisplay LyricDisplay { get; set; } = new();

    /// <summary>The drum transcript drawn into the lyrics: a symbol per voice.</summary>
    public DrumOverlay DrumOverlay { get; set; } = new();
}

/// <summary>How a syllable appears. Docs/PLAN.md §6.6; Stretch and Typewriter arrive in Phase 5.</summary>
public enum TransitionKind
{
    /// <summary>Appears at once when its span starts.</summary>
    Cut,
    Fade,

    /// <summary>Karaoke wipe: a clip edge moves left to right.</summary>
    Wipe,

    /// <summary>Grows from small to full size with a slight overshoot.</summary>
    Pop,

    /// <summary>Starts narrow and widens to its full width, its left edge fixed (best over the syllable's duration).</summary>
    Stretch,

    /// <summary>Letters appear one at a time, a cursor block over the letter being typed.</summary>
    Typewriter
}

/// <summary>The time a transition runs over.</summary>
public enum TransitionSpan
{
    /// <summary>Over the lead-in before the onset: the syllable is fully in as it is sung.</summary>
    LeadIn,

    /// <summary>Over the syllable's own duration, starting at its onset.</summary>
    Duration
}

/// <summary>
/// Song-wide lyric display settings. Phase 5 turns the ones that change over time into tracks (Docs/PLAN.md §5.1);
/// until then each is one value for the whole song.
/// </summary>
public sealed record LyricDisplay
{
    public TransitionKind Transition { get; set; } = TransitionKind.Typewriter;
    public TransitionSpan TransitionSpan { get; set; } = TransitionSpan.LeadIn;

    /// <summary>Distance between rows, as a fraction of the canvas height.</summary>
    public double RowSpacing { get; set; } = 0.09;

    /// <summary>Rows kept on screen above the active row before they fade out.</summary>
    public int HistoryRows { get; set; } = 4;

    /// <summary>Space left after the last syllable of each word, in beats.</summary>
    public double WordGapBeats { get; set; } = 0.06;

    /// <summary>How long the display takes to scroll to the next row, in beats.</summary>
    public double ScrollEaseBeats { get; set; } = 1;

    /// <summary>Used for syllables whose own lead-in isn't set, in beats.</summary>
    public double DefaultLeadInBeats { get; set; } = 0.2;

    /// <summary>
    /// Draw each syllable where it's sung (its grid position plus its slide) instead of on the grid, like the
    /// Transcriber's View mode. Rows are still chosen from the grid.
    /// </summary>
    public bool ShowSlide { get; set; }

    /// <summary>Whether rhymes show as blocks of colour behind the words or as coloured words.</summary>
    public RhymeLook RhymeLook { get; set; } = RhymeLook.Blocks;

    /// <summary>Space every rhyme highlight gets around its text, as a fraction of the canvas height.</summary>
    public double RhymePadding { get; set; } = 0.003;

    // Phase styles: how every syllable looks while it enters, while it's sung and after it, unless it sets its own
    // (SyllableOverrides). Null uses the syllable's style. See StyleResolver for the order.

    /// <summary>The style while a syllable makes its entrance (its lead-in, before it's sung).</summary>
    public StyleId? PreStyle { get; set; }

    /// <summary>The style while a syllable is sung.</summary>
    public StyleId? ActiveStyle { get; set; }

    /// <summary>The style after a syllable has been sung.</summary>
    public StyleId? PostStyle { get; set; }

    /// <summary>The style of stressed syllables (by their pronunciation). Null: stressed syllables look like the rest.</summary>
    public StyleId? StressedStyle { get; set; }

    /// <summary>Syllables' own styles. Only syllables the user changed are listed.</summary>
    public ImmutableDictionary<SyllableId, SyllableDisplay> SyllableOverrides { get; set; } = ImmutableDictionary<SyllableId, SyllableDisplay>.Empty;
}

/// <summary>When a syllable is on screen: entering (its lead-in), being sung, or after.</summary>
public enum SyllablePhase
{
    Pre,
    Active,
    Post
}

/// <summary>One syllable's own styles. Null fields follow the song.</summary>
public sealed record SyllableDisplay
{
    /// <summary>The syllable's style in every phase that doesn't set its own.</summary>
    public StyleId? Style { get; set; }
    public StyleId? PreStyle { get; set; }
    public StyleId? ActiveStyle { get; set; }
    public StyleId? PostStyle { get; set; }

    /// <summary>The syllable's own transition; null uses the song's (<see cref="LyricDisplay.Transition"/>).</summary>
    public TransitionKind? Transition { get; set; }

    public bool IsEmpty => Style is null && PreStyle is null && ActiveStyle is null && PostStyle is null && Transition is null;

    public StyleId? For(SyllablePhase phase) => phase switch
    {
        SyllablePhase.Pre => PreStyle,
        SyllablePhase.Active => ActiveStyle,
        _ => PostStyle
    };

    public SyllableDisplay With(SyllablePhase phase, StyleId? style) => phase switch
    {
        SyllablePhase.Pre => this with { PreStyle = style },
        SyllablePhase.Active => this with { ActiveStyle = style },
        _ => this with { PostStyle = style }
    };
}

/// <summary>
/// Which style a syllable uses in each phase. The first match wins: the syllable's own style for that phase, the
/// syllable's own style, the song's style for that phase, the stressed style (stressed syllables), then the base style
/// (the first one).
/// </summary>
public static class StyleResolver
{
    public static StyleId? Resolve(LyricDisplay display, SyllableId syllable, bool stressed, SyllablePhase phase)
    {
        SyllableDisplay? own = display.SyllableOverrides.GetValueOrDefault(syllable);
        // With phase styles switched off (Features.PhaseStyles), a syllable keeps one style for its whole life.
        if (!Features.PhaseStyles)
            return own?.Style ?? (stressed ? display.StressedStyle : null);
        return own?.For(phase)
            ?? own?.Style
            ?? PhaseStyle(display, phase)
            ?? (stressed ? display.StressedStyle : null);
    }

    public static StyleId? PhaseStyle(LyricDisplay display, SyllablePhase phase) => phase switch
    {
        SyllablePhase.Pre => display.PreStyle,
        SyllablePhase.Active => display.ActiveStyle,
        _ => display.PostStyle
    };

    /// <summary>The style for an id, or the base style (the first one) when the id is null or names no style.</summary>
    public static LyricStyle Style(Typography typography, StyleId? id)
    {
        ImmutableArray<LyricStyle> styles = typography.Styles.IsDefault ? [] : typography.Styles;
        if (id is { } wanted)
        {
            foreach (LyricStyle style in styles)
            {
                if (style.Id == wanted)
                    return style;
            }
        }
        return styles.IsEmpty ? new LyricStyle { Name = "Base" } : styles[0];
    }
}

public sealed record Typography
{
    public ImmutableArray<FontRef> Fonts { get; set; } = [];
    public ImmutableArray<LyricStyle> Styles { get; set; } = [];
    public ImmutableArray<RhymeStyle> RhymeStyles { get; set; } = [];
}

/// <summary>A font a style uses: a font installed on the computer (<see cref="Family"/>) or a font file (<see cref="Path"/>).</summary>
public sealed record FontRef
{
    public FontId Id { get; set; }

    /// <summary>An installed font's family name, e.g. "Impact". Empty for a font file.</summary>
    public string Family { get; set; } = "";

    /// <summary>
    /// A font file (.ttf or .otf): a path inside the project package (fonts/…), or a full path on disk until the project
    /// is saved as a package, when the file is copied in. Empty for an installed font.
    /// </summary>
    public string Path { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public bool IsVariable { get; set; }
}

/// <summary>Sizes are fractions of the canvas height.</summary>
public sealed record LyricStyle
{
    public StyleId Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>The font, from <see cref="Typography.Fonts"/>. Null is the built-in font (Roboto).</summary>
    public FontId? Font { get; set; }
    public double Size { get; set; } = 0.08;
    public string Fill { get; set; } = "#FFFFFF";

    /// <summary>
    /// Fit each syllable to its slot by moving the variable-font weight and width axes as well as stretching it.
    /// Off, or on a font without those axes, it is stretched only.
    /// </summary>
    public bool AxisFitting { get; set; } = true;

    /// <summary>The heaviest weight (<c>wght</c>) axis fitting uses, for syllables with plenty of room.</summary>
    public double Weight { get; set; } = 900;

    /// <summary>The shape of the axis-fitting curve. Higher moves to heavy and narrow sooner.</summary>
    public double FitCurve { get; set; } = 1.65;

    /// <summary>The most a word's last syllable is stretched; past this it stays narrower than its slot.</summary>
    public double MaxScaleX { get; set; } = 1.3;
}

public enum HighlightMode
{
    Text,
    Descenders,
    Individual
}

public sealed record RhymeStyle
{
    public RhymeGroupId Group { get; set; }
    public string Colour { get; set; } = "#FFFFFF";
    public HighlightMode Mode { get; set; }

    public bool Visible { get; set; } = true;
}
