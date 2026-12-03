using System.Diagnostics;
using System.Text;
using Wordrum.Audio;
using Wordrum.Export;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Encodes by piping raw BGRA frames into <c>ffmpeg</c>'s stdin (Docs/PLAN.md §9). The audio for the range is written
/// to a temporary WAV first and muxed in. H.264 <c>.mp4</c> (yuv420p, AAC audio) or ProRes 4444 <c>.mov</c> (with
/// alpha, PCM audio).
/// </summary>
public sealed class FfmpegVideoEncoder(string ffmpegPath) : IVideoEncoder
{
    private const int StderrLimit = 64 * 1024;

    private Process? process;
    private Stream? input;
    private Task? stderrPump;
    private readonly StringBuilder stderr = new();
    private string? audioFile;
    private string? destination;
    private bool finished;

    public IReadOnlySet<VideoFormat> SupportedFormats { get; } = new HashSet<VideoFormat> { VideoFormat.H264Mp4, VideoFormat.ProRes4444Mov };

    public async Task BeginAsync(VideoEncodeSettings settings, string destination, CancellationToken cancellationToken = default)
    {
        if (process is not null)
            throw new InvalidOperationException("This encoder has already started.");
        if (settings.Format == VideoFormat.H264Mp4 && (settings.Width % 2 != 0 || settings.Height % 2 != 0))
            throw new ArgumentException("H.264 needs an even width and height.", nameof(settings));

        this.destination = destination;
        if (settings.Audio is { } audio && settings.DurationSeconds > 0)
        {
            audioFile = Path.Combine(Path.GetTempPath(), $"wordrum-export-{Guid.NewGuid():N}.wav");
            await using FileStream wav = File.Create(audioFile);
            WavWriter.Write(wav, audio, settings.AudioStartSeconds, settings.DurationSeconds);
        }

        var start = new ProcessStartInfo(ffmpegPath)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in Arguments(settings, audioFile, destination))
            start.ArgumentList.Add(argument);

        process = Process.Start(start) ?? throw new IOException($"Couldn't start {ffmpegPath}.");
        input = process.StandardInput.BaseStream;
        stderrPump = PumpStderrAsync(process);
        _ = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
    }

    internal static IReadOnlyList<string> Arguments(VideoEncodeSettings settings, string? audioFile, string destination)
    {
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
            "-f", "rawvideo", "-pix_fmt", "bgra",
            "-s", $"{settings.Width}x{settings.Height}",
            "-framerate", settings.FramesPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-i", "pipe:0"
        };
        if (audioFile is not null)
            args.AddRange(["-i", audioFile]);

        args.AddRange(["-map", "0:v"]);
        if (audioFile is not null)
            args.AddRange(["-map", "1:a"]);

        if (settings.Format == VideoFormat.ProRes4444Mov)
        {
            args.AddRange(["-c:v", "prores_ks", "-profile:v", "4444", "-pix_fmt", "yuva444p10le", "-vendor", "apl0"]);
            if (audioFile is not null)
                args.AddRange(["-c:a", "pcm_s16le"]);
        }
        else
        {
            args.AddRange(["-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p", "-movflags", "+faststart"]);
            if (audioFile is not null)
                args.AddRange(["-c:a", "aac", "-b:a", "192k"]);
        }

        if (settings.DurationSeconds > 0)
            args.AddRange(["-t", settings.DurationSeconds.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)]);
        args.Add(destination);
        return args;
    }

    public async ValueTask WriteFrameAsync(ReadOnlyMemory<byte> bgraPixels, CancellationToken cancellationToken = default)
    {
        if (input is null)
            throw new InvalidOperationException("Call BeginAsync first.");
        try
        {
            await input.WriteAsync(bgraPixels, cancellationToken);
        }
        catch (IOException e)
        {
            throw new IOException($"FFmpeg stopped accepting frames: {await ErrorTextAsync()}", e);
        }
    }

    public async Task FinishAsync(CancellationToken cancellationToken = default)
    {
        if (process is null || input is null)
            throw new InvalidOperationException("Call BeginAsync first.");
        await input.FlushAsync(cancellationToken);
        input.Close();
        await process.WaitForExitAsync(cancellationToken);
        if (stderrPump is not null)
            await stderrPump;
        if (process.ExitCode != 0)
            throw new IOException($"FFmpeg failed (exit code {process.ExitCode}): {await ErrorTextAsync()}");
        finished = true;
    }

    private async Task PumpStderrAsync(Process ffmpeg)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await ffmpeg.StandardError.ReadAsync(buffer)) > 0)
        {
            lock (stderr)
            {
                if (stderr.Length < StderrLimit)
                    stderr.Append(buffer, 0, read);
            }
        }
    }

    private async Task<string> ErrorTextAsync()
    {
        if (process is { HasExited: false })
        {
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (TimeoutException) { }
        }
        lock (stderr)
        {
            string text = stderr.ToString().Trim();
            return text.Length == 0 ? "no details." : text;
        }
    }

    /// <summary>Stops FFmpeg if the export didn't finish, and removes the partial file and the temporary audio.</summary>
    public async ValueTask DisposeAsync()
    {
        if (process is not null)
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
            }
            process.Dispose();
        }
        TryDelete(audioFile);
        if (!finished)
            TryDelete(destination);
    }

    /// <summary>Deletes a file, retrying briefly: Windows can keep it locked for a moment after FFmpeg is killed.</summary>
    private static void TryDelete(string? path)
    {
        for (int attempt = 0; attempt < 20 && path is not null && File.Exists(path); attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
