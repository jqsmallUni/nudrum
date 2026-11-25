using System.Collections.Immutable;
using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Ruler;
using Wordrum.Layout.Text;

namespace Wordrum.Layout.Scene;

/// <summary>
/// Everything about the display that doesn't depend on the current time (Docs/PLAN.md §6.1). Immutable: the
/// preview keeps drawing one scene while the next compiles, then swaps it in. All lengths are in canvas units
/// (<see cref="Width"/> × <see cref="Height"/>); the painter scales them to the output size.
/// </summary>
public sealed record CompiledScene(
    float Width,
    float Height,
    SKColor Background,
    ImmutableArray<SyllableTiming> Timing,
    ImmutableArray<CompiledRow> Rows,
    ImmutableArray<GlyphRun> Runs,
    ImmutableArray<RhymeBand> Bands,
    ScrollCurve Scroll,
    ImmutableArray<LayoutIssue> Issues,
    LyricDisplay Display,
    RulerSettings Ruler,
    TempoMap TempoMap)
{
    /// <summary>Distance between row baselines, in canvas units.</summary>
    public float RowSpacing => (float)(Display.RowSpacing * Height);

    public static CompiledScene Empty(float width = 1920, float height = 1080) => new(
        width, height, SKColors.Black, [], [], [], [], ScrollCurve.Empty, [], new LyricDisplay(), new RulerSettings(), new TempoMap());
}

/// <summary>A syllable's times in seconds, with the tempo map already applied.</summary>
public readonly record struct SyllableTiming(SyllableId Id, double LeadInStart, double Onset, double End);

/// <summary>
/// One row of the display. <see cref="BaselineY"/> is in scroll space: row <see cref="Index"/> × the row spacing.
/// <see cref="ActiveFrom"/> is when the row becomes the active row (NaN for a row with no lyrics), and
/// <see cref="HiddenFrom"/> when a later section that starts on a clear screen removes it.
/// </summary>
public sealed record CompiledRow(
    int Index,
    SectionId Section,
    RowFrame Frame,
    float BeatWidth,
    float BaselineY,
    double ActiveFrom,
    double HiddenFrom,
    ImmutableArray<RulerMark> Marks,
    ImmutableArray<int> Runs,
    ImmutableArray<int> Bands);

/// <summary>A beat line on a row, at <see cref="OffsetX"/> from the placement line.</summary>
public readonly record struct RulerMark(float OffsetX, bool IsBar);

/// <summary>
/// One drawn copy of a syllable. A loop-mode word has a copy on every row it fits; <see cref="IsPrimary"/> marks
/// the copy on its chosen row, which is the one that decides when the row becomes active.
/// <see cref="OffsetX"/> is the slot's left edge relative to the placement line.
/// </summary>
public sealed record GlyphRun(
    int Index,
    SyllableId Syllable,
    WordId Word,
    int Timing,
    int Row,
    bool IsPrimary,
    float OffsetX,
    float SlotWidth,
    FittedText Text,
    SKColor Fill);

/// <summary>A rhyme highlight behind one run. <see cref="Rect"/> is relative to the placement line and the row's baseline.</summary>
public sealed record RhymeBand(int Run, RhymeGroupId Group, SKRect Rect, SKColor Colour);

/// <summary>Something the layout couldn't do well, shown to the user.</summary>
public sealed record LayoutIssue(string Message, WordId? Word = null, SectionId? Section = null);
