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
        Assert.Equal(RowMode.Loop, loaded.Visualisation.Layout.WordRows[new WordId(2)].Mode);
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
        string json = ProjectSerializer.Serialize(Project.CreateNew("A")).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");

        var error = Assert.Throws<ProjectFormatException>(() => ProjectSerializer.Deserialize(json));
        Assert.Contains("newer version", error.Message);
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
                TempoMap = TempoMap.Constant(90, 8),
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
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(new WordId(2), new WordRow { Mode = RowMode.Loop, RowChoice = 3 })
                },
                Look = new VisualLook
                {
                    Typography = new Typography { RhymeStyles = [new RhymeStyle { Group = new RhymeGroupId(5), Colour = "#FF0000" }] }
                }
            }
        };
    }
}
