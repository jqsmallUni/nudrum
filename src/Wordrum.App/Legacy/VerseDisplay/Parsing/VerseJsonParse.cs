using System.Text.Json;

namespace Wordrum.App.Legacy;

public static class VerseJsonParse
{
    private const string DefaultColour = "white";

    public static VerseStream ParseFromJsonFile(string jsonFilePath)
    {
        if (string.IsNullOrWhiteSpace(jsonFilePath))
            throw new ArgumentException("A JSON file path is required.", nameof(jsonFilePath));

        if (!File.Exists(jsonFilePath))
            throw new FileNotFoundException($"Verse JSON file not found: {jsonFilePath}", jsonFilePath);

        string json = File.ReadAllText(jsonFilePath);
        return Parse(json);
    }

    public static VerseStream Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("notes", out JsonElement notesElement) || notesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("The JSON file must contain a 'notes' array.");

        VerseStream verse = new();
        var colourIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var colours = new List<string>();

        foreach (JsonElement noteElement in notesElement.EnumerateArray())
        {
            if (noteElement.ValueKind != JsonValueKind.Array)
                continue;

            JsonElement[] values = noteElement.EnumerateArray().ToArray();
            if (values.Length == 0)
                continue;

            string text = ReadString(values, 0);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            float startN = ReadFloat(values, 1);
            float startD = ReadFloat(values, 2);
            float lengthN = ReadFloat(values, 3);
            float lengthD = ReadFloat(values, 4);
            bool stressed = ReadBool(values, 5);
            string colour = ReadString(values, 6);
            float slide = 0f;
            bool mute = false;
            bool adlib = false;

            if (values.Length >= 8)
            {
                JsonElement prop8 = values[7];
                if (prop8.ValueKind == JsonValueKind.True || prop8.ValueKind == JsonValueKind.False)
                {
                    mute = prop8.GetBoolean();
                }
                else if (prop8.ValueKind is JsonValueKind.Number or JsonValueKind.String)
                {
                    slide = ReadFloat(values, 7);
                }
            }

            if (values.Length >= 9)
            {
                JsonElement propsElement = values[8];
                foreach (string prop in ReadStringArray(propsElement))
                {
                    if (string.Equals(prop, "muted", StringComparison.OrdinalIgnoreCase))
                        mute = true;
                    else if (string.Equals(prop, "adlib", StringComparison.OrdinalIgnoreCase))
                        adlib = true;
                }
            }

            if (values.Length >= 8 && values[7].ValueKind == JsonValueKind.Number)
                slide = values[7].GetSingle();

            float beatPosition = startD == 0f ? 0f : startN / startD;
            float lengthInBeats = lengthD == 0f ? 0f : lengthN / lengthD;

            var syllable = new Syllable(verse, text, lengthInBeats, beatPosition)
            {
                IsStressed = stressed
            };

            syllable.Tags.Add(new("S", slide));

            if (mute)
                syllable.Tags.Add(new("MUTE", 0f));
            if (adlib)
                syllable.Tags.Add(new("ADLIB", 0f));

            if (!IsDefaultColour(colour) && !string.IsNullOrWhiteSpace(colour))
            {
                if (!colourIndexMap.TryGetValue(colour, out int rhymeIndex))
                {
                    rhymeIndex = colours.Count;
                    colourIndexMap[colour] = rhymeIndex;
                    colours.Add(colour);
                }

                syllable.Tags.Add(new("R", rhymeIndex));
            }

            verse.Syllables.Add(syllable);
        }

        if (colours.Count > 0)
            verse.SetRhymeColours(colours);

        return verse;
    }

    private static string ReadString(JsonElement[] values, int index)
    {
        if (index >= values.Length)
            return string.Empty;

        JsonElement value = values[index];
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => bool.TrueString,
            JsonValueKind.False => bool.FalseString,
            _ => value.ToString()
        };
    }

    private static float ReadFloat(JsonElement[] values, int index)
    {
        if (index >= values.Length)
            return 0f;

        JsonElement value = values[index];
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetSingle(),
            JsonValueKind.String => float.TryParse(value.GetString(), out float parsed) ? parsed : 0f,
            _ => 0f
        };
    }

    private static bool ReadBool(JsonElement[] values, int index)
    {
        if (index >= values.Length)
            return false;

        JsonElement value = values[index];
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(value.GetString(), out bool parsed) && parsed,
            _ => false
        };
    }

    private static IEnumerable<string> ReadStringArray(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                    yield return item.GetString() ?? string.Empty;
            }
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            yield return value.GetString() ?? string.Empty;
        }
    }

    private static bool IsDefaultColour(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour))
            return true;

        return colour.Equals(DefaultColour, StringComparison.OrdinalIgnoreCase)
            || colour.Equals("#F7F8F9", StringComparison.OrdinalIgnoreCase)
            || colour.Equals("white", StringComparison.OrdinalIgnoreCase);
    }
}
