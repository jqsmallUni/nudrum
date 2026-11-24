using System.Text.Json.Nodes;

namespace Wordrum.Core.Persistence;

/// <summary>
/// Schema 2 stored a first beat, tempo segments and meter anchors as separate lists. Schema 3 stores beat sections:
/// downbeat, tempo, time signature and a number of bars each. Every point where the tempo or time signature changed
/// starts a new section. The last section runs to the end of the audio (or 64 bars when there's no audio).
/// </summary>
internal static class Migration2To3
{
    private const int BarsWithoutAudio = 64;

    public static JsonObject Upgrade(JsonObject root)
    {
        if (root["project"]?["song"] is not JsonObject song || song["tempoMap"] is not JsonObject map)
            return root;

        double first = map["firstBeatSeconds"] is JsonValue fv && fv.TryGetValue(out double f) ? f : 0;
        var segments = (map["segments"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => (AtBeat: (int)s["atBeat"]!, BeatSeconds: (double)s["beatSeconds"]!)).OrderBy(s => s.AtBeat).ToList();
        var meters = (map["meters"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(m => (AtBeat: (int)m["atBeat"]!, Numerator: (int)m["numerator"]!, Denominator: (int)m["denominator"]!)).OrderBy(m => m.AtBeat).ToList();
        double? duration = song["audio"]?["durationSeconds"] is JsonValue dv && dv.TryGetValue(out double d) ? d : null;

        map.Remove("firstBeatSeconds");
        map.Remove("segments");
        map.Remove("meters");
        var sections = new JsonArray();
        map["sections"] = sections;
        if (segments.Count == 0)
            return root;

        if (meters.Count == 0 || meters[0].AtBeat != 0)
            meters.Insert(0, (0, 4, 4));
        var breaks = segments.Select(s => s.AtBeat).Concat(meters.Select(m => m.AtBeat)).Where(b => b >= 0).Distinct().Order().ToList();

        double SecondsAtBeat(int beat)
        {
            double t = first;
            for (int i = 0; i < segments.Count; i++)
            {
                int end = i + 1 < segments.Count ? Math.Min(segments[i + 1].AtBeat, beat) : beat;
                if (end <= segments[i].AtBeat) break;
                t += (end - segments[i].AtBeat) * segments[i].BeatSeconds;
            }
            return t;
        }

        for (int k = 0; k < breaks.Count; k++)
        {
            int beat = breaks[k];
            double beatSeconds = segments.Last(s => s.AtBeat <= beat).BeatSeconds;
            var meter = meters.Last(m => m.AtBeat <= beat);
            double downbeat = SecondsAtBeat(beat);
            int bars = k + 1 < breaks.Count
                ? Math.Max(1, (int)Math.Ceiling((breaks[k + 1] - beat) / (double)meter.Numerator))
                : duration is { } dur ? Math.Max(1, (int)Math.Ceiling((dur - downbeat) / (meter.Numerator * beatSeconds) - 1e-6)) : BarsWithoutAudio;
            sections.Add(new JsonObject
            {
                ["downbeatSeconds"] = downbeat,
                ["beatSeconds"] = beatSeconds,
                ["numerator"] = meter.Numerator,
                ["denominator"] = meter.Denominator,
                ["bars"] = bars,
                ["source"] = "Manual"
            });
        }
        return root;
    }
}
