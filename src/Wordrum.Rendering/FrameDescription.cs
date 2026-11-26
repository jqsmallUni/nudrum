using SkiaSharp;
using Wordrum.Core.Model;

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

    public List<RulerLine> RulerLines { get; } = [];
    public List<BandItem> Bands { get; } = [];
    public List<GlyphItem> Glyphs { get; } = [];

    /// <summary>Shapes drawn over the text, such as a typewriter's cursor.</summary>
    public List<BandItem> Overlays { get; } = [];
    public List<HitRegion> Hits { get; } = [];
}

/// <summary>A vertical beat line across the canvas; bar lines are drawn stronger.</summary>
public readonly record struct RulerLine(float X, bool IsBar, float Alpha);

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
