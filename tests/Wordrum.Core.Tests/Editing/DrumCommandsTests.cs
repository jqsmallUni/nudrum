using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Editing;

public class DrumCommandsTests
{
    private static Project WithKit()
    {
        Project p = Project.CreateNew("Song") with { Song = new Song { TempoMap = TempoMap.Constant(120, 0, 8) } };
        return DrumCommands.AddDefaultKit().Apply(p);
    }

    private static DrumVoiceId Voice(Project p, DrumKind kind) => p.Song.Drums.Kit.First(v => v.Kind == kind).Id;

    [Fact]
    public void The_default_kit_is_kick_snare_and_hihat_with_their_colours()
    {
        Project p = WithKit();

        Assert.Equal(["Kick", "Snare", "Hi-hat"], p.Song.Drums.Kit.Select(v => v.Name));
        Assert.Equal(3, p.Song.Drums.Kit.Select(v => v.Colour).Distinct().Count());
        Assert.Same(p, DrumCommands.AddDefaultKit().Apply(p));   // only once
    }

    [Fact]
    public void Hits_are_added_once_per_voice_and_tick_and_kept_in_time_order()
    {
        Project p = WithKit();
        DrumVoiceId kick = Voice(p, DrumKind.Kick), snare = Voice(p, DrumKind.Snare);

        p = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);
        p = DrumCommands.AddHit(snare, Tick.FromBeats(1)).Apply(p);
        Project again = DrumCommands.AddHit(kick, Tick.FromBeats(2)).Apply(p);

        Assert.Same(p, again);
        Assert.Equal([Tick.FromBeats(1), Tick.FromBeats(2)], p.Song.Drums.Hits.Select(h => h.At));
        Assert.All(p.Song.Drums.Hits, h => Assert.Equal(Source.Manual, h.Source));
    }

    [Fact]
    public void Moving_a_hit_onto_another_replaces_it_and_removing_a_voice_removes_its_hits()
    {
        Project p = WithKit();
        DrumVoiceId kick = Voice(p, DrumKind.Kick);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(0)).Apply(p);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(1)).Apply(p);
        DrumHitId first = p.Song.Drums.Hits[0].Id;

        p = DrumCommands.MoveHits([first], Tick.FromBeats(1)).Apply(p);
        DrumHit only = Assert.Single(p.Song.Drums.Hits);
        Assert.Equal((first, Tick.FromBeats(1)), (only.Id, only.At));

        p = DrumCommands.RemoveVoice(kick).Apply(p);
        Assert.Empty(p.Song.Drums.Hits);
        Assert.Equal(2, p.Song.Drums.Kit.Length);
    }

    [Fact]
    public void Quantising_snaps_to_the_grid_with_swing_and_detected_hits_snap_from_where_they_were_heard()
    {
        Project p = WithKit();
        DrumVoiceId hat = Voice(p, DrumKind.HiHat);
        p = DrumCommands.AddHit(hat, new Tick(500)).Apply(p);        // just after an 8th (480)
        // A detected hit heard at 1.27 s (beat 2.54 at 120 BPM) but placed elsewhere.
        p = p with { Song = p.Song with { Drums = p.Song.Drums with { Hits = p.Song.Drums.Hits.Add(new DrumHit
        {
            Id = new DrumHitId(9000), VoiceId = hat, At = Tick.FromBeats(7), DetectedSeconds = 1.27, Source = Source.Auto
        }) } } };

        p = DrumCommands.Quantize(new DrumGrid { Division = GridDivision.Eighth }).Apply(p);
        Assert.Equal([new Tick(480), Tick.FromBeats(2.5)], p.Song.Drums.Hits.Select(h => h.At));

        // Swing: an 8th grid with full swing puts the off-beat 8th at 3/4 of the beat.
        p = DrumCommands.Quantize(new DrumGrid { Division = GridDivision.Eighth, Swing = 1 }).Apply(p);
        Assert.Equal([Tick.FromBeats(0.75), Tick.FromBeats(2.75)], p.Song.Drums.Hits.Select(h => h.At));
    }

    [Fact]
    public void Repeating_clears_each_target_span_on_every_voice_and_skips_before_the_start()
    {
        Project p = WithKit();
        DrumVoiceId kick = Voice(p, DrumKind.Kick), snare = Voice(p, DrumKind.Snare);
        p = DrumCommands.AddHit(kick, Tick.FromBeats(4), 0.5f).Apply(p);     // the pattern: bar 2
        p = DrumCommands.AddHit(snare, Tick.FromBeats(9)).Apply(p);          // in bar 3: cleared
        p = DrumCommands.AddHit(kick, Tick.FromBeats(14)).Apply(p);          // in bar 4: untouched by one copy
        DrumHitId first = p.Song.Drums.Hits[0].Id;

        Project right = DrumCommands.RepeatHits([first], Tick.FromBeats(4), Tick.FromBeats(4), 1).Apply(p);
        Assert.Equal([(kick, 4), (kick, 8), (kick, 14)], right.Song.Drums.Hits.Select(h => (h.VoiceId, (int)h.At.Beats)));
        Assert.Equal(0.5f, right.Song.Drums.Hits[1].Velocity);
        Assert.Equal(3, right.Song.Drums.Hits.Select(h => h.Id).Distinct().Count());

        Project left = DrumCommands.RepeatHits([first], Tick.FromBeats(4), -Tick.FromBeats(4), 3).Apply(p);
        Assert.Equal([0, 4, 9, 14], left.Song.Drums.Hits.Select(h => (int)h.At.Beats));   // copies 2 and 3 fall before the start
    }

    [Fact]
    public void Symbols_start_from_the_default_and_can_be_reset_copied_and_removed()
    {
        Project p = WithKit();
        DrumVoiceId kick = Voice(p, DrumKind.Kick), snare = Voice(p, DrumKind.Snare), hats = Voice(p, DrumKind.HiHat);
        DrumSymbol Of(Project q, DrumVoiceId id) => q.Visualisation.Look.DrumOverlay.SymbolFor(q.Song.Drums.Kit.First(v => v.Id == id), q.Song.Drums.Kit);
        Assert.Equal((DrumSymbolShape.Square, DrumSymbolShape.Diamond, DrumSymbolShape.Dot), (Of(p, kick).Shape, Of(p, snare).Shape, Of(p, hats).Shape));
        Assert.True(Of(p, snare).Y < Of(p, hats).Y && Of(p, hats).Y < Of(p, kick).Y);   // above, through and below the words

        p = DrumCommands.SetSymbol(kick, s => s with { LifetimeBeats = 8, InVelocityY = 0 }).Apply(p);
        DrumSymbol own = p.Visualisation.Look.DrumOverlay.Symbols[kick];
        Assert.Equal((DrumSymbolShape.Square, 8.0), (own.Shape, own.LifetimeBeats));   // the rest of the default is kept

        Project copied = DrumCommands.CopyAnimationToAll(kick).Apply(p);
        Assert.All([snare, hats], id => Assert.Equal((8.0, 0.0), (Of(copied, id).LifetimeBeats, Of(copied, id).InVelocityY)));
        Assert.Equal((DrumSymbolShape.Diamond, Of(p, snare).Y), (Of(copied, snare).Shape, Of(copied, snare).Y));   // keeps its look and place

        Assert.False(DrumCommands.ResetSymbol(kick).Apply(p).Visualisation.Look.DrumOverlay.Symbols.ContainsKey(kick));
        Assert.False(DrumCommands.RemoveVoice(kick).Apply(p).Visualisation.Look.DrumOverlay.Symbols.ContainsKey(kick));
    }

    [Fact]
    public void Moving_hit_rows_adds_up_and_moving_back_or_resetting_clears_it()
    {
        Project p = WithKit();
        DrumVoiceId snare = Voice(p, DrumKind.Snare);
        p = DrumCommands.AddHit(snare, Tick.FromBeats(3)).Apply(p);
        DrumHitId hit = p.Song.Drums.Hits[0].Id;

        p = DrumCommands.MoveHitRows([hit, new DrumHitId(999)], -1).Apply(p);   // a hit that doesn't exist is skipped
        p = DrumCommands.MoveHitRows([hit], -1).Apply(p);
        Assert.Equal(-2, p.Visualisation.Layout.DrumRows[hit]);
        Assert.Single(p.Visualisation.Layout.DrumRows);

        Assert.Empty(DrumCommands.MoveHitRows([hit], 2).Apply(p).Visualisation.Layout.DrumRows);
        Assert.Empty(DrumCommands.ResetHitRows([hit]).Apply(p).Visualisation.Layout.DrumRows);
    }
}
