using System.Text;
using Wordrum.Desktop.Platform;

namespace Wordrum.Desktop.Tests;

public class DemucsStemSeparatorTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "wordrum-demucs-tests-" + Guid.NewGuid().ToString("N"));

    public DemucsStemSeparatorTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task Progress_is_read_from_a_redrawing_progress_bar()
    {
        // tqdm redraws with carriage returns and no newline.
        const string output = "Separating track mix.wav\n  0%|          | 0.0/234.0 [00:00<?, ?seconds/s]\r 45%|####5     | 105.3/234.0 [00:30<00:37]\r100%|##########| 234.0/234.0 [01:10<00:00]\n";
        var reported = new List<double>();
        var log = new StringBuilder();

        await DemucsStemSeparator.ReadProgressAsync(new StringReader(output), new SyncProgress(reported.Add), log);

        Assert.Equal([0, 0.45, 1], reported);
        Assert.Contains("Separating track mix.wav", log.ToString());
    }

    [Fact]
    public void Arguments_ask_for_htdemucs_stems_by_name()
    {
        var command = new DemucsCommand(@"C:\Python311\python.exe", ["-m", "demucs"]);

        IReadOnlyList<string> arguments = DemucsStemSeparator.Arguments(command, @"C:\t\out", @"C:\t\mix.wav");

        Assert.Equal(["-m", "demucs", "-n", "htdemucs", "-o", @"C:\t\out", "--filename", "{stem}.{ext}", @"C:\t\mix.wav"], arguments);
    }

    [Fact]
    public void A_remembered_python_runs_demucs_as_a_module_and_keeps_other_settings()
    {
        var settings = new DesktopSettings(Path.Combine(folder, "settings.json"));
        settings.Set("ffmpegPath", @"C:\ffmpeg\bin\ffmpeg.exe");
        string python = Path.Combine(folder, "python.exe");
        File.WriteAllText(python, "");
        var locator = new DemucsLocator(settings);

        Assert.True(locator.Remember(python));
        Assert.False(locator.Remember(Path.Combine(folder, "missing.exe")));

        Assert.Equal(new DemucsCommand(python, ["-m", "demucs"]).ToString(), locator.Find()?.ToString());
        Assert.Equal(@"C:\ffmpeg\bin\ffmpeg.exe", settings.Get("ffmpegPath"));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

public class DesktopVocalAlignerTests
{
    [Fact]
    public void Script_times_are_shifted_back_to_the_vocal_and_gaps_stay_empty()
    {
        var result = DesktopVocalAligner.Parse("""{"first": 1, "last": 3, "starts": [0.5, null, 1.25], "ends": [0.6, null, 1.4], "score": -12.5}""", offsetSeconds: 10);

        Assert.Equal((1, 3), (result.FirstLine, result.LastLine));
        Assert.Equal([10.5, null, 11.25], result.Starts);
        Assert.Null(result.Doubtful);
    }

    [Fact]
    public void Doubtful_syllables_are_read_when_the_script_gives_them()
    {
        var result = DesktopVocalAligner.Parse("""{"first": 0, "last": 0, "starts": [0.5, 0.9], "doubtful": [false, true]}""", offsetSeconds: 0);

        Assert.Equal([false, true], result.Doubtful!);
    }

    [Fact]
    public void The_python_is_the_module_runner_or_the_one_beside_demucs_exe()
    {
        Assert.Equal(@"C:\Py\python.exe", DesktopVocalAligner.PythonOf(new DemucsCommand(@"C:\Py\python.exe", ["-m", "demucs"])));
        Assert.Null(DesktopVocalAligner.PythonOf(new DemucsCommand(@"C:\nowhere\demucs.exe", [])));
        Assert.Null(DesktopVocalAligner.PythonOf(null));
    }
}
