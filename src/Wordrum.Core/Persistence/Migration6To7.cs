using System.Text.Json.Nodes;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 7 splits the standard regime's camera padding into a left and a right padding. A schema 6 padding becomes
/// both, so the camera shows the same.
/// </summary>
internal static class Migration6To7
{
    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["visualisation"]?["layout"]?["placement"]?["standard"] is not JsonObject standard)
            return root;
        if (standard["cameraPadding"] is JsonValue padding && padding.TryGetValue(out double beats))
        {
            standard["cameraPaddingLeft"] = beats;
            standard["cameraPaddingRight"] = beats;
        }
        standard.Remove("cameraPadding");
        return root;
    }
}
