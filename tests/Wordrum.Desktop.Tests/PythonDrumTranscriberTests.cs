using Wordrum.Analysis.Drums;
using Wordrum.Audio;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public class PythonDrumTranscriberTests
{
    [Fact]
    public void The_scripts_hits_are_read_with_velocity_from_confidence_and_unknown_drums_skipped()
    {
        IReadOnlyList<DetectedHit> hits = PythonDrumTranscriber.Parse(
            """{"hits": [[0.5, "kick", 0.9], [0.5, "hihat", 0.3], [1.0, "kick", 0.45], [1.2, "cowbell", 0.9], [1.5, "tom", 0.6]]}""");

        Assert.Equal(
            [(0.5, DetectedDrum.Kick), (0.5, DetectedDrum.HiHat), (1.0, DetectedDrum.Kick), (1.5, DetectedDrum.Tom)],
            hits.Select(h => (h.Seconds, h.Drum)));
        Assert.Equal(1f, hits[0].Velocity);                // the kick's confident hit
        Assert.Equal(0.5f, hits[2].Velocity, 3);           // half as confident
    }

    [Fact]
    public void Hits_round_trip_through_the_cache()
    {
        DetectedHit[] hits = [new(0.25, DetectedDrum.Snare, 0.7f), new(123.456, DetectedDrum.Cymbal, 1f)];

        IReadOnlyList<DetectedHit>? back = PythonDrumTranscriber.FromCacheBlob(PythonDrumTranscriber.ToCacheBlob(hits));

        Assert.NotNull(back);
        Assert.Equal(hits.Select(h => h.Drum), back.Select(h => h.Drum));
        Assert.All(hits.Zip(back), p => Assert.Equal(p.First.Seconds, p.Second.Seconds, 3));
        Assert.Null(PythonDrumTranscriber.FromCacheBlob([1, 2, 3]));
    }

    [Fact]
    public void The_cache_key_changes_with_the_model_and_needs_a_content_hash()
    {
        var audio = new DecodedAudio(44100, 2, new float[882]);
        var other = PythonDrumTranscriber.Adtof with { Info = PythonDrumTranscriber.Adtof.Info with { Id = "trap" } };

        Assert.NotEqual(PythonDrumTranscriber.KeyFor("abc123", audio, PythonDrumTranscriber.Adtof), PythonDrumTranscriber.KeyFor("abc123", audio, other));
        Assert.Null(PythonDrumTranscriber.KeyFor(null, audio, PythonDrumTranscriber.Adtof));
    }

    [Fact]
    public void Only_the_answer_line_is_read_when_a_model_prints_something_first()
    {
        // ADTOF prints "Loading PyTorch weights from: ..." before the answer.
        string output = string.Join(Environment.NewLine, "Loading PyTorch weights from: C:/x.pth", """{"hits": [[0.5, "kick", 0.9]]}""", "");

        Assert.Single(PythonDrumTranscriber.Parse(PythonDrumTranscriber.LastJsonLine(output)));
    }
}
