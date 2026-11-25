using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using Wordrum.Audio;

namespace Wordrum.Browser.Platform;

/// <summary>Calls into wwwroot/wordrum-audio.js.</summary>
internal static partial class WebAudio
{
    public const string ModuleName = "wordrum-audio";

    [JSImport("decode", ModuleName)]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static partial Task<int> Decode([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] data);

    [JSImport("info", ModuleName)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static partial double[] Info(int id);

    [JSImport("interleaved", ModuleName)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static partial byte[] Interleaved(int id);

    [JSImport("load", ModuleName)]
    public static partial void Load([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] interleaved, int channels, int sampleRate);

    [JSImport("play", ModuleName)]
    public static partial void Play(double offset);

    [JSImport("pause", ModuleName)]
    public static partial double Pause();

    [JSImport("isPlaying", ModuleName)]
    public static partial bool IsPlaying();

    [JSImport("position", ModuleName)]
    public static partial double Position();

    [JSImport("seek", ModuleName)]
    public static partial void Seek(double seconds);
}

/// <summary>Decodes with the browser's <c>decodeAudioData</c>, which reads whatever formats the browser plays.</summary>
internal sealed class WebAudioDecoder : IAudioDecoder
{
    public async Task<DecodedAudio> DecodeAsync(Stream source, string? fileNameHint = null, CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        await source.CopyToAsync(copy, cancellationToken);
        int id = await WebAudio.Decode(copy.ToArray());
        double[] info = WebAudio.Info(id);
        byte[] bytes = WebAudio.Interleaved(id);
        float[] samples = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
        return new DecodedAudio((int)info[0], (int)info[1], samples);
    }
}

/// <summary>
/// Plays through an <c>AudioContext</c>; its clock is the master. The metronome isn't mixed in here yet, so
/// <see cref="ClicksEnabled"/> has no effect in the browser.
/// </summary>
internal sealed class WebAudioOutput : IAudioOutput
{
    private bool wasPlaying;

    public bool IsPlaying
    {
        get
        {
            bool playing = WebAudio.IsPlaying();
            if (wasPlaying && !playing)
            {
                wasPlaying = false;
                PlaybackEnded?.Invoke(this, EventArgs.Empty);
            }
            return playing;
        }
    }

    public double PositionSeconds => WebAudio.Position();

    public bool ClicksEnabled { get; set; }

    public float ClickVolume { get; set; } = 1f;

    public event EventHandler? PlaybackEnded;

    public void Load(DecodedAudio? audio)
    {
        wasPlaying = false;
        if (audio is null)
        {
            WebAudio.Load([], 0, 44100);
            return;
        }
        WebAudio.Load(MemoryMarshal.AsBytes(audio.Samples.AsSpan()).ToArray(), audio.Channels, audio.SampleRate);
    }

    public void Play()
    {
        WebAudio.Play(WebAudio.Position());
        wasPlaying = true;
    }

    public void Pause()
    {
        WebAudio.Pause();
        wasPlaying = false;
    }

    public void Seek(double seconds) => WebAudio.Seek(seconds);

    public void SetClicks(IReadOnlyList<Click> clicks) { }

    public void Dispose() { }
}
