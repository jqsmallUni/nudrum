using System.Globalization;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Wordrum.App.Controls.Timeline;

/// <summary>Shared colours, pens, cursors and text for the timeline, matching the app's dark theme.</summary>
internal static class TimelinePalette
{
    private const int MaximumCachedLabels = 2000;

    // Matches the Figma "Wordrum UI" variables (see App.axaml).
    public static readonly IBrush Background = Brush("#101010");
    public static readonly IBrush LaneBackground = Brush("#141414");
    public static readonly IBrush Text = Brush("#EDEDED");
    public static readonly IBrush MutedText = Brush("#6B6B6B");
    public static readonly IBrush Accent = Brush("#D05D3F");
    public static readonly IImmutableBrush Waveform = new ImmutableSolidColorBrush(Color.Parse("#5B5FE8"));
    public static readonly IImmutableBrush WaveformRms = new ImmutableSolidColorBrush(Color.Parse("#8A8DF0"));

    public static readonly IPen Separator = Pen("#1C1C1C", 1);
    public static readonly IPen BeatLine = Pen("#1A1A1A", 1);
    public static readonly IPen BarLine = Pen("#2C2C2C", 1);
    public static readonly IPen Playhead = Pen("#F5C542", 1.5);
    public static readonly IPen Tick = Pen("#4A4A4A", 1);
    public static readonly IPen Marker = Pen("#A3A3A3", 1);
    public static readonly IPen DownbeatMarker = Pen("#D05D3F", 2);
    public static readonly IPen FirstBeatRing = Pen("#EDEDED", 1.5);
    public static readonly IPen Centre = Pen("#1C1C1C", 1);

    public static readonly IBrush[] SectionFills =
    [
        Brush("#1C1C1C"), Brush("#222222")
    ];

    public static readonly IPen SectionBorder = Pen("#333333", 1);
    public static readonly IPen SelectedSectionBorder = Pen("#A3A3A3", 1.5);

    /// <summary>Created once: each Cursor holds an OS handle, so making one per mouse move leaks them.</summary>
    public static readonly Cursor ResizeCursor = new(StandardCursorType.SizeWestEast);

    private static readonly Typeface Typeface = new(new FontFamily("fonts:Inter#Inter, $Default"));

    // Shaping text is the most expensive thing the ruler does, and the same few labels ("17", "1:30") repeat
    // every frame. Render only runs on the UI thread, so no locking is needed.
    private static readonly Dictionary<(string Text, double Size, IBrush Brush), FormattedText> Labels = [];

    public static FormattedText Label(string text, double size = 11, IBrush? brush = null)
    {
        brush ??= Text;
        var key = (text, size, brush);
        if (Labels.TryGetValue(key, out FormattedText? cached))
            return cached;

        if (Labels.Count >= MaximumCachedLabels)
            Labels.Clear();

        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface, size, brush);
        Labels[key] = label;
        return label;
    }

    private static IBrush Brush(string colour) => new ImmutableSolidColorBrush(Color.Parse(colour));

    private static IPen Pen(string colour, double thickness) => new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse(colour)), thickness);
}
