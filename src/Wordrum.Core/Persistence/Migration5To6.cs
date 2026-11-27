using System.Text.Json.Nodes;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 6 replaces the ruler with a placement regime (Docs/placement algorithm.txt). The ruler's starting values
/// become the standard regime: one row layout L beats wide and shifted L beats (every row starts at the same x), a
/// camera L beats wide with the rest of the old screen width (S − L) split as padding either side, and the ruler's
/// height as the active row's position. Ruler keys after the start are dropped (keyframes are off for now). The row
/// mode moves from the lyric display (and from each word) to the regime, so words keep only their pinned rows.
/// </summary>
internal static class Migration5To6
{
    private const double DefaultScreenWidth = 5, DefaultLoopWidth = 4, DefaultVerticalPosition = 0.67;

    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["visualisation"] is not JsonObject vis)
            return root;
        JsonObject layout = vis["layout"] as JsonObject ?? [];
        vis["layout"] = layout;
        JsonObject? ruler = layout["ruler"] as JsonObject;
        JsonObject? display = vis["look"]?["lyricDisplay"] as JsonObject;

        double screen = FirstValue(ruler?["screenWidth"], DefaultScreenWidth);
        int loop = Math.Max(1, (int)Math.Round(FirstValue(ruler?["loopWidth"], DefaultLoopWidth)));
        double vertical = Math.Clamp(FirstValue(ruler?["verticalPosition"], DefaultVerticalPosition), 0, 1);
        string rowMode = display?["rowMode"]?.GetValue<string>() ?? "Simple";

        layout.Remove("ruler");
        display?.Remove("rowMode");
        layout["placement"] = new JsonObject
        {
            ["regime"] = "Standard",
            ["standard"] = new JsonObject
            {
                ["rows"] = new JsonArray(new JsonObject { ["width"] = loop, ["shift"] = loop, ["repeat"] = 1 }),
                ["cameraWidth"] = (double)loop,
                ["cameraPadding"] = Math.Max(0, (screen - loop) / 2),
                ["rowMode"] = rowMode,
                ["activeRowPosition"] = vertical
            }
        };

        // Words keep only their pins; a word that only had its own row mode no longer needs an entry.
        if (layout["wordRows"] is JsonObject wordRows)
        {
            foreach (string key in wordRows.Select(p => p.Key).ToList())
            {
                if (wordRows[key] is not JsonObject row)
                    continue;
                row.Remove("mode");
                if (row["rowChoice"] is null)
                    wordRows.Remove(key);
            }
        }
        return root;
    }

    /// <summary>A track's value at the start of the song (its first key), or the fallback.</summary>
    private static double FirstValue(JsonNode? track, double fallback) =>
        (track?["keys"] as JsonArray)?.OfType<JsonObject>()
            .OrderBy(k => k["at"]?.GetValue<long>() ?? 0)
            .Select(k => k["value"]?.GetValue<double>())
            .FirstOrDefault() ?? fallback;
}
