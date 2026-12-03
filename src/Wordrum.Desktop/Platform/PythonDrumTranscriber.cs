using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Wordrum.Analysis.Drums;
using Wordrum.App.Platform;
using Wordrum.Audio;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// A trained drum-transcription model, run by <c>Scripts\transcribe_drums.py</c> with the Python environment Demucs is
/// installed in (it already has PyTorch). One instance per model; the script holds the models by id, so adding one
/// (a commercially licensed model, or one trained on trap drums) is a new entry there plus a new
/// <see cref="DrumTranscriberInfo"/> here. Hits are cached per audio file and model, so detecting again (after
/// changing the grid, say) is instant.
/// </summary>
public sealed class PythonDrumTranscriber(DemucsLocator locator, PythonDrumTranscriber.Model model) : IDrumTranscriber
{
    public const string ScriptName = "transcribe_drums.py";

    /// <summary>A model the script knows: its id there, the package its environment needs, and what to show the user.</summary>
    /// <param name="Package">The import package's folder under site-packages, to tell whether it's installed; null to skip the check.</param>
    /// <param name="Version">Bump when the model or its peak picking changes, so cached hits are recomputed.</param>
    public sealed record Model(DrumTranscriberInfo Info, string? Package, string InstallCommand, int Version);

    /// <summary>
    /// ADTOF (Zehren et al.), trained on 359 hours of real music: kick, snare, hi-hat, toms and cymbals. Its weights are
    /// CC BY-NC-SA 4.0, so it may not be used in anything sold; ADTOF-pytorch (the port it runs through) states no
    /// licence.
    /// </summary>
    public static readonly Model Adtof = new(
        new DrumTranscriberInfo(
            "adtof",
            "ADTOF (trained model)",
            "A neural network trained on 359 hours of real music (Zehren et al.). Finds kicks, snares, hi-hats, toms and cymbals, in a stem or a mix. Mostly rock and pop in training, so trap 808s and claps may still be missed.",
            "CC BY-NC-SA 4.0: not for commercial use",
            CommercialUseAllowed: false,
            ReportsProgress: false),
        Package: "adtof_pytorch",
        InstallCommand: "-m pip install librosa pretty_midi git+https://github.com/xavriley/ADTOF-pytorch",
        Version: 1);

    private readonly string? python = DesktopVocalAligner.PythonOf(locator.Find());

    private static string Script => Path.Combine(AppContext.BaseDirectory, "Scripts", ScriptName);

    public DrumTranscriberInfo Info => model.Info;

    public bool FollowPatternByDefault => false;

    public bool IsAvailable => python is not null && File.Exists(Script) && IsInstalled;

    public string Status => python is null
        ? $"{Info.Name} runs in the Python environment Demucs is installed in. Install Demucs first (Project page, Stems)."
        : !File.Exists(Script) ? $"The drum transcription script is missing: {Script}"
        : !IsInstalled ? $"{Info.Name} isn't installed. In PowerShell, run: & \"{python}\" {model.InstallCommand}"
        : $"Runs in {python}";

    /// <summary>Whether the model's package is in the environment (a venv's Lib\site-packages); assumed so when that can't be told.</summary>
    private bool IsInstalled
    {
        get
        {
            if (model.Package is null || python is null)
                return true;
            string sitePackages = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(python)!) ?? "", "Lib", "site-packages");
            return !Directory.Exists(sitePackages) || Directory.Exists(Path.Combine(sitePackages, model.Package));
        }
    }

    public async Task<IReadOnlyList<DetectedHit>> TranscribeAsync(DecodedAudio audio, DrumTranscriptionContext context,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        string exe = python ?? throw new InvalidOperationException(Status);
        CacheKey? key = context.Cache is null ? null : KeyFor(context.ContentHash, audio, model);
        if (key is { } hit && await context.Cache!.TryReadAsync(hit, cancellationToken) is { } bytes && FromCacheBlob(bytes) is { } cached)
        {
            progress?.Report(1);
            return cached;
        }

        string folder = Path.Combine(Path.GetTempPath(), "wordrum-drums-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string wav = Path.Combine(folder, "audio.wav");
            await using (FileStream file = File.Create(wav))
                WavWriter.Write(file, audio, 0, audio.DurationSeconds);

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
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new Dictionary<string, string> { ["audio"] = wav, ["model"] = Info.Id }));
            process.StandardInput.Close();
            Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            string output = LastJsonLine(await process.StandardOutput.ReadToEndAsync(CancellationToken.None));
            await process.WaitForExitAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                if (ErrorOf(output) is { } message)
                    throw new IOException(message);
                string tail = string.Join(" ", (await errors).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(2));
                throw new IOException($"{Info.Name} failed (exit code {process.ExitCode}). {tail}");
            }

            IReadOnlyList<DetectedHit> hits = Parse(output);
            if (key is { } miss)
                await context.Cache!.WriteAsync(miss, ToCacheBlob(hits), CancellationToken.None);
            progress?.Report(1);
            return hits;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    internal static CacheKey? KeyFor(string? contentHash, DecodedAudio audio, Model model) =>
        CacheKey.InputsOf(contentHash) is { } inputs
            ? new CacheKey("drumhits", inputs, CacheKey.HashOf(FormattableString.Invariant($"{model.Info.Id}|{audio.SampleRate}|{audio.Channels}|{audio.FrameCount}")), model.Version)
            : null;

    /// <summary>The answer: the last line that is a JSON object, in case a model printed something before it.</summary>
    internal static string LastJsonLine(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault(l => l.StartsWith('{')) ?? output;

    private static string? ErrorOf(string output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            return document.RootElement.TryGetProperty("error", out JsonElement error) ? error.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The script's hits, with velocity from the model's confidence: each drum's confident hits (its 90th percentile)
    /// are 1, the rest scaled down, at least 0.2. Unknown drum names are skipped.
    /// </summary>
    internal static IReadOnlyList<DetectedHit> Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        var raw = new List<(double Seconds, DetectedDrum Drum, double Strength)>();
        foreach (JsonElement row in document.RootElement.GetProperty("hits").EnumerateArray())
        {
            if (DrumOf(row[1].GetString()) is { } drum)
                raw.Add((row[0].GetDouble(), drum, row[2].GetDouble()));
        }
        var hits = new List<DetectedHit>(raw.Count);
        foreach (var group in raw.GroupBy(h => h.Drum))
        {
            double[] strengths = [.. group.Select(h => h.Strength).Order()];
            double loud = Math.Max(strengths[(int)Math.Ceiling(0.9 * (strengths.Length - 1))], 1e-9);
            hits.AddRange(group.Select(h => new DetectedHit(h.Seconds, h.Drum, (float)Math.Clamp(h.Strength / loud, 0.2, 1))));
        }
        hits.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Drum.CompareTo(b.Drum));
        return hits;
    }

    private static DetectedDrum? DrumOf(string? name) => name switch
    {
        "kick" => DetectedDrum.Kick,
        "snare" => DetectedDrum.Snare,
        "hihat" => DetectedDrum.HiHat,
        "tom" => DetectedDrum.Tom,
        "cymbal" => DetectedDrum.Cymbal,
        "clap" => DetectedDrum.Clap,
        _ => null
    };

    internal static byte[] ToCacheBlob(IReadOnlyList<DetectedHit> hits) =>
        CacheBlob.Write([], [[.. hits.Select(h => (float)h.Seconds)], [.. hits.Select(h => (float)h.Drum)], [.. hits.Select(h => h.Velocity)]]);

    internal static IReadOnlyList<DetectedHit>? FromCacheBlob(ReadOnlySpan<byte> bytes) =>
        CacheBlob.Read(bytes) is (_, { Length: 3 } arrays) && arrays[0].Length == arrays[1].Length && arrays[1].Length == arrays[2].Length
            ? [.. Enumerable.Range(0, arrays[0].Length).Select(i => new DetectedHit(arrays[0][i], (DetectedDrum)(int)arrays[1][i], arrays[2][i]))]
            : null;
}
