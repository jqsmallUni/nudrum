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
}
