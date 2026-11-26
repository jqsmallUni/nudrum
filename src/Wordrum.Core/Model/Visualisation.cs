using System.Collections.Immutable;

namespace Wordrum.Core.Model;

/// <summary>
/// How the song looks. <see cref="Layout"/> holds everything tied to the screen's shape, so an aspect-ratio variant
/// can copy <see cref="Look"/> and start a fresh layout (Docs/PLAN.md §5). Later phases extend both halves.
/// </summary>
public sealed record Visualisation
{
    public VisualLayout Layout { get; init; } = new();
    public VisualLook Look { get; init; } = new();
}

public sealed record VisualLayout
{
    public CanvasSettings Canvas { get; init; } = new();
    public RulerSettings Ruler { get; init; } = new();

    /// <summary>Only words the user changed. Everything else is laid out automatically on each compile.</summary>
    public ImmutableDictionary<WordId, WordRow> WordRows { get; init; } = ImmutableDictionary<WordId, WordRow>.Empty;
}

/// <summary>The design size. Exports can render it at any scale.</summary>
public sealed record CanvasSettings
{
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public string Background { get; init; } = "#000000";
}

/// <summary>
/// See Docs/PLAN.md §5.2. Only the user sets <see cref="ScreenWidth"/> and <see cref="LoopWidth"/>; the program
/// chooses <see cref="Downbeat"/> wherever the user hasn't keyed it.
/// </summary>
public sealed record RulerSettings
{
    public const double DefaultScreenWidth = 5;
    public const double DefaultLoopWidth = 4;
    public const double DefaultDownbeat = 0.625;
    public const double DefaultVerticalPosition = 0.67;

    /// <summary>Beats across the screen width (S).</summary>
    public ParamTrack<double> ScreenWidth { get; init; } = ParamTrack<double>.Constant(DefaultScreenWidth);

    /// <summary>How many beats earlier each row above is (L).</summary>
    public ParamTrack<double> LoopWidth { get; init; } = ParamTrack<double>.Constant(DefaultLoopWidth);

    /// <summary>
    /// Where each row's loop starts: the beat-widths from the left edge of the screen to the row's first downbeat.
    /// Kept in beats, so changing <see cref="ScreenWidth"/> doesn't move it.
    /// </summary>
    public ParamTrack<double> Downbeat { get; init; } = ParamTrack<double>.Constant(DefaultDownbeat);

    /// <summary>Where the ruler sits, as a fraction of the height.</summary>
    public ParamTrack<double> VerticalPosition { get; init; } = ParamTrack<double>.Constant(DefaultVerticalPosition);
}

public enum RowMode
{
    /// <summary>The word is drawn on one row.</summary>
    Simple,

    /// <summary>The word is drawn on every row where it fits.</summary>
    Loop
}

public sealed record WordRow
{
    /// <summary>This word's own row mode; null follows <see cref="LyricDisplay.RowMode"/>.</summary>
    public RowMode? Mode { get; init; }

    /// <summary>A pinned row. Null lets the row assigner choose.</summary>
    public int? RowChoice { get; init; }
}

public sealed record VisualLook
{
    public Typography Typography { get; init; } = new();
    public LyricDisplay LyricDisplay { get; init; } = new();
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
    public TransitionKind Transition { get; init; } = TransitionKind.Typewriter;
    public TransitionSpan TransitionSpan { get; init; } = TransitionSpan.LeadIn;

    /// <summary>Distance between rows, as a fraction of the canvas height.</summary>
    public double RowSpacing { get; init; } = 0.09;

    /// <summary>Rows kept on screen above the active row before they fade out.</summary>
    public int HistoryRows { get; init; } = 4;

    /// <summary>Space left after the last syllable of each word, in beats.</summary>
    public double WordGapBeats { get; init; } = 0.06;

    /// <summary>How long the display takes to scroll to the next row, in beats.</summary>
    public double ScrollEaseBeats { get; init; } = 1;

    /// <summary>The row mode of every word that doesn't set its own (<see cref="WordRow.Mode"/>).</summary>
    public RowMode RowMode { get; init; } = RowMode.Simple;

    /// <summary>Used for syllables whose own lead-in isn't set, in beats.</summary>
    public double DefaultLeadInBeats { get; init; } = 0.2;
}

public sealed record Typography
{
    public ImmutableArray<FontRef> Fonts { get; init; } = [];
    public ImmutableArray<LyricStyle> Styles { get; init; } = [];
    public ImmutableArray<RhymeStyle> RhymeStyles { get; init; } = [];
}

public sealed record FontRef
{
    public FontId Id { get; init; }
    public string Path { get; init; } = "";
    public string ContentHash { get; init; } = "";
    public bool IsVariable { get; init; }
}

/// <summary>Sizes are fractions of the canvas height.</summary>
public sealed record LyricStyle
{
    public StyleId Id { get; init; }
    public string Name { get; init; } = "";
    public FontId? Font { get; init; }
    public double Size { get; init; } = 0.08;
    public string Fill { get; init; } = "#FFFFFF";

    /// <summary>
    /// Fit each syllable to its slot by moving the variable-font weight and width axes as well as stretching it.
    /// Off, or on a font without those axes, it is stretched only.
    /// </summary>
    public bool AxisFitting { get; init; } = true;

    /// <summary>The heaviest weight (<c>wght</c>) axis fitting uses, for syllables with plenty of room.</summary>
    public double Weight { get; init; } = 900;

    /// <summary>The shape of the axis-fitting curve. Higher moves to heavy and narrow sooner.</summary>
    public double FitCurve { get; init; } = 1.65;

    /// <summary>The most a word's last syllable is stretched; past this it stays narrower than its slot.</summary>
    public double MaxScaleX { get; init; } = 1.3;
}

public enum HighlightMode
{
    Text,
    Descenders,
    Individual
}

public sealed record RhymeStyle
{
    public RhymeGroupId Group { get; init; }
    public string Colour { get; init; } = "#FFFFFF";
    public HighlightMode Mode { get; init; }

    /// <summary>Space around the highlighted text, as a fraction of the canvas height.</summary>
    public double Padding { get; init; } = 0.003;
    public bool Visible { get; init; } = true;
}
