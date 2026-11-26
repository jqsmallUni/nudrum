using System.Text.Json.Nodes;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 5 gives the ruler's placement in beats from the left edge ("downbeat") instead of as a fraction of the screen
/// width, so changing the screen width no longer moves it. Each placement key becomes placement × the screen width (in
/// beats) in force at that key.
/// </summary>
internal static class Migration4To5
{
    private const double DefaultScreenWidth = 8; // the schema 4 default

    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["visualisation"]?["layout"]?["ruler"] is not JsonObject ruler || ruler["placement"] is not JsonObject placement)
            return root;

        var screenKeys = (ruler["screenWidth"]?["keys"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(k => (At: k["at"]?.GetValue<long>() ?? 0, Value: k["value"]?.GetValue<double>() ?? DefaultScreenWidth))
            .OrderBy(k => k.At)
            .ToList();
        double ScreenAt(long at)
        {
            double value = screenKeys.Count > 0 ? screenKeys[0].Value : DefaultScreenWidth;
            foreach (var key in screenKeys)
            {
                if (key.At <= at)
                    value = key.Value;
            }
            return value;
        }

        if (placement["keys"] is JsonArray keys)
        {
            foreach (JsonObject key in keys.OfType<JsonObject>())
            {
                long at = key["at"]?.GetValue<long>() ?? 0;
                double fraction = key["value"]?.GetValue<double>() ?? 0.25;
                key["value"] = fraction * ScreenAt(at);
            }
        }
        ruler.Remove("placement");
        ruler["downbeat"] = placement;
        return root;
    }
}
