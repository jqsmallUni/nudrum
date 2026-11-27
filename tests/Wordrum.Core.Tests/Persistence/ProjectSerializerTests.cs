using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Persistence;

public class ProjectSerializerTests
{
    [Fact]
    public void Round_trip_preserves_everything()
    {
        Project original = SampleProject();

        string json = ProjectSerializer.Serialize(original);
        Project loaded = ProjectSerializer.Deserialize(json);

        // The model uses immutable arrays, which compare by reference, so compare the serialised form.
        Assert.Equal(json, ProjectSerializer.Serialize(loaded));
        Syllable syllable = loaded.Song.Lyrics.AllSyllables().Single();
        Assert.Equal(new Tick(1440), syllable.Onset);
        Assert.Equal("AA", syllable.SoundOverride?.Nucleus);
        Assert.Equal(3, loaded.Visualisation.Layout.WordRows[new WordId(2)].RowChoice);
    }

    [Fact]
    public void Drum_effects_are_saved_per_voice_and_old_files_get_the_defaults()
    {
        Project project = Wordrum.Core.Editing.DrumCommands.AddDefaultKit().Apply(Project.CreateNew("Song"));
        DrumVoiceId kick = project.Song.Drums.Kit[0].Id;
        project = Wordrum.Core.Editing.DrumCommands.SetEffect(kick, e => e with { Kind = DrumEffectKind.Particles, AnchorY = DrumAnchorY.Fixed }).Apply(project);

        string json = ProjectSerializer.Serialize(project);
        DrumEffect loaded = ProjectSerializer.Deserialize(json).Visualisation.Look.DrumDisplay.Effects[kick];
        Assert.Equal((DrumEffectKind.Particles, DrumAnchorY.Fixed), (loaded.Kind, loaded.AnchorY));
        Assert.Contains("\"particles\"", json, StringComparison.OrdinalIgnoreCase);

        JsonObject root = JsonNode.Parse(json)!.AsObject();
        root["project"]!["visualisation"]!["look"]!.AsObject().Remove("drumDisplay");
        DrumDisplay missing = ProjectSerializer.Deserialize(root.ToJsonString()).Visualisation.Look.DrumDisplay;
        Assert.True(missing.Visible);
        Assert.Empty(missing.Effects);
    }

    [Fact]
    public void Json_uses_plain_numbers_for_ids_and_ticks_and_names_for_enums()
    {
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(SampleProject()))!.AsObject();
        JsonNode syllable = root["project"]!["song"]!["lyrics"]!["phrases"]![0]!["words"]![0]!["syllables"]![0]!;

        Assert.Equal(ProjectSerializer.CurrentSchemaVersion, root["schemaVersion"]!.GetValue<int>());
        Assert.Equal(3, syllable["id"]!.GetValue<int>());
        Assert.Equal(1440, syllable["onset"]!.GetValue<long>());
        Assert.Equal("Auto", syllable["source"]!.GetValue<string>());
        Assert.NotNull(root["project"]!["visualisation"]!["layout"]!["wordRows"]!["2"]);
    }

    [Fact]
    public void Rejects_files_from_a_newer_version()
    {
        string json = ProjectSerializer.Serialize(Project.CreateNew("A")).Replace($"\"schemaVersion\": {ProjectSerializer.CurrentSchemaVersion}", "\"schemaVersion\": 99");

        var error = Assert.Throws<ProjectFormatException>(() => ProjectSerializer.Deserialize(json));
        Assert.Contains("newer version", error.Message);
    }

    [Fact]
    public void Schema_1_beat_markers_upgrade_to_beat_sections()
    {
        // Schema 1: one marker per beat from 0.25 s at 120 BPM, with bar 1 on beat 2 (1.25 s), a 3/4 bar from beat 10,
        // and a section from beat 2 to beat 10.
        string markers = string.Join(",", Enumerable.Range(0, 20).Select(i => $$"""{"index": {{i}}, "seconds": {{0.25 + i * 0.5}}, "source": "Auto"}"""));
        string json = $$"""
            {
              "schemaVersion": 1,
              "project": {
                "meta": { "name": "Old", "nextId": 5 },
                "song": {
                  "tempoMap": {
                    "beatMarkers": [{{markers}}],
                    "meters": [{"atBeat": 2, "numerator": 4, "denominator": 4}, {"atBeat": 10, "numerator": 3, "denominator": 4}]
                  },
                  "sections": [{"id": 1, "name": "Verse", "start": 1920, "end": 9600}]
                }
              }
            }
            """;

        Project project = ProjectSerializer.Deserialize(json);

        // Two sections: 2 bars of 4/4 from 1.25 s, then 3/4 from 5.25 s (64 bars, as there's no audio to measure).
        TempoMap map = project.Song.TempoMap;
        Assert.Equal([(1.25, 4, 2), (5.25, 3, 64)], map.Sections.Select(s => (Math.Round(s.DownbeatSeconds, 6), s.Numerator, s.Bars)));
        Assert.All(map.Sections, s => Assert.Equal(120, s.Bpm, 9));
        Section section = project.Song.Sections.Single();
        Assert.Equal(Tick.Zero, section.Start);              // same audio time (1.25 s), now beat 0
        Assert.Equal(1.25, map.SecondsAt(section.Start), 9);
        Assert.Equal(Tick.FromBeats(8), section.End);
        Assert.Null(map.FindProblem());
    }

    [Fact]
    public void Schema_2_tempo_segments_become_beat_sections_reaching_the_end_of_the_audio()
    {
        // First beat at 0.5 s; 120 BPM, then 60 BPM from beat 8; audio lasts 20 s.
        string json = """
            {
              "schemaVersion": 2,
              "project": {
                "song": {
                  "audio": { "path": "a.wav", "durationSeconds": 20 },
                  "tempoMap": {
                    "firstBeatSeconds": 0.5,
                    "segments": [{"atBeat": 0, "beatSeconds": 0.5}, {"atBeat": 8, "beatSeconds": 1.0}],
                    "meters": [{"atBeat": 0, "numerator": 4, "denominator": 4}]
                  }
                }
              }
            }
            """;

        TempoMap map = ProjectSerializer.Deserialize(json).Song.TempoMap;

        Assert.Equal(2, map.Sections.Length);
        Assert.Equal((0.5, 120.0, 2), (map.Sections[0].DownbeatSeconds, map.Sections[0].Bpm, map.Sections[0].Bars));
        Assert.Equal((4.5, 60.0), (map.Sections[1].DownbeatSeconds, map.Sections[1].Bpm));
        Assert.Equal(4, map.Sections[1].Bars); // 15.5 s left at 4 s a bar
        Assert.Null(map.FindProblem());
    }

    [Fact]
    public void Schema_1_without_a_grid_upgrades_to_an_empty_grid()
    {
        Project project = ProjectSerializer.Deserialize("""{"schemaVersion": 1, "project": {"song": {"tempoMap": {"beatMarkers": [], "meters": []}}}}""");

        Assert.False(project.Song.TempoMap.HasGrid);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\": \"one\"}")]
    [InlineData("{\"schemaVersion\": 1, \"project\": {\"song\": 5}}")]
    public void Damaged_files_raise_a_format_error(string json)
    {
        Assert.Throws<ProjectFormatException>(() => ProjectSerializer.Deserialize(json));
    }

    private static Project SampleProject()
    {
        var syllable = new Syllable
        {
            Id = new SyllableId(3),
            Text = "block",
            Onset = new Tick(1440),
            Duration = new Tick(960),
            Source = Source.Auto,
            SoundOverride = new SyllableSoundOverride { Onset = ["B", "L"], Nucleus = "AA", Coda = ["K"], Stress = 1 }
        };

        Project project = Project.CreateNew("Sample");
        return project with
        {
            Meta = project.Meta with { NextId = 10 },
            Song = new Song
            {
                TempoMap = TempoMap.Constant(90, downbeatSeconds: 0.25, bars: 4),
                Sections = [new Section { Id = new SectionId(4), Name = "Verse", End = Tick.FromBeats(8), DisplayBreak = DisplayBreak.Clear }],
                Lyrics = new Lyrics { Phrases = [new Phrase { Id = new PhraseId(1), Words = [new Word { Id = new WordId(2), Punctuation = ",", Syllables = [syllable] }] }] },
                Rhymes = [new RhymeGroup { Id = new RhymeGroupId(5), Name = "ock", Members = [new RhymeMember(syllable.Id, Source.Auto)] }],
                Drums = new Drums
                {
                    Kit = [new DrumVoice { Id = new DrumVoiceId(6), Name = "Kick", Kind = DrumKind.Kick }],
                    Hits = [new DrumHit { Id = new DrumHitId(7), VoiceId = new DrumVoiceId(6), At = Tick.Zero, DetectedSeconds = 0.01 }]
                }
            },
            Visualisation = new Visualisation
            {
                Layout = new VisualLayout
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(new WordId(2), new WordRow { RowChoice = 3 })
                },
                Look = new VisualLook
                {
                    Typography = new Typography { RhymeStyles = [new RhymeStyle { Group = new RhymeGroupId(5), Colour = "#FF0000" }] }
                }
            }
        };
    }

    [Fact]
    public void Schema_3_lead_in_and_duration_span_becomes_lead_in()
    {
        string json = ProjectSerializer.Serialize(Project.CreateNew("A") with
        {
            Visualisation = new Visualisation { Look = new VisualLook { LyricDisplay = new LyricDisplay { TransitionSpan = TransitionSpan.Duration } } }
        });
        json = json.Replace($"\"schemaVersion\": {ProjectSerializer.CurrentSchemaVersion}", "\"schemaVersion\": 3")
                   .Replace("\"transitionSpan\": \"Duration\"", "\"transitionSpan\": \"LeadInAndDuration\"");
        Assert.Contains("LeadInAndDuration", json);

        Project project = ProjectSerializer.Deserialize(json);

        Assert.Equal(TransitionSpan.LeadIn, project.Visualisation.Look.LyricDisplay.TransitionSpan);
    }

    [Fact]
    public void Schema_4_ruler_becomes_the_standard_placement_regime()
    {
        // A schema 4 project: a ruler 6 beats wide with a 4-beat loop (keyed later, which is dropped), the active row
        // half way down, loop mode for the song, one word with only its own row mode and one with a pin.
        string current = ProjectSerializer.Serialize(Project.CreateNew("A") with
        {
            Visualisation = new Visualisation
            {
                Layout = new VisualLayout
                {
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty
                        .Add(new WordId(2), new WordRow { RowChoice = 0 })
                        .Add(new WordId(3), new WordRow { RowChoice = 1 })
                }
            }
        });
        JsonObject root = JsonNode.Parse(current)!.AsObject();
        root["schemaVersion"] = 4;
        JsonObject layout = root["project"]!["visualisation"]!["layout"]!.AsObject();
        layout.Remove("placement");
        layout["ruler"] = JsonNode.Parse("""
            {
              "screenWidth": { "keys": [ { "at": 0, "value": 6 }, { "at": 9600, "value": 10 } ] },
              "loopWidth": { "keys": [ { "at": 0, "value": 4 } ] },
              "placement": { "keys": [ { "at": 0, "value": 0.25 } ] },
              "verticalPosition": { "keys": [ { "at": 0, "value": 0.5 } ] }
            }
            """);
        JsonObject wordRows = layout["wordRows"]!.AsObject();
        string onlyMode = wordRows.First(p => p.Value!["rowChoice"]!.GetValue<int>() == 0).Key;
        wordRows[onlyMode] = JsonNode.Parse("""{ "mode": "Loop" }""");
        root["project"]!["visualisation"]!["look"]!["lyricDisplay"]!["rowMode"] = "Loop";

        Project project = ProjectSerializer.Deserialize(root.ToJsonString());

        StandardRegimeSettings standard = project.Visualisation.Layout.Placement.Standard;
        RowPattern row = Assert.Single(standard.Rows);
        Assert.Equal((4, 4, 1), (row.Width, row.Shift, row.Repeat));   // every row starts where the last one did
        Assert.Equal(4, standard.CameraWidth);
        Assert.Equal((1.0, 1.0), (standard.CameraPaddingLeft, standard.CameraPaddingRight));   // (6 − 4) / 2 either side
        Assert.Equal(0.5, standard.ActiveRowPosition);
        Assert.Equal(RowMode.Loop, standard.RowMode);
        Assert.Equal(new WordRow { RowChoice = 1 }, Assert.Single(project.Visualisation.Layout.WordRows).Value);
    }

    [Fact]
    public void Settings_missing_from_an_older_file_keep_their_defaults()
    {
        // A file saved before these settings existed has no entry for them.
        JsonObject root = JsonNode.Parse(ProjectSerializer.Serialize(Project.CreateNew("A")))!.AsObject();
        JsonNode vis = root["project"]!["visualisation"]!;
        vis["look"]!["lyricDisplay"]!.AsObject().Remove("rhymePadding");
        vis["look"]!["lyricDisplay"]!.AsObject().Remove("rowSpacing");
        JsonObject standard = vis["layout"]!["placement"]!["standard"]!.AsObject();
        standard.Remove("barLineThickness");
        standard.Remove("barLineColour");
        standard.Remove("ruler");

        Project project = ProjectSerializer.Deserialize(root.ToJsonString());

        var defaults = new LyricDisplay();
        Assert.Equal(defaults.RhymePadding, project.Visualisation.Look.LyricDisplay.RhymePadding);
        Assert.Equal(defaults.RowSpacing, project.Visualisation.Look.LyricDisplay.RowSpacing);
        StandardRegimeSettings loaded = project.Visualisation.Layout.Placement.Standard;
        Assert.Equal(StandardRegimeSettings.DefaultBarLineThickness, loaded.BarLineThickness);
        Assert.Equal(StandardRegimeSettings.DefaultBarLineColour, loaded.BarLineColour);
        Assert.NotNull(loaded.Ruler);
        Assert.True(loaded.Ruler.Visible);
    }
}
