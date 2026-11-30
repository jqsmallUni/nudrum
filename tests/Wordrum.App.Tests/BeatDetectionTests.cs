using Wordrum.Audio;
using Wordrum.Core;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Tests;

public class BeatDetectionTests
{
    private const int Rate = 16000;

    // Kick on beat 1 and the "and" of 3, a noise snare on 2 and 4: enough for the tracker and the downbeat finder.
    private static DecodedAudio Loop(double bpm, double firstDownbeat, double seconds)
    {
        var samples = new float[(int)(seconds * Rate)];
        var noise = new Random(3);
        double eighth = 30 / bpm;
        for (int k = 0; firstDownbeat + k * eighth < seconds; k++)
        {
            int start = (int)Math.Round((firstDownbeat + k * eighth) * Rate);
            bool kick = k % 8 is 0 or 5, snare = k % 8 is 2 or 6;
            for (int i = 0; i < Rate / 5 && start + i < samples.Length; i++)
            {
                double value = 0;
                if (kick)
                    value += Math.Sin(2 * Math.PI * 60 * i / Rate) * Math.Exp(-i / (Rate * 0.1));
                if (snare)
                    value += 0.5 * (noise.NextDouble() * 2 - 1) * Math.Exp(-i / (Rate * 0.04));
                samples[start + i] += (float)value;
            }
        }
        return new DecodedAudio(Rate, 1, samples);
    }

    private static async Task<MainViewModel> OpenAsync(DecodedAudio audio, TempoMap grid)
    {
        Project project = Project.CreateNew("Song") with
        {
            Song = new Song
            {
                Audio = new AudioSource { Path = "audio/song.wav", DurationSeconds = audio.DurationSeconds, SampleRate = audio.SampleRate },
                TempoMap = grid
            }
        };
        var platform = new FakePlatform(new InMemoryProjectStorage(project));
        platform.Decoder.Audio = audio;
        var viewModel = new MainViewModel(platform);
        await viewModel.Workspace.OpenStartupProjectAsync();
        return viewModel;
    }

    [Fact]
    public async Task Detecting_beats_replaces_the_placeholder_grid_and_can_be_undone()
    {
        var placeholder = new TempoMap { Sections = [BeatSection.FromBpm(0, 120, 4, 4, 15) with { Source = Source.Auto }] };
        MainViewModel vm = await OpenAsync(Loop(96, 0.8, 30), placeholder);

        await vm.BeatGrid.DetectBeatsCommand.ExecuteAsync(null);
        BeatSection detected = vm.Workspace.Project!.Song.TempoMap.Sections.Single();
        if (Math.Abs(Math.Log2(detected.Bpm / 96)) > 0.5)
        {
            vm.BeatGrid.HalfTempoCommand.Execute(null); // the loop also reads as double time
            detected = vm.Workspace.Project!.Song.TempoMap.Sections.Single();
        }

        Assert.Equal(96, detected.Bpm, 0.2);
        Assert.Equal(Source.Auto, detected.Source);
        Assert.True(vm.BeatGrid.HasDetection);
        Assert.Contains("(auto)", vm.BeatGrid.BeatSections[0].Title);

        vm.BeatGrid.DownbeatLaterCommand.Execute(null);
        BeatSection later = vm.Workspace.Project!.Song.TempoMap.Sections.Single();
        double moved = (later.DownbeatSeconds - detected.DownbeatSeconds) / detected.BeatSeconds;
        Assert.Equal(1, ((moved % 4) + 4) % 4, 0.05);

        vm.Workspace.Undo();
        vm.Workspace.Undo();
        if (vm.Workspace.Project!.Song.TempoMap.Sections[0].Bpm != 120)
            vm.Workspace.Undo(); // the half-time step
        Assert.Equal(placeholder.Sections[0], vm.Workspace.Project!.Song.TempoMap.Sections.Single());
    }

    [Fact]
    public async Task Detection_keeps_manual_sections()
    {
        var grid = new TempoMap { Sections = [BeatSection.FromBpm(10, 120, 4, 4, 4)] }; // manual, 10–18 s
        MainViewModel vm = await OpenAsync(Loop(96, 0.8, 30), grid);
        Assert.False(vm.BeatGrid.KeepManualSections); // off by default
        vm.BeatGrid.KeepManualSections = true;

        await vm.BeatGrid.DetectBeatsCommand.ExecuteAsync(null);

        TempoMap after = vm.Workspace.Project!.Song.TempoMap;
        Assert.Contains(grid.Sections[0], after.Sections);
        Assert.Contains(after.Sections, s => s.Source == Source.Auto);
        Assert.Null(after.FindProblem());
        Assert.Contains("Kept your 1 manual section", vm.BeatGrid.DetectionSummary);
    }
}
