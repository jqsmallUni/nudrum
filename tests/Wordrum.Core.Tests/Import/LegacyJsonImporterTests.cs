using Wordrum.Core.Import;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Import;

public class LegacyJsonImporterTests
{
    // Two phrases separated by a two-beat rest. "block," and "clock" share a rhyme colour.
    private const string Json = """
        {
          "notes": [
            ["Back",   0, 1, 1, 2, true,  "white"],
            ["on",     1, 2, 1, 2, false, "white"],
            ["the",    1, 1, 1, 4, false, "white"],
            ["block,", 3, 2, 1, 1, true,  "#FF0000", 0.5],
            ["round",  9, 2, 1, 2, false, "white", false, ["muted"]],
            ["the",    5, 1, 1, 4, false, "white"],
            ["clock",  11, 2, 1, 1, true, "#ff0000"]
          ]
        }
        """;

    [Fact]
    public void Imports_timing_words_and_phrases()
    {
        Project project = LegacyJsonImporter.Import(Json, new LegacyImportOptions { Name = "Test", Bpm = 120 });

        Lyrics lyrics = project.Song.Lyrics;
        Assert.Equal(2, lyrics.Phrases.Length);
        Assert.Equal(["Back", "on", "the", "block"], lyrics.Phrases[0].Words.Select(w => w.Text));
        Assert.Equal(["round", "the", "clock"], lyrics.Phrases[1].Words.Select(w => w.Text));

        Syllable block = lyrics.Phrases[0].Words[3].Syllables[0];
        Assert.Equal(new Tick(1440), block.Onset);
        Assert.Equal(new Tick(960), block.Duration);
        Assert.Equal(1, block.SoundOverride?.Stress);
        Assert.Equal(",", lyrics.Phrases[0].Words[3].Punctuation);
        Assert.Null(lyrics.Phrases[0].Words[1].Syllables[0].SoundOverride);
    }

    [Fact]
    public void Colours_become_rhyme_groups_with_matching_styles()
    {
        Project project = LegacyJsonImporter.Import(Json);

        RhymeGroup group = Assert.Single(project.Song.Rhymes);
        Assert.Equal(2, group.Members.Length);
        RhymeStyle style = Assert.Single(project.Visualisation.Look.Typography.RhymeStyles);
        Assert.Equal(group.Id, style.Group);
        Assert.Equal("#FF0000", style.Colour);
    }

    [Fact]
    public void Ids_are_unique_and_the_counter_moves_past_them()
    {
        Project project = LegacyJsonImporter.Import(Json);

        var ids = project.Song.Lyrics.Phrases.Select(p => p.Id.Value)
            .Concat(project.Song.Lyrics.AllWords().Select(w => w.Id.Value))
            .Concat(project.Song.Lyrics.AllSyllables().Select(s => s.Id.Value))
            .Concat(project.Song.Rhymes.Select(r => r.Id.Value))
            .Concat(project.Song.Sections.Select(s => s.Id.Value))
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.True(project.Meta.NextId > ids.Max());
    }

    [Fact]
    public void Builds_a_beat_grid_and_section_covering_the_verse()
    {
        Project project = LegacyJsonImporter.Import(Json, new LegacyImportOptions { Bpm = 120 });

        Section section = Assert.Single(project.Song.Sections);
        Assert.Equal(Tick.FromBeats(8), section.End); // last note ends at beat 6.5, so two bars
        Assert.Equal(2.0, project.Song.TempoMap.SecondsAtBeat(4), 1e-9);
        Assert.Null(project.Song.TempoMap.FindProblem());
    }

    [Fact]
    public void Rejects_json_without_notes()
    {
        Assert.Throws<FormatException>(() => LegacyJsonImporter.Import("{}"));
    }
    // ---------- The full Transcriber format ----------

    // First beat at 10 s, 8 beats to 14 s (120 BPM). Note 2 is a rest; grouping "1a" spans notes 3–4.
    private const string ProjectJson = """
        {
          "name": "Song",
          "paths": ["C:/x/song.txt", "C:/x/song.mp3"],
          "timing": [10.0, 14.0, 8],
          "syllables": [["Mys", "tiques", "ga", "lore,"], ["more"]],
          "notes": [
            ["Mys",     0, 1, 1, 2, false, "white", 0, []],
            ["tiques",  1, 2, 1, 2, true,  "#23292E", 0, []],
            ["",        1, 1, 1, 1, false, "white", 0, []],
            ["ga",      2, 1, 1, 2, false, "#23292E", 0, []],
            ["lore,",   5, 2, 1, 2, true,  "#831818", 0, ["adlib"]],
            ["more",    4, 1, 1, 1, true,  "#831818", -12, []]
          ],
          "groupings": [["1a", 3, 4, "#008080"]]
        }
        """;

    [Fact]
    public void Timing_gives_the_beat_grid()
    {
        Project project = LegacyJsonImporter.Import(ProjectJson);

        BeatSection section = Assert.Single(project.Song.TempoMap.Sections);
        Assert.Equal(10.0, section.DownbeatSeconds, 9);
        Assert.Equal(120, section.Bpm, 6);
        Assert.Equal(2, section.Bars);
        Assert.Equal(Tick.FromBeats(8), project.Song.Sections[0].End);
        Assert.Equal(12.0, project.Song.TempoMap.SecondsAt(project.Song.Lyrics.AllSyllables().Last().Onset), 9);
    }

    [Fact]
    public void Name_and_audio_path_come_from_the_file()
    {
        Project project = LegacyJsonImporter.Import(ProjectJson);

        Assert.Equal("Song", project.Meta.Name);
        Assert.Equal("C:/x/song.mp3", project.Song.Audio?.Path);
        Assert.Equal(new LegacyVerseInfo("Song", "C:/x/song.txt", "C:/x/song.mp3"), LegacyJsonImporter.ReadInfo(ProjectJson));
    }

    [Fact]
    public void Lines_come_from_the_syllables_and_words_from_the_lyrics_text()
    {
        Project project = LegacyJsonImporter.Import(ProjectJson, new LegacyImportOptions { LyricsText = "Mystiques galore,\nmore" });

        Lyrics lyrics = project.Song.Lyrics;
        Assert.Equal(["Mystiques", "galore"], lyrics.Phrases[0].Words.Select(w => w.Text));
        Assert.Equal(",", lyrics.Phrases[0].Words[1].Punctuation);
        Assert.Equal(["more"], lyrics.Phrases[1].Words.Select(w => w.Text));
    }

    [Fact]
    public void Without_lyrics_text_each_syllable_is_a_word()
    {
        Project project = LegacyJsonImporter.Import(ProjectJson);

        Assert.Equal(["Mys", "tiques", "ga", "lore"], project.Song.Lyrics.Phrases[0].Words.Select(w => w.Text));
    }

    [Fact]
    public void Word_matching_finds_a_verse_that_starts_part_way_through_the_text()
    {
        string text = "First verse words here\nand a second line\n\nMystiques galore,\nmore";
        Project project = LegacyJsonImporter.Import(ProjectJson, new LegacyImportOptions { LyricsText = text });

        Assert.Equal(["Mystiques", "galore"], project.Song.Lyrics.Phrases[0].Words.Select(w => w.Text));
    }

    [Fact]
    public void A_dominant_grey_means_no_rhyme_and_groupings_become_groups()
    {
        // "#23292E" marks two of five syllables and is grey, so it is this file's plain colour.
        string json = ProjectJson.Replace("\"white\", 0, []],\n            [\"tiques\"", "\"#23292E\", 0, []],\n            [\"tiques\"");
        Project project = LegacyJsonImporter.Import(json);

        Assert.Equal(["#831818", "1a"], project.Song.Rhymes.Select(g => g.Name));
        Assert.Equal(2, project.Song.Rhymes[1].Members.Length); // "ga" and "lore", skipping no rest in 3–4
        Assert.Equal(["#831818", "#008080"], project.Visualisation.Look.Typography.RhymeStyles.Select(s => s.Colour));
    }

    [Fact]
    public void A_dominant_near_black_means_no_rhyme()
    {
        // "#080c11" looks black (HSV would call it saturated); on three of five syllables it is the plain colour.
        string json = ProjectJson.Replace("#23292E", "#080c11").Replace(@"[""Mys"",     0, 1, 1, 2, false, ""white""", @"[""Mys"",     0, 1, 1, 2, false, ""#080c11""");
        Project project = LegacyJsonImporter.Import(json);

        Assert.Equal(["#831818", "1a"], project.Song.Rhymes.Select(g => g.Name));
    }

    [Fact]
    public void Reads_the_oldest_note_layout()
    {
        const string json = """{ "notes": [["To", 0.5, 0.25, false, "white"], ["my", 0.75, 0.25, true, "#ff8080"]] }""";
        Project project = LegacyJsonImporter.Import(json);

        Syllable my = project.Song.Lyrics.AllSyllables().Last();
        Assert.Equal(Tick.FromBeats(0.75), my.Onset);
        Assert.Equal(Tick.FromBeats(0.25), my.Duration);
        Assert.Single(project.Song.Rhymes);
    }
}
