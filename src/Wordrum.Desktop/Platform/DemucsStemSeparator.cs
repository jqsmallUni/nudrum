using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Platform.Storage;
using Wordrum.App.Platform;
using Wordrum.Audio;

namespace Wordrum.Desktop.Platform;

/// <summary>How to start Demucs: its own <c>demucs.exe</c>, or a Python with the package (<c>python -m demucs</c>).</summary>
public sealed record DemucsCommand(string Executable, IReadOnlyList<string> PrefixArguments)
{
    public override string ToString() => PrefixArguments.Count == 0 ? Executable : $"{Executable} {string.Join(' ', PrefixArguments)}";
}

/// <summary>
/// Finds Demucs (MIT licence; <c>pip install demucs</c>). It isn't bundled: the user installs it, or points Wordrum at
/// <c>demucs.exe</c> or the <c>python.exe</c> that has it, and the choice is remembered in the desktop settings.
/// Search order: the remembered path, Wordrum's own environment (<see cref="OwnEnvironment"/>), <c>demucs.exe</c> on PATH, then each Python install in the usual places
/// (<c>C:\Python3*</c>, <c>%LOCALAPPDATA%\Programs\Python</c>) with its <c>Scripts\demucs.exe</c>, or the package in its
/// own or the user's site-packages.
/// </summary>
public sealed class DemucsLocator(DesktopSettings? settings = null)
{
    private const string Key = "demucsPath";

    /// <summary>
    /// Wordrum's own Python environment for Demucs, <c>%LOCALAPPDATA%\Wordrum\demucs</c>: the recommended install, made
    /// with <c>python -m venv</c> and <c>pip install demucs soundfile</c>. It must be a python.org Python: the Microsoft
    /// Store one quietly redirects anything written under AppData into its own sandbox.
    /// </summary>
    public static string OwnEnvironment { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wordrum", "demucs");

    private readonly DesktopSettings settings = settings ?? new DesktopSettings();

    public DemucsCommand? Find()
    {
        if (settings.Get(Key) is { } remembered && FromPath(remembered) is { } chosen)
            return chosen;

        string own = Path.Combine(OwnEnvironment, "Scripts", "demucs.exe");
        if (File.Exists(own))
            return new DemucsCommand(own, []);

        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (FfmpegLocator.SafeCombine(folder.Trim('"'), "demucs.exe") is { } exe && File.Exists(exe))
                return new DemucsCommand(exe, []);
        }

        foreach (string python in PythonInstalls())
        {
            string home = Path.GetDirectoryName(python)!;
            string scripts = Path.Combine(home, "Scripts", "demucs.exe");
            if (File.Exists(scripts))
                return new DemucsCommand(scripts, []);
            string version = Path.GetFileName(home); // "Python313"
            string userSite = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python", version);
            if (File.Exists(Path.Combine(userSite, "Scripts", "demucs.exe")))
                return new DemucsCommand(Path.Combine(userSite, "Scripts", "demucs.exe"), []);
            if (Directory.Exists(Path.Combine(home, "Lib", "site-packages", "demucs")) || Directory.Exists(Path.Combine(userSite, "site-packages", "demucs")))
                return new DemucsCommand(python, ["-m", "demucs"]);
        }
        return null;
    }

    /// <summary>Remembers a user-chosen <c>demucs.exe</c> or <c>python.exe</c>. False when it isn't usable.</summary>
    public bool Remember(string path)
    {
        if (FromPath(path) is null)
            return false;
        settings.Set(Key, path);
        return true;
    }

    private static DemucsCommand? FromPath(string path)
    {
        if (!File.Exists(path))
            return null;
        return Path.GetFileName(path).StartsWith("python", StringComparison.OrdinalIgnoreCase)
            ? new DemucsCommand(path, ["-m", "demucs"])
            : new DemucsCommand(path, []);
    }

    private static IEnumerable<string> PythonInstalls()
    {
        var roots = new List<string>();
        string drive = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        roots.AddRange(SafeDirectories(drive, "Python3*"));
        roots.AddRange(SafeDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python"), "Python3*"));
        roots.AddRange(SafeDirectories(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Python3*"));
        // Newest first, so a fresh install wins over an old one.
        return roots.OrderByDescending(r => Path.GetFileName(r), StringComparer.OrdinalIgnoreCase)
            .Select(r => Path.Combine(r, "python.exe"))
            .Where(File.Exists);
    }

    private static IEnumerable<string> SafeDirectories(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder, pattern) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>
/// Separates stems by running Demucs (<c>htdemucs</c>, four stems in one pass; Wordrum keeps vocals and drums).
/// Progress comes from Demucs's progress bar. Takes roughly one to three minutes per song on a CPU, seconds on an
/// NVIDIA GPU with a CUDA build of PyTorch. The first run downloads the model (about 80 MB) into the user's cache.
/// </summary>
public sealed partial class DemucsStemSeparator(DemucsLocator locator) : IStemSeparator
{
    public const string Model = "htdemucs";

    private DemucsCommand? command = locator.Find();

    public string Name => "Demucs";

    public bool IsAvailable => command is not null;

    public string Status => command is not null
        ? $"Demucs: {command}"
        : @"Demucs wasn't found. Install it from a terminal with a python.org Python (not the Microsoft Store one): 'python -m venv %LOCALAPPDATA%\Wordrum\demucs', then '%LOCALAPPDATA%\Wordrum\demucs\Scripts\pip install demucs soundfile', and restart Wordrum. Or choose demucs.exe or python.exe with Locate Demucs.";

    public async Task<SeparatedStems> SeparateAsync(DecodedAudio mix, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        DemucsCommand run = command ?? throw new InvalidOperationException(Status);
        string folder = Path.Combine(Path.GetTempPath(), "wordrum-stems-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string input = Path.Combine(folder, "mix.wav");
            await using (FileStream file = File.Create(input))
                WavWriter.Write(file, mix, 0, mix.DurationSeconds);

            string output = Path.Combine(folder, "out");
            var start = new ProcessStartInfo(run.Executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            };
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            foreach (string argument in Arguments(run, output, input))
                start.ArgumentList.Add(argument);

            using Process process = Process.Start(start) ?? throw new IOException($"Couldn't start {run}.");
            var log = new StringBuilder();
            using CancellationTokenRegistration kill = cancellationToken.Register(() =>
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            });
            Task errors = ReadProgressAsync(process.StandardError, progress, log);
            Task outputText = ReadProgressAsync(process.StandardOutput, progress, log);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(errors, outputText);
            cancellationToken.ThrowIfCancellationRequested();

            string stems = Path.Combine(output, Model);
            string vocals = Path.Combine(stems, "vocals.wav"), drums = Path.Combine(stems, "drums.wav");
            if (process.ExitCode != 0 || !File.Exists(vocals) || !File.Exists(drums))
            {
                string tail = string.Join(" ", log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(3));
                throw new IOException($"Demucs failed (exit code {process.ExitCode}). {tail}");
            }
            progress?.Report(1);
            return new SeparatedStems(folder, vocals, drums);
        }
        catch
        {
            new SeparatedStems(folder, "", "").Dispose();
            throw;
        }
    }

    internal static IReadOnlyList<string> Arguments(DemucsCommand command, string outputFolder, string input) =>
        [.. command.PrefixArguments, "-n", Model, "-o", outputFolder, "--filename", "{stem}.{ext}", input];

    public async Task<bool> LocateAsync(IStorageProvider storageProvider)
    {
        IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Locate demucs.exe (or the python.exe that has Demucs)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Demucs or Python") { Patterns = ["demucs.exe", "python*.exe"] }]
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null || !locator.Remember(path))
            return false;
        command = locator.Find();
        return command is not null;
    }

    /// <summary>
    /// Reads a stream whose progress bar redraws with carriage returns (tqdm), reporting each "NN%" it sees and keeping
    /// the text for error messages.
    /// </summary>
    internal static async Task ReadProgressAsync(TextReader reader, IProgress<double>? progress, StringBuilder log)
    {
        var buffer = new char[1024];
        var line = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                char c = buffer[i];
                if (c is '\r' or '\n')
                {
                    Flush(line, progress, log);
                    continue;
                }
                line.Append(c);
            }
        }
        Flush(line, progress, log);
    }

    private static void Flush(StringBuilder line, IProgress<double>? progress, StringBuilder log)
    {
        if (line.Length == 0)
            return;
        string text = line.ToString();
        line.Clear();
        if (Percent().Match(text) is { Success: true } match && double.TryParse(match.Groups[1].Value, out double percent))
            progress?.Report(Math.Clamp(percent / 100, 0, 1));
        else
            lock (log)
                log.AppendLine(text);
    }

    [GeneratedRegex(@"(\d{1,3})%\|")]
    private static partial Regex Percent();
}
