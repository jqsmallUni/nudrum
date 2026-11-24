using System.Text.Json.Nodes;
using Wordrum.Core.Time;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 1 stored one marker per beat, with the first downbeat as a meter anchor somewhere among them.
/// Schema 2 stores a single first beat (bar 1, beat 1) plus tempo segments. The old downbeat becomes the first beat,
/// the average beat length becomes the tempo, and every tick position (sections, syllables, drum hits) shifts so
/// it stays on the same audio.
/// </summary>
internal static class Migration1To2
{
    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["song"] is not JsonObject song || song["tempoMap"] is not JsonObject map)
            return root;

        var markers = (map["beatMarkers"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(m => (Index: (int)m["index"]!, Seconds: (double)m["seconds"]!))
            .OrderBy(m => m.Index)
            .ToList();
        var meters = (map["meters"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(m => (AtBeat: (int)m["atBeat"]!, Numerator: (int)m["numerator"]!, Denominator: (int)m["denominator"]!))
            .OrderBy(m => m.AtBeat)
            .ToList();
        map.Remove("beatMarkers");

        if (markers.Count < 2)
        {
            map["firstBeatSeconds"] = 0.0;
            map["segments"] = new JsonArray();
            map["meters"] = new JsonArray();
            return root;
        }

        double beatSeconds = (markers[^1].Seconds - markers[0].Seconds) / (markers[^1].Index - markers[0].Index);
        int downbeat = meters.Count > 0 ? meters[0].AtBeat : markers[0].Index;
        (int Index, double Seconds) anchor = markers.MinBy(m => Math.Abs(m.Index - downbeat));

        map["firstBeatSeconds"] = anchor.Seconds + (downbeat - anchor.Index) * beatSeconds;
        map["segments"] = new JsonArray(new JsonObject { ["atBeat"] = 0, ["beatSeconds"] = beatSeconds, ["source"] = "Manual" });

        var upgradedMeters = new JsonArray();
        foreach (var meter in meters.Where((m, i) => i == 0 || m.AtBeat > downbeat))
            upgradedMeters.Add(new JsonObject { ["atBeat"] = Math.Max(0, meter.AtBeat - downbeat), ["numerator"] = meter.Numerator, ["denominator"] = meter.Denominator, ["source"] = "Manual" });
        map["meters"] = upgradedMeters;

        long shift = -(long)downbeat * Tick.PerBeat;
        if (shift != 0)
            ShiftTicks(song, shift);
        return root;
    }

    private static void ShiftTicks(JsonObject song, long shift)
    {
        foreach (JsonObject section in (song["sections"] as JsonArray ?? []).OfType<JsonObject>())
        {
            Shift(section, "start", shift);
            Shift(section, "end", shift);
        }

        foreach (JsonObject phrase in (song["lyrics"]?["phrases"] as JsonArray ?? []).OfType<JsonObject>())
            foreach (JsonObject word in (phrase["words"] as JsonArray ?? []).OfType<JsonObject>())
                foreach (JsonObject syllable in (word["syllables"] as JsonArray ?? []).OfType<JsonObject>())
                    Shift(syllable, "onset", shift);

        foreach (JsonObject hit in (song["drums"]?["hits"] as JsonArray ?? []).OfType<JsonObject>())
            Shift(hit, "at", shift);
    }

    private static void Shift(JsonObject node, string property, long shift)
    {
        if (node[property] is JsonValue value && value.TryGetValue(out long tick))
            node[property] = tick + shift;
    }
}
