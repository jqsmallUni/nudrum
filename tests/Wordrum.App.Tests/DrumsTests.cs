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
}
