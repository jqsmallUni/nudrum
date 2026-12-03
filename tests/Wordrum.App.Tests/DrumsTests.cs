using Wordrum.App.Stages.Drums;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class DrumsTests
{
    private static async Task<MainViewModel> OpenAsync()
    {
        Project song = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
                TempoMap = TempoMap.Constant(120, downbeatSeconds: 0.5, bars: 4)
            }
        };
        var vm = new MainViewModel(new FakePlatform(new InMemoryProjectStorage(song)));
        await vm.Workspace.OpenStartupProjectAsync();
        return vm;
    }

    [Fact]
    public async Task Hits_are_placed_on_the_grid_selected_edited_and_removed()
    {
        MainViewModel vm = await OpenAsync();
        DrumsViewModel drums = vm.Drums;
        int kitChanges = 0;
        drums.KitChanged += (_, _) => kitChanges++;
        Assert.False(drums.HasKit);

        drums.AddDefaultKitCommand.Execute(null);
        Assert.Equal(["Kick", "Snare", "Hi-hat"], drums.Voices.Select(v => v.Name));
        Assert.Equal(1, kitChanges);                                  // the timeline rebuilds its lanes once
        DrumVoiceId kick = drums.Voices[0].Id;

        // A click just after beat 1 snaps to the 16th grid; with Shift it stays where it is.
        drums.AddHitAt(kick, new Tick(1000), snap: true);
        drums.AddHitAt(kick, new Tick(2005), snap: false);
        Assert.Equal([new Tick(960), new Tick(2005)], vm.Workspace.Project!.Song.Drums.Hits.Select(h => h.At));
        Assert.Equal("1 hit selected.", drums.SelectionText);          // the new hit is selected
        Assert.Equal("2 hits", drums.Voices[0].HitText);

        DrumHit first = vm.Workspace.Project!.Song.Drums.Hits[0];
        drums.Select(first.Id, extend: true);
        Assert.Equal("2 hits selected.", drums.SelectionText);
        drums.VelocityPercent = 40;
        Assert.All(vm.Workspace.Project!.Song.Drums.Hits, h => Assert.Equal(0.4f, h.Velocity, 3));

        drums.Division = GridDivision.Eighth;
        drums.QuantizeSelectionCommand.Execute(null);
        Assert.Equal([new Tick(960), new Tick(1920)], vm.Workspace.Project!.Song.Drums.Hits.Select(h => h.At));

        drums.DeleteSelection();
        Assert.Empty(vm.Workspace.Project!.Song.Drums.Hits);
        Assert.False(drums.HasSelection);

        drums.Voices[2].Name = "Hats";
        drums.Voices[2].Colour = "#FF0000";
        drums.AddVoiceCommand.Execute(null);
        Assert.Equal(["Kick", "Snare", "Hats", "Voice 1"], drums.Voices.Select(v => v.Name));
        Assert.Equal("#FF0000", vm.Workspace.Project!.Song.Drums.Kit[2].Colour);
        drums.Voices[3].RemoveCommand.Execute(null);
        Assert.Equal(3, drums.Voices.Count);

        vm.Workspace.Undo();                                          // the voice comes back
        Assert.Equal(4, drums.Voices.Count);
    }

    [Fact]
    public async Task A_dragged_range_is_repeated_bar_by_bar_and_the_last_copy_selected()
    {
        MainViewModel vm = await OpenAsync();
        vm.Drums.AddDefaultKitCommand.Execute(null);
        DrumsViewModel drums = vm.Drums;
        DrumVoiceId kick = drums.Voices[0].Id, snare = drums.Voices[1].Id;

        // Bar 2 (beats 4-7): kick on 4 and 6, snare on 5. Bar 1 has a hit outside the range.
        drums.AddHitAt(kick, Tick.FromBeats(0), snap: true);
        foreach ((DrumVoiceId v, int beat) in new[] { (kick, 4), (snare, 5), (kick, 6) })
            drums.AddHitAt(v, Tick.FromBeats(beat), snap: true);
        drums.SelectRange(Tick.FromBeats(6.5), Tick.FromBeats(3.5), extend: false);
        Assert.Equal("3 hits selected.", drums.SelectionText);
        Assert.Equal("Pattern: bar 2 (1 bar).", drums.PatternText);

        drums.RepeatTimes = 2;
        drums.CopyRightCommand.Execute(null);
        Assert.Equal([0, 4, 5, 6, 8, 9, 10, 12, 13, 14], vm.Workspace.Project!.Song.Drums.Hits.Select(h => (int)h.At.Beats));
        Assert.Equal("Pattern: bar 4 (1 bar).", drums.PatternText);   // the furthest copy is selected

        drums.AddHitAt(snare, Tick.FromBeats(11), snap: true);          // an extra hit in bar 3
        drums.SelectRange(Tick.FromBeats(12), Tick.FromBeats(15), extend: false);
        drums.RepeatTimes = 1;
        drums.CopyLeftCommand.Execute(null);                           // bar 4 copied over bar 3 clears it first
        Assert.Equal([0, 4, 5, 6, 8, 9, 10, 12, 13, 14], vm.Workspace.Project!.Song.Drums.Hits.Select(h => (int)h.At.Beats));

        vm.Workspace.Undo();
        vm.Workspace.Undo();
        vm.Workspace.Undo();
        Assert.Equal(4, vm.Workspace.Project!.Song.Drums.Hits.Length);
    }

    [Fact]
    public async Task Copied_hits_paste_at_the_grid_step_the_playhead_is_in()
    {
        MainViewModel vm = await OpenAsync();
        DrumsViewModel drums = vm.Drums;
        drums.AddDefaultKitCommand.Execute(null);
        DrumVoiceId kick = drums.Voices[0].Id, snare = drums.Voices[1].Id;
        drums.AddHitAt(kick, Tick.FromBeats(4), snap: true);
        drums.AddHitAt(snare, Tick.FromBeats(5), snap: true);
        Assert.False(drums.Paste());                                   // nothing copied yet

        drums.SelectRange(Tick.Zero, Tick.FromBeats(8), extend: false);
        Assert.True(drums.CopySelection());

        // Beat 9.3 (120 bpm from 0.5 s) is in the 16th that starts at 9.25.
        vm.Workspace.Transport.Seek(0.5 + 9.3 * 0.5);
        Assert.True(drums.Paste());
        Assert.Equal([4, 5, 9.25, 10.25], vm.Workspace.Project!.Song.Drums.Hits.Select(h => h.At.Beats));
        Assert.Equal("2 hits selected.", drums.SelectionText);        // the pasted hits

        vm.Workspace.Undo();
        Assert.Equal(2, vm.Workspace.Project!.Song.Drums.Hits.Length);
    }

    [Fact]
    public async Task The_drum_overlay_inspector_edits_the_picked_voice_and_opens_the_drums_page()
    {
        MainViewModel vm = await OpenAsync();
        var overlay = vm.DrumOverlay;
        Assert.False(overlay.HasKit);
        vm.Drums.AddDefaultKitCommand.Execute(null);

        Assert.Equal(["Kick", "Snare", "Hi-hat"], overlay.Voices.Select(v => v.Name));
        Assert.Equal("Kick", overlay.SelectedVoice!.Name);                  // the first voice is picked
        Assert.Equal(DrumSymbolShape.Dot, overlay.Shape.Value);              // a kick's default
        Assert.Equal(4, overlay.YPercent);                                   // on the baseline
        Assert.False(overlay.HasOwnSymbol);

        overlay.SelectedVoice = overlay.Voices[1];
        overlay.Shape = Wordrum.App.Stages.Visualise.DrumOverlayViewModel.Shapes.Single(k => k.Value == DrumSymbolShape.Star);
        overlay.LifetimeBeats = 2;
        overlay.InVelocityXPercent = -50;
        DrumSymbol snare = vm.Workspace.Project!.Visualisation.Look.DrumOverlay.Symbols[overlay.Voices[1].Id];
        Assert.Equal((DrumSymbolShape.Star, 2.0, -0.5), (snare.Shape, snare.LifetimeBeats, snare.InVelocityX));
        Assert.True(snare.Invert && snare.Glow > 0);                         // the snare's default look is kept
        Assert.Equal("#FFFFFF", overlay.Colour);                           // the snare's default colour, from the designs

        vm.Workspace.Undo();
        Assert.Equal(113, overlay.InVelocityXPercent);                       // back to the default
        Assert.Equal("Snare", overlay.SelectedVoice!.Name);                 // the pick survives edits

        overlay.OpenDrumsPageCommand.Execute(null);
        Assert.Equal(Wordrum.App.Shell.AppPage.Drums, vm.CurrentPage);
    }

    [Fact]
    public void Export_layers_paint_one_part_and_can_leave_the_background_clear()
    {
        var drums = Wordrum.App.Stages.Export.ExportViewModel.PaintFor(Wordrum.App.Stages.Export.ExportLayer.DrumsOnly, transparent: true);
        var lyrics = Wordrum.App.Stages.Export.ExportViewModel.PaintFor(Wordrum.App.Stages.Export.ExportLayer.LyricsOnly, transparent: false);
        Assert.Equal((false, false, true), (drums.Background, drums.Lyrics, drums.Drums));
        Assert.Equal((true, true, false), (lyrics.Background, lyrics.Lyrics, lyrics.Drums));
    }
}
