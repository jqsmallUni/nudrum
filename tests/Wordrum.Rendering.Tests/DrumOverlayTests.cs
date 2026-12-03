using SkiaSharp;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering.Tests;

/// <summary>The overlay without lyrics: beats wrap across the camera, at the active row's height.</summary>
public class DrumOverlayTests
{
    // 120 bpm from 0 s: beat b is at b / 2 seconds. The canvas is 1920 × 1080.
    private readonly SceneCompiler compiler = new();

    private static (Project Project, DrumVoiceId Kick, DrumVoiceId Snare) Song()
    {
        Project p = Project.CreateNew("Song") with { Song = new Song { TempoMap = TempoMap.Constant(120, 0, 8) } };
        p = DrumCommands.AddDefaultKit().Apply(p);
        return (p, p.Song.Drums.Kit[0].Id, p.Song.Drums.Kit[1].Id);
    }

    private FrameDescription At(Project p, double seconds) => FrameEvaluator.Evaluate(compiler.Compile(p), seconds);

    [Fact]
    public void A_symbol_appears_on_its_hit_holds_and_fades_over_the_last_quarter_of_its_lifetime()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = DrumCommands.SetSymbol(kick, s => s with
        {
            Shape = DrumSymbolShape.Square, InVelocityX = 0, InVelocityY = 0, Pop = 0, SpinDegrees = 0, LifetimeBeats = 4, FadeWithRow = false
        }).Apply(p);                                                          // 4 beats = 2 s
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);          // at 1 s

        Assert.Empty(At(p, 0.99).Symbols);
        SymbolItem square = Assert.Single(At(p, 1.1).Symbols);
        Assert.Equal((DrumSymbolShape.Square, false), (square.Shape, square.Outline));
        Assert.Equal(1f, square.Alpha, 3);
        Assert.Equal(1f, At(p, 2.49).Symbols[0].Alpha, 3);                    // holds for three beats
        Assert.Equal(0.5f, At(p, 2.75).Symbols[0].Alpha, 2);                  // half way through the fourth
        Assert.Empty(At(p, 3.0).Symbols);
        Assert.All([At(p, 1.1), At(p, 2.4)], f => Assert.Equal(square.Centre, f.Symbols[0].Centre));   // still, once in place
    }

    [Fact]
    public void It_comes_in_along_its_in_velocity_and_slows_to_a_stop()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = DrumCommands.SetSymbol(kick, s => s with { InVelocityY = 1, InVelocityX = 0, InBeats = 0.5, Pop = 0 }).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        CompiledScene scene = compiler.Compile(p);
        float em = scene.Drums!.TextSize;                                        // the lyrics' text size

        SKPoint start = FrameEvaluator.Evaluate(scene, 1.001).Symbols[0].Centre;   // just after the hit (it fades in from 0)
        SKPoint half = FrameEvaluator.Evaluate(scene, 1.125).Symbols[0].Centre;  // a quarter beat in
        SKPoint rest = FrameEvaluator.Evaluate(scene, 1.5).Symbols[0].Centre;
        Assert.Equal(rest.X, start.X, 3);                                        // vertical by default
        Assert.InRange(start.Y - (rest.Y + 0.25f * em), -0.5f, 0.5f);       // starts v·T/2 below, rising
        Assert.Equal(rest.Y + 0.0625f * em, half.Y, 2);                     // (T − a)²·v / 2T to go
    }

    [Fact]
    public void Each_kind_has_its_own_symbol_and_height_and_None_or_hidden_draws_nothing()
    {
        (Project p, DrumVoiceId kick, DrumVoiceId snare) = Song();
        DrumVoiceId hats = p.Song.Drums.Kit[2].Id;
        foreach (DrumVoiceId voice in (DrumVoiceId[])[kick, snare, hats])
            p = DrumCommands.AddHit(voice, Tick.FromBeats(2)).Apply(p);

        List<SymbolItem> symbols = [.. At(p, 1.5).Symbols.OrderBy(s => s.Centre.Y)];
        Assert.Equal([DrumSymbolShape.Cog, DrumSymbolShape.Line, DrumSymbolShape.Dot], symbols.Select(s => s.Shape));   // snare, hi-hat, kick, top down
        Assert.True(symbols[0].Invert && symbols[0].Glow > 0 && symbols[2].Invert);   // snare and kick invert and glow, as designed
        Assert.Equal(0.65f, symbols[1].Alpha, 2);                                    // the hi-hat is see-through

        Assert.Equal(2, At(DrumCommands.SetSymbol(snare, s => s with { Shape = DrumSymbolShape.None }).Apply(p), 1.5).Symbols.Count);
        Assert.Empty(At(DrumCommands.SetOverlayVisible(false).Apply(p), 1.5).Symbols);
    }

    [Fact]
    public void The_drums_layer_paints_the_overlay_and_the_lyrics_layer_leaves_it_out()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = DrumCommands.SetSymbol(kick, s => s with { Size = 2, Pop = 0 }).Apply(p);   // a square twice the text size
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        FrameDescription frame = At(p, 1.5);
        SKPoint centre = frame.Symbols[0].Centre;

        byte AlphaAtCentre(PaintOptions options)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(192, 108, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            FramePainter.PaintFitted(canvas, frame, new SKRect(0, 0, 192, 108), options);
            return bitmap.GetPixel((int)(centre.X / 10), (int)(centre.Y / 10)).Alpha;   // scaled down 10×
        }

        Assert.True(AlphaAtCentre(new PaintOptions { Background = false, Lyrics = false }) > 200);
        Assert.True(AlphaAtCentre(new PaintOptions { Background = false, Drums = false }) < 40);   // at most a faint beat line
    }

    [Fact]
    public void The_pop_overshoots_and_the_spin_swings_past_upright_before_both_settle()
    {
        Assert.Equal(0.15f, DrumSymbols.PopScale(0.5, 0), 3);
        Assert.Equal(1.5f, DrumSymbols.PopScale(0.5, 0.06), 3);               // past full size
        Assert.Equal(0.85f, DrumSymbols.PopScale(0.5, 0.14), 3);              // then under
        Assert.Equal(1f, DrumSymbols.PopScale(0.5, 0.3), 3);
        Assert.Equal(1f, DrumSymbols.PopScale(0, 0), 3);                      // no pop: full size at once

        Assert.Equal(1, DrumSymbols.SpinShare(0), 3);
        Assert.Equal(-0.24, DrumSymbols.SpinShare(0.16), 3);                  // a quarter past upright
        Assert.Equal(0, DrumSymbols.SpinShare(0.5), 3);
    }

    [Fact]
    public void A_lifetime_of_zero_keeps_the_symbol_for_good()
    {
        (Project p, DrumVoiceId kick, _) = Song();
        p = DrumCommands.SetSymbol(kick, s => s with { LifetimeBeats = 0, FadeWithRow = false }).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);           // at 1 s

        Assert.Empty(At(p, 0.99).Symbols);
        Assert.Equal(1f, Assert.Single(At(p, 1.5).Symbols).Alpha, 3);
        Assert.Equal(1f, Assert.Single(At(p, 600).Symbols).Alpha, 3);          // ten minutes on, still there
        Assert.DoesNotContain("livesForever", Wordrum.Core.Persistence.ProjectSerializer.Serialize(p));
    }
}
