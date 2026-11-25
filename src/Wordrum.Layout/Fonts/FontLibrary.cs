using Wordrum.Core.Model;

namespace Wordrum.Layout.Fonts;

/// <summary>
/// The fonts a compile can use. Phase 2 has only the bundled default (Roboto, variable <c>wght</c> 100–900 and
/// <c>wdth</c> 75–100); fonts stored in the project arrive with the style editor in Phase 5.
/// </summary>
public sealed class FontLibrary : IDisposable
{
    private const string DefaultResource = "Wordrum.Layout.Fonts.RobotoVariable.ttf";

    private readonly Lazy<FontFace> defaultFace = new(LoadDefault);

    public FontFace Default => defaultFace.Value;

    /// <summary>The face for a style's font. Fonts that aren't loaded yet fall back to the default.</summary>
    public FontFace Resolve(FontId? font) => Default;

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
    }
}
