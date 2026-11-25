using System.Text.Json.Nodes;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 4 drops the "lead-in and duration" transition span: a transition runs over the lead-in or over the
/// syllable's duration. Projects that used it get the lead-in, where the entrance happens.
/// </summary>
internal static class Migration3To4
{
    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["visualisation"]?["look"]?["lyricDisplay"] is JsonObject display
            && display["transitionSpan"] is JsonValue span && span.TryGetValue(out string? value)
            && string.Equals(value, "LeadInAndDuration", StringComparison.OrdinalIgnoreCase))
        {
            display["transitionSpan"] = "LeadIn";
        }
        return root;
    }
}
