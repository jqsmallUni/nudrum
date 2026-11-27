using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Placement;

namespace Wordrum.Rendering;

/// <summary>
/// One frame as a flat list of draw items in layer order, in canvas units (Docs/PLAN.md §6.1). Painting is a plain
/// loop over it. <see cref="Hits"/> are the syllables' on-screen rectangles, for editor overlays and hit testing.
/// </summary>
public sealed class FrameDescription
{
    public FrameDescription(float width, float height, SKColor background)
    {
        Width = width;
        Height = height;
        Background = background;
    }

    public float Width { get; }
    public float Height { get; }
    public SKColor Background { get; }

    /// <summary>The fractional active row the frame was evaluated at.</summary>
    public double Scroll { get; init; }

    /// <summary>The part of the placement grid the camera showed, in grid units.</summary>
    public GridRect Camera { get; init; }

    /// <summary>Canvas units per beat.</summary>
    public float BeatWidth { get; init; }

    /// <summary>Each drawn syllable's slot: where its onset is, its row's beat width and baseline.</summary>
    public List<SlotItem> Slots { get; } = [];

    /// <summary>Beat lines across the whole height, drawn first (behind everything else).</summary>
    public List<LineItem> Lines { get; } = [];

    /// <summary>Drum effects, drawn behind the text (the drums layer).</summary>
    public List<EffectItem> Effects { get; } = [];
    public List<BandItem> Bands { get; } = [];
    public List<GlyphItem> Glyphs { get; } = [];

    /// <summary>The beat ruler along the bottom, drawn over everything; null when it's hidden.</summary>
    public RulerFrame? Ruler { get; set; }

    /// <summary>Shapes drawn over the text, such as a typewriter's cursor.</summary>
    public List<BandItem> Overlays { get; } = [];
    public List<HitRegion> Hits { get; } = [];
}

/// <summary>The shapes drum effects are made of.</summary>
public enum EffectShape
{
    /// <summary>A filled circle fading from its colour at the centre to clear at <see cref="EffectItem.Radius"/>.</summary>
    Glow,

    /// <summary>A circle's outline, <see cref="EffectItem.Stroke"/> thick.</summary>
    Ring,

    /// <summary>A small filled circle.</summary>
    Dot
}

/// <summary>One shape of a drum effect, in canvas units.</summary>
public readonly record struct EffectItem(EffectShape Shape, SKPoint Centre, float Radius, float Stroke, SKColor Colour, float Alpha);

/// <summary>A vertical line from the top of the canvas to the bottom.</summary>
public readonly record struct LineItem(float X, SKColor Colour, float Thickness);

/// <summary>
/// The beat ruler this frame: its strip (<see cref="Strip"/>, rounded by <see cref="Radius"/>), the ticks inside it,
/// the beat and bar numbers, and the playhead (null when the playhead's beat is outside the strip).
/// </summary>
public sealed class RulerFrame(SKRect strip, float radius, SKColor background, SKColor border)
{
    public SKRect Strip { get; } = strip;
    public float Radius { get; } = radius;
    public SKColor Background { get; } = background;
    public SKColor Border { get; } = border;
    public List<RectItem> Ticks { get; } = [];
    public List<LabelItem> Labels { get; } = [];
    public PlayheadItem? Playhead { get; set; }
}

/// <summary>A filled rectangle.</summary>
public readonly record struct RectItem(SKRect Rect, SKColor Colour);

/// <summary>Text drawn with its left end and baseline at (<see cref="X"/>, <see cref="Y"/>).</summary>
public readonly record struct LabelItem(string Text, float X, float Y, float Size, SKColor Colour, SKTypeface Typeface);

/// <summary>A vertical playhead line from <see cref="Top"/> to <see cref="Bottom"/> with a triangle cap at the top.</summary>
public readonly record struct PlayheadItem(float X, float Top, float Bottom, float Width, float CapWidth, float CapHeight, SKColor Colour);

/// <summary>A rhyme highlight rectangle.</summary>
public readonly record struct BandItem(SKRect Rect, SKColor Colour, float Alpha);

/// <summary>
/// A syllable's text: draw <see cref="Blob"/> with its origin at (<see cref="X"/>, <see cref="Y"/>), scaled by
/// <see cref="Scale"/> about <see cref="Pivot"/>, and clipped to <see cref="Clip"/> when it has one (wipes).
/// </summary>
public readonly record struct GlyphItem(
    SyllableId Syllable,
    SKTextBlob Blob,
    float X,
    float Y,
    SKColor Colour,
    float Alpha,
    float Scale,
    SKPoint Pivot,
    SKRect? Clip,
    float ScaleX = 1);

public readonly record struct HitRegion(SyllableId Syllable, SKRect Rect);

/// <summary>A drawn syllable's slot: its onset at <see cref="X"/> on the row with baseline <see cref="Baseline"/>, <see cref="BeatWidth"/> canvas units per beat.</summary>
public readonly record struct SlotItem(SyllableId Syllable, float X, float Baseline, float BeatWidth, bool IsPrimary);
