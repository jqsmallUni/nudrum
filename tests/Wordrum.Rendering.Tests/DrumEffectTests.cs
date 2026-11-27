using SkiaSharp;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering.Tests;

public class DrumEffectTests
{
    // 120 bpm from 0 s: beat b is at b / 2 seconds. The canvas is 1920 × 1080.
    private readonly SceneCompiler compiler = new();

    private static (Project Project, DrumVoiceId Kick, DrumVoiceId Snare) Song()
    {
        Project p = Project.CreateNew("Song") with { Song = new Song { TempoMap = TempoMap.Constant(120, 0, 8) } };
        p = DrumCommands.AddDefaultKit().Apply(p);
        DrumVoiceId kick = p.Song.Drums.Kit[0].Id, snare = p.Song.Drums.Kit[1].Id;
        return (p, kick, snare);
    }

    private static Project Fixed(Project p, DrumVoiceId voice, DrumEffectKind kind, double randomness = 0) =>
        DrumCommands.SetEffect(voice, e => e with
        {
            Kind = kind, Lifetime = 0.4, Randomness = randomness, Size = 0.1,
            AnchorX = DrumAnchorX.Fixed, FixedX = 0.25, AnchorY = DrumAnchorY.Fixed, FixedY = 0.5
        }).Apply(p);

    private FrameDescription At(Project p, double seconds) => FrameEvaluator.Evaluate(compiler.Compile(p), seconds);

    [Fact]
    public void A_hit_shows_its_effect_for_its_lifetime_at_its_anchor()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = Fixed(p, kick, DrumEffectKind.Flash);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);          // at 1 s

        Assert.Empty(At(p, 0.99).Effects);
        EffectItem flash = Assert.Single(At(p, 1.1).Effects);
        Assert.Equal(EffectShape.Glow, flash.Shape);
        Assert.Equal(480, flash.Centre.X, 3);                                 // 25% across
        Assert.Equal(540, flash.Centre.Y, 3);                                 // half way down
        Assert.True(At(p, 1.3).Effects[0].Alpha < flash.Alpha, "fades");
        Assert.Empty(At(p, 1.41).Effects);
    }

    [Fact]
    public void Effects_show_without_lyrics_and_follow_each_kind()
    {
        (Project p, DrumVoiceId kick, DrumVoiceId snare) = Song();
        p = Fixed(p, kick, DrumEffectKind.Shockwave);
        p = Fixed(p, snare, DrumEffectKind.Particles);
        p = DrumCommands.SetEffect(snare, e => e with { Count = 10 }).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        p = DrumCommands.AddHit(snare, Tick.FromBeats(2)).Apply(p);

        List<EffectItem> effects = At(p, 1.1).Effects;
        EffectItem ring = Assert.Single(effects, e => e.Shape == EffectShape.Ring);
        Assert.True(ring.Stroke > 0);
        Assert.Equal(10, effects.Count(e => e.Shape == EffectShape.Dot));    // a full-velocity burst
        Assert.True(At(p, 1.3).Effects.First(e => e.Shape == EffectShape.Ring).Radius > ring.Radius, "the ring expands");
    }

    [Fact]
    public void Random_variation_is_the_same_every_time_and_different_for_each_hit()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = DrumCommands.SetEffect(kick, e => e with { Kind = DrumEffectKind.Flash, AnchorX = DrumAnchorX.Random, Randomness = 1, Lifetime = 0.4 }).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(4)).Apply(p);

        EffectItem first = At(p, 1.1).Effects.Single(), again = new SceneCompiler().Compile(p) is var scene ? FrameEvaluator.Evaluate(scene, 1.1).Effects.Single() : default;
        EffectItem second = At(p, 2.1).Effects.Single();                       // the same moment in its own life
        Assert.Equal(first, again);
        Assert.NotEqual(first.Centre, second.Centre);
    }

    [Fact]
    public void Hidden_effects_and_None_draw_nothing()
    {
        (Project p, DrumVoiceId kick, DrumVoiceId snare) = Song();
        p = DrumCommands.SetEffect(snare, e => e with { Kind = DrumEffectKind.None }).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        p = DrumCommands.AddHit(snare, Tick.FromBeats(2)).Apply(p);

        Assert.NotEmpty(At(p, 1.05).Effects);                                 // the kick's default shockwave
        Assert.DoesNotContain(At(p, 1.05).Effects, e => e.Shape != EffectShape.Ring);
        Assert.Empty(At(DrumCommands.SetEffectsVisible(false).Apply(p), 1.05).Effects);
    }

    [Fact]
    public void The_drums_layer_paints_effects_and_the_lyrics_layer_leaves_them_out()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = Fixed(p, kick, DrumEffectKind.Flash);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        FrameDescription frame = At(p, 1.05);

        byte AlphaAtCentre(PaintOptions options)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(192, 108, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            FramePainter.PaintFitted(canvas, frame, new SKRect(0, 0, 192, 108), options);
            return bitmap.GetPixel(48, 54).Alpha;                             // the flash's centre, scaled down 10×
        }

        Assert.True(AlphaAtCentre(new PaintOptions { Background = false, Lyrics = false }) > 100);
        Assert.Equal(0, AlphaAtCentre(new PaintOptions { Background = false, Drums = false }));
    }
}
