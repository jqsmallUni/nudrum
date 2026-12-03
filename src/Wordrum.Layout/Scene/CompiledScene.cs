using System.Collections.Immutable;
using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Text;

namespace Wordrum.Layout.Scene;

/// <summary>
/// Everything about the display that doesn't depend on the current time (Docs/PLAN.md §6.1). Immutable: the
/// preview keeps drawing one scene while the next compiles, then swaps it in. All lengths are in canvas units
/// (<see cref="Width"/> × <see cref="Height"/>); the painter scales them to the output size.
/// <para>
/// Positions are in world space: the placement regime's grid scaled to canvas units, <see cref="BeatWidth"/> per grid
/// beat across and <see cref="RowSpacing"/> per grid row down. Each frame, the <see cref="Camera"/>'s rectangle at that
/// time says which part of the world is on screen.
/// </para>
/// </summary>
public sealed record CompiledScene(
    float Width,
    float Height,
    SKColor Background,
    ImmutableArray<SyllableTiming> Timing,
    ImmutableArray<CompiledRow> Rows,
    ImmutableArray<GlyphRun> Runs,
    ImmutableArray<RhymeBand> Bands,
    CameraPath Camera,
    float BeatWidth,
    ImmutableArray<LayoutIssue> Issues,
    LyricDisplay Display,
    TempoMap TempoMap,
    BeatLineStyle? BeatLines = null,
    RulerStyle? Ruler = null,
    ImmutableArray<RowEntry> Entries = default,
    DrumTrack? Drums = null)
{
    /// <summary>
    /// The row the beat ruler (and the beat lines) read at a moment: the row of the syllable that most recently began
    /// entering (its lead-in started). So the ruler moves on to a row only as that row's first syllable comes in.
    /// Before any syllable, the first one's row; with no syllables, <paramref name="fallback"/>.
    /// </summary>
    public int RulerRowAt(double seconds, int fallback)
    {
        if (Entries.IsDefaultOrEmpty)
            return fallback;
        int lo = 0, hi = Entries.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Entries[mid].Time <= seconds)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return Entries[Math.Max(0, found)].Row;
    }

    /// <summary>Distance between row baselines, in canvas units (one grid row).</summary>
    public float RowSpacing => (float)(Display.RowSpacing * Height);

    public static CompiledScene Empty(float width = 1920, float height = 1080) => new(
        width, height, SKColors.Black, [], [], [], [], CameraPath.Empty, width / (float)CameraPath.Empty.Width, [], new LyricDisplay(), new TempoMap());
}

/// <summary>
/// The beat ruler's look: a grid behind the active row (<see cref="RulerLook.Grid"/>) or a strip along the bottom; where
/// the strip is on the canvas, the colours, and the typefaces for its numbers. <see cref="TextSize"/> (the lyrics' base
/// font size, in canvas units) is what the grid is measured in. What it shows (the active row's beats and syllables) is
/// worked out each frame.
/// </summary>
public sealed record RulerStyle(
    SKRect Strip,
    SKColor Background,
    SKColor Border,
    SKColor BarLine,
    SKColor BeatLine,
    SKColor OffbeatLine,
    SKColor BarLabel,
    SKColor BeatLabel,
    SKColor Stressed,
    SKColor Unstressed,
    SKColor Playhead,
    SKTypeface LabelFace,
    SKTypeface BarLabelFace,
    bool BarNumbers = false,
    RulerLook Look = RulerLook.Strip,
    SyllableMark Marks = SyllableMark.Tick,
    float TextSize = 72);

/// <summary>
/// Beat lines behind the text, every <see cref="Spacing"/> beats of the active row: their colour and thickness in canvas
/// units, and the bolder look of a bar's downbeat (<see cref="BarThickness"/> 0: none).
/// </summary>
public sealed record BeatLineStyle(double Spacing, SKColor Colour, float Thickness, SKColor BarColour = default, float BarThickness = 0);

/// <summary>When a syllable on <see cref="Row"/> begins entering (its lead-in start, in seconds).</summary>
public readonly record struct RowEntry(double Time, int Row);

/// <summary>A syllable's times in seconds, with the tempo map already applied.</summary>
public readonly record struct SyllableTiming(SyllableId Id, double LeadInStart, double Onset, double End);

/// <summary>
/// One row of the display. <see cref="BaselineY"/> is in world space (the row's grid y × the row spacing).
/// <see cref="ActiveFrom"/> is when the row becomes the active row (a lead-in before its first beat), and
/// <see cref="HiddenFrom"/> when a later section that starts on a clear screen removes it.
/// </summary>
/// <param name="IndexInSection">The row's number within its section, from 0 (what a pinned row refers to).</param>
/// <param name="StartBeat">The row's first beat (song beats), at grid x <paramref name="StartX"/>.</param>
/// <param name="Width">How many beats the row holds, from <paramref name="StartBeat"/>.</param>
public sealed record CompiledRow(
    int Index,
    SectionId Section,
    int IndexInSection,
    float BaselineY,
    double ActiveFrom,
    double HiddenFrom,
    ImmutableArray<int> Runs,
    ImmutableArray<int> Bands,
    double StartBeat = 0,
    double StartX = 0,
    double Width = 0)
{
    /// <summary>Whether the row holds song beat <paramref name="beat"/> (its last beat's end belongs to the next row).</summary>
    public bool Holds(double beat) => beat >= StartBeat - 1e-9 && beat < StartBeat + Width - 1e-9;

    /// <summary>The grid x at which this row shows song beat <paramref name="beat"/>.</summary>
    public double XOf(double beat) => StartX + (beat - StartBeat);

    /// <summary>The song beat this row shows at grid x <paramref name="x"/>.</summary>
    public double BeatAt(double x) => StartBeat + (x - StartX);
}

/// <summary>
/// One drawn copy of a syllable. A loop-mode word has a copy on several rows; <see cref="IsPrimary"/> marks the copy
/// on its chosen row. <see cref="X"/> is the slot's left edge in world space.
/// <see cref="Text"/> and <see cref="Fill"/> are how it looks after it's sung (and the default); a syllable whose style
/// changes while it enters or is sung has those looks fitted too (<see cref="Entering"/>, <see cref="Sung"/>), each in
/// the same slot, so nothing around it moves.
/// </summary>
public sealed record GlyphRun(
    int Index,
    SyllableId Syllable,
    WordId Word,
    int Timing,
    int Row,
    bool IsPrimary,
    float X,
    float SlotWidth,
    FittedText Text,
    SKColor Fill,
    RunLook? Entering = null,
    RunLook? Sung = null,
    bool Stressed = false,
    TransitionKind? Transition = null)
{
    /// <summary>The look at a moment: entering until it's sung, sung until it ends, then the resting look.</summary>
    public RunLook LookAt(double seconds, SyllableTiming timing) =>
        seconds < timing.Onset ? Entering ?? Resting
        : seconds < timing.End ? Sung ?? Resting
        : Resting;

    public RunLook Resting => new(Text, Fill);
}

/// <summary>A syllable fitted in one style: its text and colour.</summary>
public sealed record RunLook(FittedText Text, SKColor Fill);

/// <summary>A rhyme highlight behind one run. <see cref="Rect"/> is in world x, and relative to the row's baseline in y.</summary>
public sealed record RhymeBand(int Run, RhymeGroupId Group, SKRect Rect, SKColor Colour);

/// <summary>Something the layout couldn't do well, shown to the user.</summary>
public sealed record LayoutIssue(string Message, WordId? Word = null, SectionId? Section = null);

/// <summary>
/// The drum overlay's hits, in time order, with each voice's symbol already resolved. <see cref="LongestLifetime"/> (in
/// seconds) lets a frame find the symbols still on screen with one range lookup. <see cref="TextSize"/> is the lyrics'
/// base font size in canvas units, the unit symbols are sized and placed in.
/// </summary>
/// <param name="Loop">Draw each hit on every row of its section that shows its beat on screen, as the lyrics' loop mode does.</param>
public sealed record DrumTrack(ImmutableArray<DrumEvent> Events, double LongestLifetime, float TextSize, bool Loop = false)
{
    /// <summary>Index of the first event at or after <paramref name="seconds"/>.</summary>
    public int FirstAtOrAfter(double seconds)
    {
        int lo = 0, hi = Events.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Events[mid].Seconds < seconds)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }
}

/// <summary>
/// One drum hit in the overlay: when it plays and when its symbol is gone (<see cref="EndSeconds"/>), the hit's song
/// beat (where it goes across, on the row holding that beat), its velocity, its voice's symbol and colour, and how
/// many rows the user moved it from its default row (<see cref="RowShift"/>).
/// </summary>
/// <param name="WordColour">The colour of the word being sung as the hit plays (its rhyme colour, or its text colour), or null when no word is.</param>
public readonly record struct DrumEvent(double Seconds, double EndSeconds, double Beat, DrumHitId Hit, DrumVoiceId Voice, float Velocity, DrumSymbol Symbol, SKColor Colour, int RowShift = 0, SKColor? WordColour = null);
