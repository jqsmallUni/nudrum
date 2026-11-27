using System.Collections.Concurrent;
using SkiaSharp;
using Wordrum.Core.Model;

namespace Wordrum.Layout.Fonts;

/// <summary>
/// The fonts a compile can use: the bundled default (Roboto, variable <c>wght</c> 100–900 and <c>wdth</c> 75–100),
/// fonts installed on the computer (by family name) and font files. Each is loaded once. A font that can't be found
/// falls back to the default.
/// </summary>
public sealed class FontLibrary : IDisposable
{
    private const string DefaultResource = "Wordrum.Layout.Fonts.RobotoVariable.ttf";

    /// <summary>What the built-in font is called in font lists.</summary>
    public const string BuiltInName = "Roboto (built in)";

    private readonly Lazy<FontFace> defaultFace = new(LoadDefault);
    private readonly ConcurrentDictionary<string, FontFace?> faces = new(StringComparer.OrdinalIgnoreCase);

    public FontFace Default => defaultFace.Value;

    /// <summary>
    /// The open project package's folder, for font files stored inside it (relative paths such as fonts/X.ttf). Null
    /// where the project has no folder; such fonts then fall back to the default.
    /// </summary>
    public string? PackageFolder { get; set; }

    /// <summary>The face for a style's font. Fonts that can't be loaded fall back to the default.</summary>
    public FontFace Resolve(FontId? font, IReadOnlyList<FontRef>? fonts = null)
    {
        if (font is not { } id || fonts?.FirstOrDefault(f => f.Id == id) is not { } reference)
            return Default;
        return Load(reference) ?? Default;
    }

    /// <summary>The families of the fonts installed on this computer, sorted. Empty where there are none (the browser).</summary>
    public static IReadOnlyList<string> InstalledFamilies()
    {
        try
        {
            return [.. SKFontManager.Default.FontFamilies.Where(f => !string.IsNullOrWhiteSpace(f) && !f.StartsWith('@'))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception)
        {
            return [];
        }
    }

    private FontFace? Load(FontRef reference)
    {
        string? file = reference.Path.Length == 0 ? null
            : Path.IsPathRooted(reference.Path) ? reference.Path
            : PackageFolder is { Length: > 0 } folder ? Path.Combine(folder, reference.Path) : null;
        if (reference.Path.Length > 0 && file is null)
            return null; // a package font with no package to read it from
        string key = file is not null ? "file:" + Path.GetFullPath(file) : "family:" + reference.Family;
        return faces.GetOrAdd(key, _ =>
        {
            try
            {
                byte[]? data = file is not null
                    ? File.Exists(file) ? File.ReadAllBytes(file) : null
                    : InstalledFontData(reference.Family);
                return data is null ? null : new FontFace(key, data);
            }
            catch (Exception)
            {
                return null; // not a font we can read: the default stands in
            }
        });
    }

    private static byte[]? InstalledFontData(string family)
    {
        if (string.IsNullOrWhiteSpace(family))
            return null;
        using SKTypeface? typeface = SKFontManager.Default.MatchFamily(family);
        if (typeface is null || !string.Equals(typeface.FamilyName, family, StringComparison.OrdinalIgnoreCase))
            return null; // Skia substitutes another family for an unknown name
        using SKStreamAsset? stream = typeface.OpenStream();
        if (stream is null || stream.Length <= 0)
            return null;
        var data = new byte[stream.Length];
        return stream.Read(data, data.Length) == data.Length ? data : null;
    }

    private static FontFace LoadDefault()
    {
        using Stream stream = typeof(FontLibrary).Assembly.GetManifestResourceStream(DefaultResource)
            ?? throw new InvalidOperationException($"The default font resource '{DefaultResource}' is missing.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new FontFace("default:roboto-variable", copy.ToArray());
    }

    public void Dispose()
    {
        if (defaultFace.IsValueCreated)
            defaultFace.Value.Dispose();
        foreach (FontFace? face in faces.Values)
            face?.Dispose();
        faces.Clear();
    }
}
