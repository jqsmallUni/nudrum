using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Scene;

namespace Wordrum.Layout.Placement;

// A placement regime decides where things go on screen (Docs/placement algorithm.txt). It works in its own grid
// coordinates, which the scene compiler scales to pixels: it places every syllable (a syllable drawn on several rows
// has several placements) and says how the camera, a rectangle of the grid, moves over time. Styling, fitting and
// rhyme bands stay with the scene compiler.

/// <summary>Decides where syllables sit in grid coordinates and how the camera moves.</summary>
public interface IPlacementRegime
{
    PlacementPlan Place(PlacementInput input);
}

/// <summary>Picks the regime the song's settings ask for.</summary>
public static class PlacementRegimes
{
    public static IPlacementRegime For(PlacementSettings settings) => settings.Regime switch
    {
        _ => new StandardRegime(settings.Standard)
    };
}

/// <summary>A word with only its placed syllables (those with a note), and the index of the phrase it's in.</summary>
public readonly record struct PlacedWord(Word Word, int Phrase);

/// <summary>A section with its words, in time order.</summary>
public sealed record PlacementSection(Section Section, IReadOnlyList<PlacedWord> Words);

/// <summary>What a regime needs to place a song.</summary>
/// <param name="Sections">The sections in order, each with its words.</param>
/// <param name="Timing">Each syllable's times in seconds (lead-in start, onset, end).</param>
/// <param name="Pins">Words the user pinned to a row.</param>
/// <param name="Display">The lyric display settings (word gap, scroll ease, show slide).</param>
/// <param name="Tempo">The beat grid, to turn beats into seconds.</param>
/// <param name="CameraRows">How many rows fit the screen height (the camera's height in rows).</param>
public sealed record PlacementInput(
    IReadOnlyList<PlacementSection> Sections,
    IReadOnlyDictionary<SyllableId, SyllableTiming> Timing,
    IReadOnlyDictionary<WordId, WordRow> Pins,
    LyricDisplay Display,
    TempoMap Tempo,
    double CameraRows);

/// <summary>
/// A regime's answer: the rows, where every syllable copy sits, how the camera moves, and the beat lines to draw
/// behind the text (null: none).
/// </summary>
public sealed record PlacementPlan(
    ImmutableArray<GridRow> Rows,
    ImmutableArray<SyllablePlacement> Syllables,
    CameraPath Camera,
    ImmutableArray<LayoutIssue> Issues,
    GridLines? BeatLines = null,
    BeatRulerSettings? Ruler = null);

/// <summary>
/// Beat lines down the whole screen height, within the camera's own width (not its padding), one every <see cref="Spacing"/> beats of the active row, <see cref="Thickness"/>
/// canvas pixels thick in <see cref="Colour"/> (hex). A line on a bar's downbeat uses <see cref="BarColour"/> and
/// <see cref="BarThickness"/> instead (when the thickness is above 0); a thickness of 0 leaves those lines out.
/// </summary>
public sealed record GridLines(double Spacing, string Colour, double Thickness, string BarColour = "", double BarThickness = 0);

/// <summary>
/// One row of the grid. <see cref="Y"/> is its baseline in grid rows (rows of all sections are stacked, so it's the
/// row's index in the song). <see cref="ActiveFrom"/> is when the camera arrives at it (a lead-in before its first beat), and
/// <see cref="HiddenFrom"/> when a later section that clears the screen hides it (infinity: never).
/// </summary>
/// <param name="IndexInSection">The row's number within its section (what a pin refers to), from 0.</param>
/// <param name="StartBeat">The first beat the row holds, in song beats.</param>
/// <param name="StartX">The grid x of that beat.</param>
/// <param name="Width">How many beats the row holds.</param>
public sealed record GridRow(
    int Index,
    SectionId Section,
    int IndexInSection,
    double Y,
    double StartBeat,
    double StartX,
    double Width,
    double ActiveFrom,
    double HiddenFrom);

/// <summary>
/// One drawn copy of a syllable: its slot's left edge at grid x <see cref="X"/> on row <see cref="Row"/>.
/// <see cref="IsPrimary"/> marks the copy on the word's chosen row; loop copies on other rows are not primary.
/// </summary>
public readonly record struct SyllablePlacement(SyllableId Syllable, WordId Word, int Row, double X, bool IsPrimary);

/// <summary>A rectangle of the grid: top-left corner (<see cref="X"/>, <see cref="Y"/>) and size, in grid units.</summary>
public readonly record struct GridRect(double X, double Y, double Width, double Height);

/// <summary>
/// How the camera moves. Its size is fixed; <see cref="Left"/> says where its left edge is over time (in beats) and
/// <see cref="ActiveRow"/> which row is active (fractional while it moves between rows). The active row's baseline
/// sits <see cref="RowPosition"/> of the way down the camera.
/// </summary>
/// <param name="coreLeft">How far the camera's own width starts in from its left edge (the left padding), in grid units.</param>
/// <param name="coreWidth">The camera's own width, without the padding, in grid units.</param>
public sealed class CameraPath(EasedTrack left, EasedTrack activeRow, double width, double height, double rowPosition, double coreLeft = 0, double coreWidth = double.NaN)
{
    public static readonly CameraPath Empty = new(EasedTrack.Empty, EasedTrack.Empty, StandardRegimeSettings.DefaultCameraWidth, 11, StandardRegimeSettings.DefaultActiveRowPosition);

    /// <summary>Where the camera's own width starts, in from its left edge (grid units).</summary>
    public double CoreLeft { get; } = coreLeft;

    /// <summary>The camera's own width without its padding (grid units).</summary>
    public double CoreWidth { get; } = double.IsNaN(coreWidth) ? width : coreWidth;

    public EasedTrack Left { get; } = left;
    public EasedTrack ActiveRow { get; } = activeRow;
    public double Width { get; } = width;
    public double Height { get; } = height;
    public double RowPosition { get; } = rowPosition;

    /// <summary>The fractional active row at a moment.</summary>
    public double ActiveRowAt(double seconds) => ActiveRow.ValueAt(seconds);

    /// <summary>The grid rectangle the camera shows at a moment.</summary>
    public GridRect At(double seconds) => new(Left.ValueAt(seconds), ActiveRowAt(seconds) - RowPosition * Height, Width, Height);
}
