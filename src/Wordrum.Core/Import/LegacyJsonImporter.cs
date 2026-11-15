using System.Collections.Immutable;
using System.Text.Json;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Import;

public sealed record LegacyImportOptions
{
    public string Name { get; init; } = "Imported verse";

    /// <summary>The legacy format has no audio, so the beat grid is a constant tempo.</summary>
    public double Bpm { get; init; } = 90;

    /// <summary>A rest at least this long (in beats) starts a new phrase.</summary>
    public double PhraseGapBeats { get; init; } = 1;
}

/// <summary>
/// Reads the old <c>{ "notes": [[text, startN, startD, lenN, lenD, stressed, colour, slide|muted, [flags]], ...] }</c>
/// format into a new project, so existing verse files can drive the new renderer before audio analysis exists.
/// Temporary: delete once alignment works (Docs/PLAN.md §10).
/// </summary>
/// <remarks>
/// The format has no word boundaries, so every note becomes a one-syllable word. Phrases are split at rests.
/// Slide, muted and ad-lib flags are dropped. Each colour other than white becomes a rhyme group with that colour.
/// </remarks>
public static class LegacyJsonImporter
{
    private const string TrailingPunctuation = ",.!?;:";

    public static Project Import(string json, LegacyImportOptions? options = null)
    {
        options ??= new LegacyImportOptions();
        List<LegacyNote> notes = ReadNotes(json);
        notes.Sort((a, b) => a.Onset.CompareTo(b.Onset));

        Project project = Project.CreateNew(options.Name);
        int nextId = project.Meta.NextId;
        int TakeId() => nextId++;

        var rhymeGroups = new Dictionary<string, (RhymeGroupId Id, ImmutableArray<RhymeMember>.Builder Members)>(StringComparer.OrdinalIgnoreCase);
        var phrases = ImmutableArray.CreateBuilder<Phrase>();
        var words = ImmutableArray.CreateBuilder<Word>();
        Tick? previousEnd = null;
        Tick gap = Tick.FromBeats(options.PhraseGapBeats);

        foreach (LegacyNote note in notes)
        {
            if (previousEnd is { } end && note.Onset - end >= gap && words.Count > 0)
            {
                phrases.Add(new Phrase { Id = new PhraseId(TakeId()), Words = words.ToImmutable() });
                words.Clear();
            }

            string text = note.Text.TrimEnd(TrailingPunctuation.ToCharArray());
            if (text.Length == 0)
                text = note.Text;
            var syllable = new Syllable
            {
                Id = new SyllableId(TakeId()),
                Text = text,
                Onset = note.Onset,
                Duration = note.Duration,
                SoundOverride = note.Stressed ? new SyllableSoundOverride { Stress = 1 } : null
            };
            words.Add(new Word { Id = new WordId(TakeId()), Punctuation = note.Text[text.Length..], Syllables = [syllable] });

            if (!IsDefaultColour(note.Colour))
            {
                if (!rhymeGroups.TryGetValue(note.Colour, out var group))
                {
                    group = (new RhymeGroupId(TakeId()), ImmutableArray.CreateBuilder<RhymeMember>());
                    rhymeGroups[note.Colour] = group;
                }
                group.Members.Add(new RhymeMember(syllable.Id));
            }

            previousEnd = previousEnd is { } prev ? Tick.Max(prev, note.Onset + note.Duration) : note.Onset + note.Duration;
        }

        if (words.Count > 0)
            phrases.Add(new Phrase { Id = new PhraseId(TakeId()), Words = words.ToImmutable() });

        // A grid covering the verse plus two spare bars, and one section spanning the bars the verse uses.
        int lastBeat = (int)Math.Ceiling((previousEnd ?? Tick.Zero).Beats);
        int verseBars = Math.Max(1, (lastBeat + 3) / 4);
        TempoMap tempoMap = TempoMap.Constant(options.Bpm, (verseBars + 2) * 4 + 1);
        var section = new Section { Id = new SectionId(TakeId()), Name = "Verse", Start = Tick.Zero, End = Tick.FromBeats(verseBars * 4) };

        var groups = rhymeGroups.Select(pair => new RhymeGroup { Id = pair.Value.Id, Name = pair.Key, Members = pair.Value.Members.ToImmutable() }).ToImmutableArray();
        var rhymeStyles = rhymeGroups.Select(pair => new RhymeStyle { Group = pair.Value.Id, Colour = pair.Key }).ToImmutableArray();

        return project with
        {
            Meta = project.Meta with { NextId = nextId },
            Song = project.Song with
            {
                TempoMap = tempoMap,
                Sections = [section],
                Lyrics = new Lyrics { Phrases = phrases.ToImmutable() },
                Rhymes = groups
            },
            Visualisation = project.Visualisation with
            {
                Look = project.Visualisation.Look with
                {
                    Typography = project.Visualisation.Look.Typography with { RhymeStyles = rhymeStyles }
                }
            }
        };
    }

    private sealed record LegacyNote(string Text, Tick Onset, Tick Duration, bool Stressed, string Colour);

    private static List<LegacyNote> ReadNotes(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("notes", out JsonElement notesElement) || notesElement.ValueKind != JsonValueKind.Array)
            throw new FormatException("The JSON must contain a 'notes' array.");

        var notes = new List<LegacyNote>();
        foreach (JsonElement noteElement in notesElement.EnumerateArray())
        {
            if (noteElement.ValueKind != JsonValueKind.Array)
                continue;

            JsonElement[] values = [.. noteElement.EnumerateArray()];
            string text = ReadString(values, 0).Trim();
            if (text.Length == 0)
                continue;

            notes.Add(new LegacyNote(
                text,
                FractionToTick(ReadDouble(values, 1), ReadDouble(values, 2)),
                FractionToTick(ReadDouble(values, 3), ReadDouble(values, 4)),
                ReadBool(values, 5),
                ReadString(values, 6)));
        }

        return notes;
    }

    private static Tick FractionToTick(double numerator, double denominator) =>
        denominator == 0 ? Tick.Zero : Tick.FromBeats(numerator / denominator);

    private static string ReadString(JsonElement[] values, int index)
    {
        if (index >= values.Length)
            return string.Empty;

        JsonElement value = values[index];
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
    }

    private static double ReadDouble(JsonElement[] values, int index)
    {
        if (index >= values.Length)
            return 0;

        JsonElement value = values[index];
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String => double.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture, out double parsed) ? parsed : 0,
            _ => 0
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
            JsonValueKind.String => bool.TryParse(value.GetString(), out bool parsed) && parsed,
            _ => false
        };
    }

    private static bool IsDefaultColour(string colour) =>
        string.IsNullOrWhiteSpace(colour)
        || colour.Equals("white", StringComparison.OrdinalIgnoreCase)
        || colour.Equals("#F7F8F9", StringComparison.OrdinalIgnoreCase);
}
