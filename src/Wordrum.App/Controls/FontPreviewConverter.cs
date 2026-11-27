using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Wordrum.Layout.Fonts;

namespace Wordrum.App.Controls;

/// <summary>
/// Turns a font choice's name into the font to draw that name in, so the font menu previews each family. Installed
/// families are found by name; the built-in Roboto (packed inside Wordrum, not installed) and font files fall back to
/// the UI font.
/// </summary>
public sealed class FontPreviewConverter : IValueConverter
{
    public static readonly FontPreviewConverter Instance = new();

    private static readonly Dictionary<string, FontFamily> Cache = [];

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string name || name.Length == 0 || name == FontLibrary.BuiltInName)
            return FontFamily.Default;
        if (!Cache.TryGetValue(name, out FontFamily? family))
        {
            family = new FontFamily(name);
            Cache[name] = family;
        }
        return family;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
