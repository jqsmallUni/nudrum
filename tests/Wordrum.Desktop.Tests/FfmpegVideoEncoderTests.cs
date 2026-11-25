using System.Diagnostics;
using System.Text.Json;
using Wordrum.Audio;
using Wordrum.Desktop.Platform;
using Wordrum.Export;

namespace Wordrum.Desktop.Tests;

public class FfmpegVideoEncoderTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("wordrum-export-test-").FullName;

    /// <summary>
    /// These run FFmpeg itself, so they need it installed. Without it they pass trivially (xUnit 2 has no runtime skip),
    /// and the argument and WAV tests below still check what would be sent.
    /// </summary>
    private static string? Ffmpeg => new FfmpegLocator(Path.Combine(Path.GetTempPath(), "wordrum-no-settings.json")).Find();

    private static DecodedAudio Tone(double seconds, int sampleRate = 8000)
    {
        var samples = new float[(int)(seconds * sampleRate) * 2];
        for (int i = 0; i < samples.Length / 2; i++)
            samples[2 * i] = samples[2 * i + 1] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / sampleRate);
        return new DecodedAudio(sampleRate, 2, samples);
    }

    private static async Task EncodeAsync(string ffmpeg, VideoEncodeSettings settings, string destination, int frames)
    {
        await using var encoder = new FfmpegVideoEncoder(ffmpeg);
        await encoder.BeginAsync(settings, destination);
        var pixels = new byte[settings.Width * settings.Height * 4];
        for (int n = 0; n < frames; n++)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (byte)(n * 8); pixels[i + 1] = 64; pixels[i + 2] = 200; pixels[i + 3] = 255;
            }
            await encoder.WriteFrameAsync(pixels);
        }
        await encoder.FinishAsync();
    }

    private static JsonElement Probe(string ffmpeg, string file)
    {
        string ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
        var start = new ProcessStartInfo(ffprobe) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in new[] { "-v", "error", "-count_frames", "-show_entries", "stream=codec_type,codec_name,width,height,nb_read_frames,pix_fmt:format=duration", "-of", "json", file })
            start.ArgumentList.Add(a);
        using Process process = Process.Start(start)!;
        string json = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return JsonDocument.Parse(json).RootElement;
    }

    [Fact]
    public async Task Encodes_h264_mp4_with_the_audio_range()
    {
        if (Ffmpeg is not { } ffmpeg)
            return;
        string file = Path.Combine(folder, "out.mp4");

        await EncodeAsync(ffmpeg, new VideoEncodeSettings(320, 180, 30, VideoFormat.H264Mp4, Tone(3), AudioStartSeconds: 1, DurationSeconds: 1), file, 30);

        JsonElement info = Probe(ffmpeg, file);
        JsonElement[] streams = [.. info.GetProperty("streams").EnumerateArray()];
        JsonElement video = streams.Single(s => s.GetProperty("codec_type").GetString() == "video");
        Assert.Equal("h264", video.GetProperty("codec_name").GetString());
        Assert.Equal(320, video.GetProperty("width").GetInt32());
        Assert.Equal("30", video.GetProperty("nb_read_frames").GetString());
        Assert.Contains(streams, s => s.GetProperty("codec_name").GetString() == "aac");
        double duration = double.Parse(info.GetProperty("format").GetProperty("duration").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(duration, 0.95, 1.1);
    }

    [Fact]
    public async Task Encodes_prores_4444_with_alpha()
    {
        if (Ffmpeg is not { } ffmpeg)
            return;
        string file = Path.Combine(folder, "out.mov");

        await EncodeAsync(ffmpeg, new VideoEncodeSettings(320, 180, 30, VideoFormat.ProRes4444Mov, DurationSeconds: 0.5), file, 15);

        JsonElement video = Probe(ffmpeg, file).GetProperty("streams").EnumerateArray().Single();
        Assert.Equal("prores", video.GetProperty("codec_name").GetString());
        Assert.StartsWith("yuva444", video.GetProperty("pix_fmt").GetString());
    }

    [Fact]
    public async Task A_failed_export_leaves_no_file()
    {
        if (Ffmpeg is not { } ffmpeg)
            return;
        string file = Path.Combine(folder, "partial.mp4");
        var encoder = new FfmpegVideoEncoder(ffmpeg);
        await encoder.BeginAsync(new VideoEncodeSettings(64, 64, 30, VideoFormat.H264Mp4, DurationSeconds: 1), file);
        await encoder.WriteFrameAsync(new byte[64 * 64 * 4]);

        await encoder.DisposeAsync(); // without FinishAsync: cancelled

        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Arguments_pipe_raw_bgra_and_cut_to_the_duration()
    {
        IReadOnlyList<string> args = FfmpegVideoEncoder.Arguments(
            new VideoEncodeSettings(1920, 1080, 60, VideoFormat.H264Mp4, DurationSeconds: 12.5), "a.wav", "out.mp4");

        string line = string.Join(' ', args);
        Assert.Contains("-f rawvideo -pix_fmt bgra -s 1920x1080 -framerate 60 -i pipe:0 -i a.wav", line);
        Assert.Contains("-c:v libx264", line);
        Assert.Contains("-c:a aac", line);
        Assert.Contains("-t 12.5", line);
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void Wav_slices_the_range_and_pads_with_silence()
    {
        var audio = new DecodedAudio(4, 1, [0.5f, 0.5f, 0.5f, 0.5f, 1f, 1f, 1f, 1f]); // 2 s at 4 Hz
        using var stream = new MemoryStream();

        WavWriter.Write(stream, audio, startSeconds: 1, durationSeconds: 2);

        byte[] bytes = stream.ToArray();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(44 + 8 * 2, bytes.Length);                    // 8 frames of 16-bit mono
        short[] samples = [.. Enumerable.Range(0, 8).Select(i => BitConverter.ToInt16(bytes, 44 + 2 * i))];
        Assert.Equal([32767, 32767, 32767, 32767, 0, 0, 0, 0], samples);
    }

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }
}
