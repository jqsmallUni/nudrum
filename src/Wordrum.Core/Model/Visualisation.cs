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
/// chooses <see cref="Placement"/> wherever the user hasn't keyed it.
/// </summary>
public sealed record RulerSettings
{
    /// <summary>Beats across the screen width (S).</summary>
    public ParamTrack<double> ScreenWidth { get; init; } = ParamTrack<double>.Constant(8);

    /// <summary>How many beats earlier each row above is (L).</summary>
    public ParamTrack<double> LoopWidth { get; init; } = ParamTrack<double>.Constant(4);

    /// <summary>Screen x of a row's origin downbeat, as a fraction of the width.</summary>
    public ParamTrack<double> Placement { get; init; } = ParamTrack<double>.Constant(0.25);

    /// <summary>Where the ruler sits, as a fraction of the height.</summary>
    public ParamTrack<double> VerticalPosition { get; init; } = ParamTrack<double>.Constant(0.67);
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
    public RowMode Mode { get; init; }

    /// <summary>A pinned row. Null lets the row assigner choose.</summary>
    public int? RowChoice { get; init; }
}

public sealed record VisualLook
{
    public Typography Typography { get; init; } = new();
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
    public double Size { get; init; } = 0.06;
    public string Fill { get; init; } = "#FFFFFF";
    public bool AxisFitting { get; init; } = true;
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
    public double Padding { get; init; }
    public bool Visible { get; init; } = true;
}
