using System.Collections.Immutable;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.Core.Tests.Editing;

public class VariantCommandsTests
{
    private static Project Source()
    {
        Project p = LyricsCommands.SetText("back on the block", (w, _) => [w]).Apply(Project.CreateNew("Song"));
        WordId block = p.Song.Lyrics.AllWords().Last().Id;
        var placement = new PlacementSettings
        {
            Standard = new StandardRegimeSettings { Rows = [new RowPattern { Width = 8, Shift = 8 }], CameraWidth = 8, CameraPaddingLeft = 0.5, CameraPaddingRight = 1 }
        };
        return p with
        {
            Visualisation = p.Visualisation with
            {
                Layout = p.Visualisation.Layout with
                {
                    Placement = placement,
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty.Add(block, new WordRow { RowChoice = 2 })
                }
            }
        };
    }

    [Fact]
    public void A_portrait_variant_gets_a_new_layout_and_keeps_the_song_and_look()
    {
        Project source = Source();
        Project variant = VariantCommands.MakeVariant(source, 1080, 1920, "Song 9x16", @"C:\songs\Song.wordrum");

        Assert.NotEqual(source.Meta.ProjectId, variant.Meta.ProjectId);
        Assert.Equal(new VariantSource(source.Meta.ProjectId, @"C:\songs\Song.wordrum"), variant.Meta.VariantOf);
        Assert.Same(source.Song, variant.Song);
        Assert.Same(source.Visualisation.Look, variant.Visualisation.Look);
        Assert.Equal((1080, 1920), (variant.Visualisation.Layout.Canvas.Width, variant.Visualisation.Layout.Canvas.Height));

        // 16:9 → 9:16 is a factor of 0.316: a camera 8 beats wide becomes 2.5 (to the quarter beat); the rows stay.
        StandardRegimeSettings standard = variant.Visualisation.Layout.Placement.Standard;
        Assert.Equal(2.5, standard.CameraWidth);
        Assert.Equal((0.5, 1.0), (standard.CameraPaddingLeft, standard.CameraPaddingRight));
        Assert.Equal(8, Assert.Single(standard.Rows).Width);
        Assert.Empty(variant.Visualisation.Layout.WordRows);
    }

    [Fact]
    public void Pulling_brings_the_song_in_and_keeps_the_variants_layout_and_audio()
    {
        Project source = Source();
        Project variant = VariantCommands.MakeVariant(source, 1080, 1920, "V", "");
        WordId on = variant.Song.Lyrics.AllWords().ElementAt(1).Id;
        variant = VerseCommands.SetWordRows([on], 1).Apply(variant);
        variant = variant with { Song = variant.Song with { Audio = new AudioSource { Path = "audio/mine.mp3" } } };

        // The source changes its lyrics: "on" is gone.
        Project changed = LyricsCommands.SetText("back the block", (w, _) => [w]).Apply(source);
        Assert.Equal(1, VariantCommands.DroppedPins(variant, changed));

        Project pulled = VariantCommands.PullFromSource(changed, includeLook: false).Apply(variant);

        Assert.Equal(["back", "the", "block"], pulled.Song.Lyrics.AllWords().Select(w => w.Text));
        Assert.Equal("audio/mine.mp3", pulled.Song.Audio!.Path);
        Assert.Equal(variant.Visualisation.Layout.Canvas, pulled.Visualisation.Layout.Canvas);
        Assert.Empty(pulled.Visualisation.Layout.WordRows);
        Assert.True(pulled.Meta.NextId >= changed.Meta.NextId);
    }
}
