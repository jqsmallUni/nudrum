using Wordrum.Analysis.Drums;
using Wordrum.Core;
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

    [Fact]
    public async Task Detect_drums_puts_detected_hits_on_the_grid_keeps_hand_placed_ones_and_undoes_in_one_step()
    {
        // 120 BPM from 0.5 s: a kick (a 60 Hz thump) on every beat and a hat (high-passed noise) on every off-beat.
        const int rate = 44100;
        var samples = new float[rate * 5];
        var noise = new Random(5);
        for (int k = 0; k < 16; k++)
        {
            int start = (int)((0.5 + k * 0.25) * rate);
            double previous = 0;
            for (int i = 0; i < rate / 2 && start + i < samples.Length; i++)
            {
                double n = noise.NextDouble() * 2 - 1;
                samples[start + i] += (float)(k % 2 == 0
                    ? Math.Sin(2 * Math.PI * 60 * i / rate) * Math.Exp(-i / (rate * 0.08))
                    : 0.3 * (n - previous) * Math.Exp(-i / (rate * 0.015)));
                previous = n;
            }
        }
        Project song = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 5, SampleRate = rate },
                TempoMap = TempoMap.Constant(120, downbeatSeconds: 0.5, bars: 2)
            }
        };
        var platform = new FakePlatform(new InMemoryProjectStorage(song));
        platform.Decoder.Audio = new Wordrum.Audio.DecodedAudio(rate, 1, samples);
        var vm = new MainViewModel(platform);
        await vm.Workspace.OpenStartupProjectAsync();
        DrumsViewModel drums = vm.Drums;
        drums.AddDefaultKitCommand.Execute(null);
        DrumVoiceId snare = drums.Voices[1].Id;
        drums.AddHitAt(snare, Tick.FromBeats(1), snap: true);                 // hand-placed

        await drums.DetectDrumsCommand.ExecuteAsync(null);

        Drums result = vm.Workspace.Project!.Song.Drums;
        DrumVoiceId kick = drums.Voices[0].Id, hat = drums.Voices[2].Id;
        Tick[] Auto(DrumVoiceId voice) => [.. result.Hits.Where(h => h.VoiceId == voice && h.Source == Source.Auto).Select(h => h.At)];
        Assert.Equal(Enumerable.Range(0, 8).Select(b => Tick.FromBeats(b)), Auto(kick));
        Assert.Equal(Enumerable.Range(0, 8).Select(b => Tick.FromBeats(b + 0.5)), Auto(hat));
        Assert.Contains(result.Hits, h => h.VoiceId == snare && h.Source == Source.Manual);
        Assert.All(result.Hits.Where(h => h.Source == Source.Auto), h => Assert.NotNull(h.DetectedSeconds));
        Assert.Contains("Detected 8 kick, 8 hi-hat in the mix with Built-in", vm.Workspace.Status);
        Assert.Equal("signal", drums.SelectedDetector.Transcriber.Info.Id);       // no trained model on this platform
        Assert.Contains("hand-placed", vm.Workspace.Status);

        vm.Workspace.Undo();
        Assert.Single(vm.Workspace.Project!.Song.Drums.Hits);
    }

    private sealed class FakeTranscriber(params DetectedHit[] hits) : Wordrum.App.Platform.IDrumTranscriber
    {
        public Wordrum.App.Platform.DrumTranscriberInfo Info { get; } = new("fake", "Fake model", "A test model.", "CC BY-NC-SA 4.0", CommercialUseAllowed: false, ReportsProgress: false);
        public bool IsAvailable => true;
        public string Status => "Ready.";
        public bool FollowPatternByDefault => false;
        public Task<IReadOnlyList<Wordrum.Analysis.Drums.DetectedHit>> TranscribeAsync(Wordrum.Audio.DecodedAudio audio, Wordrum.App.Platform.DrumTranscriptionContext context,
            IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Wordrum.Analysis.Drums.DetectedHit>>(hits);
    }

    [Fact]
    public async Task A_trained_model_is_picked_first_flagged_non_commercial_and_only_kick_snare_and_hihat_are_kept()
    {
        Project song = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = 10, SampleRate = 1000 },
                TempoMap = TempoMap.Constant(120, downbeatSeconds: 0.5, bars: 4)
            }
        };
        var platform = new FakePlatform(new InMemoryProjectStorage(song));
        platform.DrumTranscribers = [new FakeTranscriber(
            new(0.5, Wordrum.Analysis.Drums.DetectedDrum.Kick, 1f),
            new(1.0, Wordrum.Analysis.Drums.DetectedDrum.Snare, 1f),
            new(1.25, Wordrum.Analysis.Drums.DetectedDrum.HiHat, 0.5f),
            new(1.5, Wordrum.Analysis.Drums.DetectedDrum.Tom, 1f),
            new(2.0, Wordrum.Analysis.Drums.DetectedDrum.Cymbal, 1f))];
        var vm = new MainViewModel(platform);
        await vm.Workspace.OpenStartupProjectAsync();
        DrumsViewModel drums = vm.Drums;

        Assert.Equal(["fake", "signal"], drums.Detectors.Select(d => d.Transcriber.Info.Id));
        Assert.Equal("fake", drums.SelectedDetector.Transcriber.Info.Id);
        Assert.True(drums.DetectorIsNonCommercial);
        Assert.Contains("non-commercial", drums.SelectedDetector.Title);
        Assert.False(drums.FollowPattern);                        // a trained model keeps its fills

        await drums.DetectDrumsCommand.ExecuteAsync(null);

        Assert.Equal(["Kick", "Snare", "Hi-hat"], drums.Voices.Select(v => v.Name));   // no toms or cymbals lanes
        Assert.Equal(3, vm.Workspace.Project!.Song.Drums.Hits.Length);

        drums.SelectedDetector = drums.Detectors[1];
        Assert.True(drums.FollowPattern);                         // the built-in detector filters by default
        Assert.False(drums.DetectorIsNonCommercial);
    }
}
