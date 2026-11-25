using SkiaSharp;
using HB = HarfBuzzSharp;

namespace Wordrum.Layout.Fonts;

/// <summary>
/// Glyphs for a piece of text, from HarfBuzz at the font's default axis values. Advances and offsets are in ems
/// (multiply by the font size). <see cref="Clusters"/> maps each glyph to the index of the first UTF-16 character
/// it came from, so per-character effects can find their glyphs (Docs/PLAN.md §4, "Glyphs").
/// </summary>
public sealed record ShapedText(ushort[] Glyphs, float[] Advances, float[] OffsetsX, float[] OffsetsY, int[] Clusters)
{
    public float Width => Advances.Sum();
}

/// <summary>
/// One font file: the Skia typeface for drawing, a HarfBuzz font for shaping, and a cache of typefaces at
/// variable-axis positions. Thread-safe. Typefaces it returns are owned by it: callers must not dispose them.
/// </summary>
/// <remarks>Ported from the legacy <c>FontTypefaceConfiguration</c>.</remarks>
public sealed class FontFace : IDisposable
{
    // Axis values are rounded before lookup so near-identical requests share one typeface (and its warm glyph cache).
    // Steps of 1 wght and 0.5 wdth are below what is visible at display sizes.
    private const float WeightStep = 1f;
    private const float WidthStep = 0.5f;
    private const int MaximumCachedTypefaces = 1024;
    private const int MaximumCachedShapes = 8192;

    private static readonly SKFourByteTag WeightAxis = SKFourByteTag.Parse("wght");
    private static readonly SKFourByteTag WidthAxis = SKFourByteTag.Parse("wdth");

    private readonly object sync = new();
    private readonly Dictionary<(int Weight, int Width), SKTypeface> typefaces = [];
    private readonly Dictionary<string, ShapedText> shapes = new(StringComparer.Ordinal);
    private readonly HB.Blob blob;
    private readonly HB.Face face;
    private readonly HB.Font font;
    private readonly float unitsPerEm;

    public FontFace(string key, byte[] fontData)
    {
        Key = key;
        Typeface = SKTypeface.FromData(SKData.CreateCopy(fontData))
            ?? throw new ArgumentException($"'{key}' is not a font Skia can read.", nameof(fontData));

        // Not Blob.FromStream: it pins the managed array only during the call, so a later GC could move the font data
        // out from under HarfBuzz. Unmanaged memory stays put and is freed when HarfBuzz releases the blob.
        IntPtr data = System.Runtime.InteropServices.Marshal.AllocHGlobal(fontData.Length);
        System.Runtime.InteropServices.Marshal.Copy(fontData, 0, data, fontData.Length);
        blob = new HB.Blob(data, fontData.Length, HB.MemoryMode.ReadOnly, () => System.Runtime.InteropServices.Marshal.FreeHGlobal(data));
        face = new HB.Face(blob, 0);
        font = new HB.Font(face);
        font.SetFunctionsOpenType();
        unitsPerEm = face.UnitsPerEm > 0 ? face.UnitsPerEm : 1000;
        font.SetScale((int)unitsPerEm, (int)unitsPerEm);
    }

    /// <summary>Identifies the font file; part of every cache key that depends on it.</summary>
    public string Key { get; }

    /// <summary>The typeface at its default axis values.</summary>
    public SKTypeface Typeface { get; }

    /// <summary>A shared typeface at the given <c>wght</c>/<c>wdth</c>. Fonts without those axes ignore them.</summary>
    public SKTypeface GetTypeface(float weight, float width)
    {
        var key = ((int)MathF.Round(weight / WeightStep), (int)MathF.Round(width / WidthStep));
        lock (sync)
        {
            if (typefaces.TryGetValue(key, out SKTypeface? cached))
                return cached;

            // Guard against unbounded growth. Fonts and blobs already using an evicted typeface hold their own native
            // reference, so dropping ours is safe; it is left to the finalizer rather than disposed under them.
            if (typefaces.Count >= MaximumCachedTypefaces)
                typefaces.Clear();

            SKTypeface created = Typeface.Clone(
            [
                new SKFontVariationPositionCoordinate { Axis = WeightAxis, Value = key.Item1 * WeightStep },
                new SKFontVariationPositionCoordinate { Axis = WidthAxis, Value = key.Item2 * WidthStep }
            ]) ?? Typeface;
            typefaces[key] = created;
            return created;
        }
    }

    /// <summary>Shapes <paramref name="text"/> with kerning, ligatures and combining marks. Cached by text.</summary>
    public ShapedText Shape(string text)
    {
        lock (sync)
        {
            if (shapes.TryGetValue(text, out ShapedText? cached))
                return cached;

            using var buffer = new HB.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            font.Shape(buffer);

            HB.GlyphInfo[] infos = buffer.GlyphInfos;
            HB.GlyphPosition[] positions = buffer.GlyphPositions;
            int count = infos.Length;
            var shaped = new ShapedText(new ushort[count], new float[count], new float[count], new float[count], new int[count]);
            for (int i = 0; i < count; i++)
            {
                shaped.Glyphs[i] = (ushort)infos[i].Codepoint;
                shaped.Clusters[i] = (int)infos[i].Cluster;
                shaped.Advances[i] = positions[i].XAdvance / unitsPerEm;
                shaped.OffsetsX[i] = positions[i].XOffset / unitsPerEm;
                shaped.OffsetsY[i] = -positions[i].YOffset / unitsPerEm; // HarfBuzz y points up, Skia's down
            }

            if (shapes.Count >= MaximumCachedShapes)
                shapes.Clear();
            shapes[text] = shaped;
            return shaped;
        }
    }

    /// <summary>
    /// Frees the HarfBuzz objects. Typefaces are left to the finalizer: compiled scenes and their text blobs may still be
    /// drawing with them, and SkiaSharp can hand the same managed wrapper to more than one owner.
    /// </summary>
    public void Dispose()
    {
        lock (sync)
        {
            typefaces.Clear();
            shapes.Clear();
            font.Dispose();
            face.Dispose();
            blob.Dispose();
        }
    }
}
