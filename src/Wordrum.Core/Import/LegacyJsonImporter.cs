using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Import;

public sealed record LegacyImportOptions
{
    /// <summary>The project name. Null uses the file's <c>name</c>, or "Imported verse".</summary>
    public string? Name { get; init; }

    /// <summary>The tempo for files with no <c>timing</c>; their first beat is put at 0 s.</summary>
    public double Bpm { get; init; } = 90;

    /// <summary>A rest at least this long (in beats) starts a new phrase, for files with no <c>syllables</c> lines.</summary>
    public double PhraseGapBeats { get; init; } = 1;

    /// <summary>
    /// The lyrics text file the Transcriber read (<c>paths[0]</c>). The verse file only stores syllables, so this is
    /// where word boundaries come from; without it every syllable is its own word.
    /// </summary>
    public string? LyricsText { get; init; }
}

/// <summary>What a verse file says about itself, read before importing it.</summary>
/// <param name="LyricsPath"><c>paths[0]</c>: the lyrics text file, as saved (it may have moved since).</param>
/// <param name="AudioPath"><c>paths[1]</c>: the song's audio, as saved.</param>
public sealed record LegacyVerseInfo(string? Name, string? LyricsPath, string? AudioPath);

/// <summary>
/// Opens verse files saved by the Transcriber (the Python tool that came before Wordrum) as projects, so existing
/// transcriptions can drive the display before Wordrum's own Lyrics and Syllables stages exist. Temporary
/// (Docs/PLAN.md §10). The format:
/// <list type="bullet">
/// <item><c>name</c>; <c>paths</c>: [lyrics .txt, audio].</item>
/// <item><c>timing</c>: [first beat in seconds, final beat in seconds, beats between them]: the beat grid.</item>
/// <item><c>notes</c>: one per syllable or rest (empty text), positioned in beats from the first beat:
/// <c>[text, startN, startD, lengthN, lengthD, stressed, colour, slide|muted, [flags]]</c>, or in the oldest files
/// <c>[text, start, length, stressed, colour]</c>. A note's colour marks its rhyme.</item>
/// <item><c>groupings</c>: <c>[name, firstNote, lastNote, colour]</c>, a multi-syllable rhyme spanning those notes
/// (indexes into <c>notes</c>, rests included). Groupings with the same name rhyme with each other.</item>
/// <item><c>syllables</c>: the lyric lines, one entry per sung note in order (empty entries mark linked lines).</item>
/// </list>
/// Slide, muted and ad-lib are dropped for now.
/// </summary>
public static class LegacyJsonImporter
{
    private const string TrailingPunctuation = ",.!?;:";

    /// <summary>The colours the Transcriber used for "no rhyme" over the years.</summary>
    private static readonly string[] PlainColours = ["white", "#F7F8F9", "#F5EDE1", "#F6F4F1"];

    public static LegacyVerseInfo ReadInfo(string json)
    {
        using JsonDocument doc = Parse(json);
        JsonElement root = doc.RootElement;
        string? name = root.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        string? lyrics = null, audio = null;
        if (root.TryGetProperty("paths", out JsonElement paths) && paths.ValueKind == JsonValueKind.Array)
        {
            JsonElement[] items = [.. paths.EnumerateArray()];
            lyrics = items.Length > 0 && items[0].ValueKind == JsonValueKind.String ? items[0].GetString() : null;
            audio = items.Length > 1 && items[1].ValueKind == JsonValueKind.String ? items[1].GetString() : null;
        }
        return new LegacyVerseInfo(name, lyrics, audio);
    }

    /// <summary>
    /// A new project holding the verse: its beat grid from <c>timing</c>, one section covering the verse, the lyrics
    /// and rhymes. <see cref="Song.Audio"/> is set to <c>paths[1]</c> as saved; the caller resolves where it is now.
    /// </summary>
    public static Project Import(string json, LegacyImportOptions? options = null)
    {
        options ??= new LegacyImportOptions();
        using JsonDocument doc = Parse(json);
        JsonElement root = doc.RootElement;
        LegacyVerseInfo info = ReadInfo(json);

        List<LegacyNote> notes = ReadNotes(root);
        List<LegacyNote> sung = [.. notes.Where(note => note.Text.Length > 0).OrderBy(note => note.Onset)];

        Project project = Project.CreateNew(options.Name ?? info.Name ?? "Imported verse");
        int nextId = project.Meta.NextId;
        int TakeId() => nextId++;

        // ---------- Beat grid ----------
        double lastBeat = notes.Count == 0 ? 0 : notes.Max(note => (note.Onset + note.Duration).Beats);
        BeatSection grid = ReadTiming(root, options, lastBeat);
        // Slide is stored as a fraction of a beat, so it follows the tempo.
        Tick SlideOf(LegacyNote note) => Tick.FromBeats(note.SlideMs / 1000 / grid.BeatSeconds);
        ImmutableArray<RhythmNote> rhythm = [.. notes.Where(n => n.Duration > Tick.Zero).OrderBy(n => n.Onset)
            .Select(n => n.Text.Length > 0 ? new RhythmNote(n.Onset, n.Duration, Slide: SlideOf(n)) : new RhythmNote(n.Onset, n.Duration, IsRest: true))];
        var tempoMap = new TempoMap { Sections = [grid] };

        // ---------- Phrases and words ----------
        // Lines come from the file's syllable lines; failing that, from the lyrics text's lines; failing that, from rests.
        List<int>? fileLines = ReadLineStarts(root, sung.Count);
        List<WordSpan> wordSpans = WordSpans(sung, options.LyricsText, fileLines ?? []);
        List<int> lineStarts = fileLines ?? TextLineStarts(wordSpans) ?? GapLineStarts(sung, Tick.FromBeats(options.PhraseGapBeats));

        var syllableIds = new SyllableId[sung.Count];
        var phrases = ImmutableArray.CreateBuilder<Phrase>();
        var words = ImmutableArray.CreateBuilder<Word>();
        int line = 0;
        foreach ((int start, int count, int _) in wordSpans)
        {
            if (line + 1 < lineStarts.Count && start >= lineStarts[line + 1] && words.Count > 0)
            {
                phrases.Add(new Phrase { Id = new PhraseId(TakeId()), Words = words.ToImmutable() });
                words.Clear();
            }
            while (line + 1 < lineStarts.Count && start >= lineStarts[line + 1])
                line++;

            var syllables = ImmutableArray.CreateBuilder<Syllable>(count);
            string punctuation = "";
            for (int i = start; i < start + count; i++)
            {
                LegacyNote note = sung[i];
                string text = note.Text;
                if (i == start + count - 1)
                {
                    string trimmed = text.TrimEnd(TrailingPunctuation.ToCharArray());
                    if (trimmed.Length > 0)
                    {
                        punctuation = text[trimmed.Length..];
                        text = trimmed;
                    }
                }
                syllableIds[i] = new SyllableId(TakeId());
                syllables.Add(new Syllable
                {
                    Id = syllableIds[i],
                    Text = text,
                    Onset = note.Onset,
                    Duration = note.Duration,
                    Slide = SlideOf(note),
                    SoundOverride = note.Stressed ? new SyllableSoundOverride { Stress = 1 } : null
                });
            }
            words.Add(new Word { Id = new WordId(TakeId()), Punctuation = punctuation, Syllables = syllables.MoveToImmutable() });
        }
        if (words.Count > 0)
            phrases.Add(new Phrase { Id = new PhraseId(TakeId()), Words = words.ToImmutable() });

        // ---------- Rhymes: note colours first, then groupings by name ----------
        var sungIndexOfNote = new Dictionary<int, int>();
        for (int i = 0; i < sung.Count; i++)
            sungIndexOfNote[sung[i].Index] = i;

        string? dominant = DominantPlainColour(sung);
        var groups = new List<(string Key, string Name, string Colour, List<SyllableId> Members)>();
        (string Key, string Name, string Colour, List<SyllableId> Members) GroupFor(string key, string name, string colour)
        {
            int found = groups.FindIndex(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase));
            if (found >= 0)
                return groups[found];
            var group = (key, name, colour, new List<SyllableId>());
            groups.Add(group);
            return group;
        }

        for (int i = 0; i < sung.Count; i++)
        {
            string colour = sung[i].Colour;
            if (!IsPlain(colour, dominant))
                GroupFor("colour:" + colour, colour, colour).Members.Add(syllableIds[i]);
        }

        foreach ((string name, int from, int to, string colour) in ReadGroupings(root))
        {
            var group = GroupFor("grouping:" + name, name, colour);
            for (int index = Math.Min(from, to); index <= Math.Max(from, to); index++)
            {
                if (sungIndexOfNote.TryGetValue(index, out int s) && !group.Members.Contains(syllableIds[s]))
                    group.Members.Add(syllableIds[s]);
            }
        }

        var rhymeGroups = ImmutableArray.CreateBuilder<RhymeGroup>();
        var rhymeStyles = ImmutableArray.CreateBuilder<RhymeStyle>();
        foreach ((_, string name, string colour, List<SyllableId> members) in groups)
        {
            if (members.Count == 0)
                continue;
            var id = new RhymeGroupId(TakeId());
            rhymeGroups.Add(new RhymeGroup { Id = id, Name = name, Members = [.. members.Select(m => new RhymeMember(m))] });
            rhymeStyles.Add(new RhymeStyle { Group = id, Colour = colour });
        }

        var section = new Section
        {
            Id = new SectionId(TakeId()),
            Name = info.Name ?? "Verse",
            Start = Tick.Zero,
            End = Tick.FromBeats(grid.Beats)
        };

        return project with
        {
            Meta = project.Meta with { NextId = nextId },
            Song = project.Song with
            {
                Audio = string.IsNullOrWhiteSpace(info.AudioPath) ? null : new AudioSource { Path = info.AudioPath },
                TempoMap = tempoMap,
                Sections = [section],
                Lyrics = new Lyrics { Phrases = phrases.ToImmutable() },
                Rhymes = rhymeGroups.ToImmutable(),
                Rhythm = rhythm
            },
            Visualisation = project.Visualisation with
            {
                Look = project.Visualisation.Look with
                {
                    Typography = project.Visualisation.Look.Typography with { RhymeStyles = rhymeStyles.ToImmutable() }
                }
            }
        };
    }

    // ---------- Reading ----------

    /// <param name="SlideMs">The Transcriber's timing nudge, in milliseconds.</param>
    private sealed record LegacyNote(int Index, string Text, Tick Onset, Tick Duration, bool Stressed, string Colour, double SlideMs = 0);

    private static JsonDocument Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"It isn't valid JSON: {e.Message}", e);
        }
    }

    private static List<LegacyNote> ReadNotes(JsonElement root)
    {
        if (!root.TryGetProperty("notes", out JsonElement notesElement) || notesElement.ValueKind != JsonValueKind.Array)
            throw new FormatException("The JSON must contain a 'notes' array.");

        var notes = new List<LegacyNote>();
        int index = -1;
        foreach (JsonElement noteElement in notesElement.EnumerateArray())
        {
            index++;
            if (noteElement.ValueKind != JsonValueKind.Array)
                continue;

            JsonElement[] values = [.. noteElement.EnumerateArray()];
            string text = ReadString(values, 0).Trim();

            // The oldest files: [text, start, length, stressed, colour], in beats.
            bool oldest = values.Length >= 4 && values[3].ValueKind is JsonValueKind.True or JsonValueKind.False;
            LegacyNote note = oldest
                ? new LegacyNote(index, text, Tick.FromBeats(ReadDouble(values, 1)), Tick.FromBeats(ReadDouble(values, 2)), ReadBool(values, 3), ReadString(values, 4))
                : new LegacyNote(index, text, Fraction(values, 1), Fraction(values, 3), ReadBool(values, 5), ReadString(values, 6),
                    values.Length > 7 && values[7].ValueKind == JsonValueKind.Number ? values[7].GetDouble() : 0);
            notes.Add(note);
        }

        return notes;
    }

    /// <summary>[first beat s, final beat s, beats between] → one section; 4/4 since the files don't say.</summary>
    private static BeatSection ReadTiming(JsonElement root, LegacyImportOptions options, double lastBeat)
    {
        if (root.TryGetProperty("timing", out JsonElement timing) && timing.ValueKind == JsonValueKind.Array)
        {
            JsonElement[] values = [.. timing.EnumerateArray()];
            double first = ReadDouble(values, 0), final = ReadDouble(values, 1), beats = ReadDouble(values, 2);
            double beatSeconds = beats > 0 ? (final - first) / beats : 0;
            if (beatSeconds > 0 && 60 / beatSeconds is >= TempoMap.MinimumBpm and <= TempoMap.MaximumBpm)
            {
                int bars = Math.Max(1, (int)Math.Ceiling(Math.Max(beats, lastBeat) / 4 - 1e-9));
                return new BeatSection(first, beatSeconds, 4, 4, bars);
            }
        }

        int fallbackBars = Math.Max(1, (int)Math.Ceiling(lastBeat / 4 - 1e-9));
        return BeatSection.FromBpm(0, options.Bpm, 4, 4, fallbackBars);
    }

    /// <summary>Where each lyric line starts, as indexes into the sung notes; null when the lines don't match the notes.</summary>
    private static List<int>? ReadLineStarts(JsonElement root, int sungCount)
    {
        if (!root.TryGetProperty("syllables", out JsonElement lines) || lines.ValueKind != JsonValueKind.Array)
            return null;

        var starts = new List<int>();
        int total = 0;
        foreach (JsonElement line in lines.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Array)
                continue;
            int count = line.EnumerateArray().Count(s => s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()));
            if (count == 0)
                continue;
            starts.Add(total);
            total += count;
        }
        return total == sungCount && starts.Count > 0 ? starts : null;
    }

    private static List<int> GapLineStarts(List<LegacyNote> sung, Tick gap)
    {
        var starts = new List<int> { 0 };
        Tick end = sung.Count > 0 ? sung[0].Onset : Tick.Zero;
        for (int i = 0; i < sung.Count; i++)
        {
            if (i > 0 && sung[i].Onset - end >= gap)
                starts.Add(i);
            end = Tick.Max(end, sung[i].Onset + sung[i].Duration);
        }
        return starts;
    }

    private static IEnumerable<(string Name, int From, int To, string Colour)> ReadGroupings(JsonElement root)
    {
        if (!root.TryGetProperty("groupings", out JsonElement groupings) || groupings.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (JsonElement grouping in groupings.EnumerateArray())
        {
            if (grouping.ValueKind != JsonValueKind.Array)
                continue;
            JsonElement[] values = [.. grouping.EnumerateArray()];
            if (values.Length < 4)
                continue;
            yield return (ReadString(values, 0), (int)ReadDouble(values, 1), (int)ReadDouble(values, 2), ReadString(values, 3));
        }
    }

    // ---------- Words ----------

    /// <summary>A word: <see cref="Count"/> sung syllables from <see cref="Start"/>, and the lyrics line it matched (-1 when unmatched).</summary>
    private readonly record struct WordSpan(int Start, int Count, int TextLine);

    /// <summary>
    /// Groups the sung syllables into words by matching them against the lyrics text: syllables join until their
    /// letters spell the next word. The text often holds the whole song, so matching first looks for where the verse
    /// starts, and after a mismatch (edited syllables, ad-libs missing from the text) it looks ahead for the next
    /// place two words in a row match. Unmatched syllables stand alone. Words never cross a known line start.
    /// </summary>
    private static List<WordSpan> WordSpans(List<LegacyNote> sung, string? lyricsText, List<int> lineStarts)
    {
        const int ResyncWindow = 16;
        var spans = new List<WordSpan>();
        string[] syllables = [.. sung.Select(note => Letters(note.Text))];
        var words = new List<(string Letters, int Line)>();
        if (lyricsText is not null)
        {
            string[] lines = lyricsText.Split('\n');
            for (int l = 0; l < lines.Length; l++)
            {
                foreach (string word in lines[l].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Letters(word) is { Length: > 0 } letters)
                        words.Add((letters, l));
                }
            }
        }
        var lineStartSet = new HashSet<int>(lineStarts);

        // The syllable after the last one spelling words[w] from syllable i, or -1.
        int Spell(int i, int w)
        {
            if (i >= syllables.Length || w >= words.Count || syllables[i].Length == 0)
                return -1;
            string target = words[w].Letters;
            var spelled = new StringBuilder();
            int j = i;
            while (j < syllables.Length && spelled.Length < target.Length && (j == i || !lineStartSet.Contains(j)))
                spelled.Append(syllables[j++]);
            return spelled.ToString() == target ? j : -1;
        }

        // True when `need` words in a row match from (i, w), or the rest of the text does.
        bool Matches(int i, int w, int need)
        {
            for (int k = 0; k < need && w + k < words.Count; k++)
            {
                i = Spell(i, w + k);
                if (i < 0)
                    return false;
            }
            return true;
        }

        int s = 0, t = 0;
        bool started = false;
        while (s < syllables.Length)
        {
            if (t < words.Count && syllables[s].Length > 0)
            {
                int end = Spell(s, t);
                if (end > 0 && (started || Matches(s, t, 3)))
                {
                    spans.Add(new WordSpan(s, end - s, words[t].Line));
                    s = end;
                    t++;
                    started = true;
                    continue;
                }

                int limit = started ? Math.Min(words.Count, t + ResyncWindow) : words.Count;
                int found = -1;
                for (int w = t + 1; w < limit; w++)
                {
                    if (Matches(s, w, started ? 2 : 3))
                    {
                        found = w;
                        break;
                    }
                }
                if (found >= 0)
                {
                    t = found;
                    continue;
                }
            }

            spans.Add(new WordSpan(s, 1, -1));
            s++;
        }
        return spans;
    }

    /// <summary>Line starts from the lyrics text's lines, when enough of the words matched it; otherwise null.</summary>
    private static List<int>? TextLineStarts(List<WordSpan> spans)
    {
        int matched = spans.Count(span => span.TextLine >= 0);
        if (spans.Count == 0 || matched < spans.Count / 2)
            return null;
        var starts = new List<int> { 0 };
        int line = -1;
        foreach (WordSpan span in spans)
        {
            if (span.TextLine < 0)
                continue;
            if (line >= 0 && span.TextLine != line && span.Start > starts[^1])
                starts.Add(span.Start);
            line = span.TextLine;
        }
        return starts;
    }

    /// <summary>Lower-case letters and digits only, so "goin'" matches "go" + "in'".</summary>
    private static string Letters(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }

    // ---------- Colours ----------

    /// <summary>
    /// Some files mark "no rhyme" with a plain colour of their own (e.g. a dark grey). That is the most common colour
    /// when it covers at least 40 % of the syllables and is nearly grey.
    /// </summary>
    private static string? DominantPlainColour(List<LegacyNote> sung)
    {
        if (sung.Count == 0)
            return null;
        var top = sung.GroupBy(note => note.Colour, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).First();
        return top.Count() >= sung.Count * 0.4 && TryParseRgb(top.Key, out var rgb) && IsNearlyGrey(rgb) ? top.Key : null;
    }

    private static bool IsPlain(string colour, string? dominant)
    {
        if (string.IsNullOrWhiteSpace(colour) || PlainColours.Contains(colour, StringComparer.OrdinalIgnoreCase))
            return true;
        if (dominant is not null && string.Equals(colour, dominant, StringComparison.OrdinalIgnoreCase))
            return true;
        return TryParseRgb(colour, out var rgb) && rgb.R >= 0xE0 && rgb.G >= 0xE0 && rgb.B >= 0xE0;
    }

    private static bool TryParseRgb(string colour, out (int R, int G, int B) rgb)
    {
        rgb = default;
        string hex = colour.Trim().TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..];
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value))
            return false;
        rgb = ((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
        return true;
    }

    // Judged by chroma (how far apart the channels are), not HSV saturation, which calls near-black colours such as
    // #080c11 saturated when they look black.
    private static bool IsNearlyGrey((int R, int G, int B) rgb)
    {
        int max = Math.Max(rgb.R, Math.Max(rgb.G, rgb.B)), min = Math.Min(rgb.R, Math.Min(rgb.G, rgb.B));
        return max - min < 0x30 || max < 0x30;
    }

    // ---------- Values ----------

    private static Tick Fraction(JsonElement[] values, int index)
    {
        double numerator = ReadDouble(values, index), denominator = ReadDouble(values, index + 1);
        if (denominator == 0)
            return Tick.Zero;
        return numerator == Math.Floor(numerator) && denominator == Math.Floor(denominator)
            ? Tick.FromBeats((long)numerator, (long)denominator)
            : Tick.FromBeats(numerator / denominator);
    }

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
            JsonValueKind.String => double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out double parsed) ? parsed : 0,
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
}
