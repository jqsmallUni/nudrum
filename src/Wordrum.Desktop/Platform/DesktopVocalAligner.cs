using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Wordrum.App.Platform;
using Wordrum.Audio;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Forced alignment of syllables to a vocal, run by <c>Scripts\align_syllables.py</c> with the Python environment
/// Demucs is installed in (it already has PyTorch and torchaudio). The script uses torchaudio's wav2vec2 English model
/// (downloaded on first use, about 360 MB) and <c>forced_align</c>: each syllable starts where its first letter does.
/// Against the user's hand-timed Transcriber verses, on Demucs vocal stems, its median error was 38 ms, with 89% of
/// syllables within 100 ms.
/// </summary>
public sealed class DesktopVocalAligner(DemucsLocator locator) : IVocalAligner
{
    public const string ScriptName = "align_syllables.py";

    private readonly string? python = PythonOf(locator.Find());

    private static string Script => Path.Combine(AppContext.BaseDirectory, "Scripts", ScriptName);

    public bool IsAvailable => python is not null && File.Exists(Script);

    public string Status => python is null
        ? "Syllable alignment runs in the Python environment Demucs is installed in. Install Demucs first (Project page, Stems)."
        : File.Exists(Script) ? $"Aligner: {python}" : $"The alignment script is missing: {Script}";

    public async Task<VocalAlignment> AlignAsync(DecodedAudio vocal, double fromSeconds, double toSeconds,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> lines, IReadOnlyList<int> firstLines, IReadOnlyList<int> lastLines,
        CancellationToken cancellationToken = default)
    {
        string exe = python ?? throw new InvalidOperationException(Status);
        string folder = Path.Combine(Path.GetTempPath(), "wordrum-align-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // Only the window goes to the aligner; times come back relative to it.
            double from = Math.Max(0, fromSeconds), to = Math.Min(vocal.DurationSeconds, toSeconds);
            string wav = Path.Combine(folder, "vocal.wav");
            await using (FileStream file = File.Create(wav))
                WavWriter.Write(file, vocal, from, to - from);

            string request = JsonSerializer.Serialize(new Request(wav, 0, to - from, lines, firstLines, lastLines), RequestContext.Default.Request);
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            start.ArgumentList.Add(Script);
            using Process process = Process.Start(start) ?? throw new IOException($"Couldn't start {exe}.");
            using CancellationTokenRegistration kill = cancellationToken.Register(() =>
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            });
            await process.StandardInput.WriteAsync(request);
            process.StandardInput.Close();
            Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            string output = await process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                string tail = string.Join(" ", (await errors).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(2));
                throw new IOException($"Alignment failed (exit code {process.ExitCode}). {tail}");
            }
            return Parse(output, from);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>The script's answer, with its start times shifted back to the vocal's time.</summary>
    internal static VocalAlignment Parse(string json, double offsetSeconds)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        return new VocalAlignment(
            root.GetProperty("first").GetInt32(),
            root.GetProperty("last").GetInt32(),
            [.. root.GetProperty("starts").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetDouble() + offsetSeconds : (double?)null)]);
    }

    /// <summary>The Python that runs Demucs: the one named in a <c>python -m demucs</c> command, or the one beside a venv's <c>demucs.exe</c>.</summary>
    internal static string? PythonOf(DemucsCommand? command)
    {
        if (command is null)
            return null;
        if (command.PrefixArguments.Count > 0)
            return command.Executable;
        string beside = Path.Combine(Path.GetDirectoryName(command.Executable) ?? "", "python.exe");
        return File.Exists(beside) ? beside : null;
    }

    internal sealed record Request(string audio, double from, double to, IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> lines,
        IReadOnlyList<int> first, IReadOnlyList<int> last);
}

[System.Text.Json.Serialization.JsonSerializable(typeof(DesktopVocalAligner.Request))]
internal sealed partial class RequestContext : System.Text.Json.Serialization.JsonSerializerContext;
