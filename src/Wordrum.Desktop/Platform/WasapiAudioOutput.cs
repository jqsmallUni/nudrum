using NAudio.Wave;
using Wordrum.App;
using Wordrum.Audio;

namespace Wordrum.Desktop.Platform;

/// <summary>
/// Plays through WASAPI in shared mode. The position comes from the device's own playback clock
/// (<see cref="WasapiOut.GetPosition"/>), so it reflects what is actually audible, not what has been buffered.
/// One device is kept for the whole song. A seek stops it (which drops queued audio and resets its clock to zero),
/// moves the read position and restarts it: about 20 ms, where recreating the device took 550–770 ms.
/// </summary>
public sealed class WasapiAudioOutput : IAudioOutput
{
    private const int LatencyMilliseconds = 60;

    private readonly object sync = new();
    private BufferSampleProvider? provider;
    private WasapiOut? device;
    private double baseSeconds;

    public bool IsPlaying
    {
        get
        {
            lock (sync)
                return device?.PlaybackState == PlaybackState.Playing;
        }
    }

    public double PositionSeconds
    {
        get
        {
            lock (sync)
            {
                if (provider is null)
                    return 0;
                if (device is null)
                    return baseSeconds;

                double played = (double)device.GetPosition() / device.OutputWaveFormat.AverageBytesPerSecond;
                return Math.Min(baseSeconds + played, provider.DurationSeconds);
            }
        }
    }

    public bool ClicksEnabled
    {
        get => provider?.ClicksEnabled ?? clicksEnabled;
        set
        {
            clicksEnabled = value;
            if (provider is not null)
                provider.ClicksEnabled = value;
        }
    }

    public float ClickVolume
    {
        get => clickVolume;
        set
        {
            clickVolume = value;
            if (provider is not null)
                provider.ClickVolume = value;
        }
    }

    private bool clicksEnabled;
    private float clickVolume = 1f;
    private IReadOnlyList<Click> clicks = [];

    public event EventHandler? PlaybackEnded;

    public void Load(DecodedAudio? audio)
    {
        lock (sync)
        {
            DisposeDevice();
            baseSeconds = 0;
            provider = audio is null ? null : new BufferSampleProvider(audio) { ClicksEnabled = clicksEnabled, ClickVolume = clickVolume, Clicks = clicks };
        }
    }

    public void Play()
    {
        lock (sync)
        {
            if (provider is null || device?.PlaybackState == PlaybackState.Playing)
                return;

            if (baseSeconds >= provider.DurationSeconds)
                SeekLocked(0);

            // Opening the device fails now and then (AUDCLNT_E_ENDPOINT_CREATE_FAILED, 0x8889000F) when the default
            // output has just changed or is busy, such as Bluetooth headphones connecting: one retry on a fresh device
            // usually gets it. If not, the error goes to the caller (Transport reports it instead of crashing).
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    device ??= CreateDevice(provider);
                    device.Play();
                    return;
                }
                catch (Exception e) when (attempt == 1 && e is System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    DebugOutput.WriteLine($"Opening the audio output failed, trying again: {e.Message}");
                    DisposeDevice();
                    Thread.Sleep(150);
                }
                catch
                {
                    DisposeDevice();
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Stops at the current position. A plain WASAPI pause leaves audio queued and its clock then drifts about
    /// one buffer (~70 ms) forward, so this flushes like a seek and remembers exactly where playback stopped.
    /// </summary>
    public void Pause()
    {
        lock (sync)
        {
            if (provider is not null && device?.PlaybackState == PlaybackState.Playing)
                SeekLocked(PositionSeconds);
        }
    }

    public void Seek(double seconds)
    {
        lock (sync)
        {
            if (provider is null)
                return;

            bool wasPlaying = device?.PlaybackState == PlaybackState.Playing;
            SeekLocked(seconds);
            if (wasPlaying)
                Play();
        }
    }

    public void SetClicks(IReadOnlyList<Click> newClicks)
    {
        clicks = newClicks;
        if (provider is not null)
            provider.Clicks = newClicks;
    }

    public void Dispose()
    {
        lock (sync)
        {
            DisposeDevice();
            provider = null;
        }
    }

    private void SeekLocked(double seconds)
    {
        device?.Stop();
        baseSeconds = Math.Clamp(seconds, 0, provider!.DurationSeconds);
        provider.SeekToSeconds(baseSeconds);
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        bool stopped;
        lock (sync)
        {
            // Seeks stop the device too, which also raises this event; only the end of the audio or an error counts.
            stopped = ReferenceEquals(sender, device) && provider is not null && (provider.IsAtEnd || e.Exception is not null);
            if (stopped && e.Exception is not null)
            {
                baseSeconds = PositionSeconds;
                DisposeDevice(); // the next Play starts on a fresh device
            }
            else if (stopped)
            {
                baseSeconds = provider!.DurationSeconds; // a stopped device reports position 0
            }
        }

        if (e.Exception is not null)
            DebugOutput.WriteLine($"Playback stopped by an error: {e.Exception}");
        if (stopped)
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
    }

    private WasapiOut CreateDevice(BufferSampleProvider source)
    {
        var created = new WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared, LatencyMilliseconds);
        try
        {
            created.Init(source);
        }
        catch
        {
            created.Dispose();
            throw;
        }
        created.PlaybackStopped += OnPlaybackStopped;
        return created;
    }

    private void DisposeDevice()
    {
        if (device is null)
            return;
        WasapiOut old = device;
        device = null;
        old.PlaybackStopped -= OnPlaybackStopped;
        old.Dispose();
    }

    /// <summary>Reads from the decoded buffer and mixes in clicks. Called on NAudio's playback thread.</summary>
    internal sealed class BufferSampleProvider(DecodedAudio audio) : ISampleProvider
    {
        private readonly ClickSynth clickSynth = new(audio.SampleRate);
        private float[] scratch = [];
        private long frame;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(audio.SampleRate, audio.Channels);

        public double DurationSeconds => audio.DurationSeconds;

        public bool IsAtEnd => Interlocked.Read(ref frame) >= audio.FrameCount;

        public volatile bool ClicksEnabled;

        public float ClickVolume
        {
            get => clickSynth.Gain;
            set => clickSynth.Gain = value;
        }

        public IReadOnlyList<Click> Clicks
        {
            get => Volatile.Read(ref clicks);
            set => Volatile.Write(ref clicks, value);
        }

        private IReadOnlyList<Click> clicks = [];

        public void SeekToSeconds(double seconds) => Interlocked.Exchange(ref frame, (long)(seconds * audio.SampleRate));

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = audio.Channels;
            long start = Interlocked.Read(ref frame);
            long available = Math.Max(0, audio.FrameCount - start);
            int frames = (int)Math.Min(count / channels, available);
            if (frames == 0)
                return 0;

            // NAudio passes a byte[] disguised as float[] (its WaveBuffer trick), so Array.Copy and AsSpan on
            // `buffer` would throw or overrun. Work in a real float[] and copy element by element, as NAudio does.
            int sampleCount = frames * channels;
            if (scratch.Length < sampleCount)
                scratch = new float[sampleCount];
            Array.Copy(audio.Samples, start * channels, scratch, 0, sampleCount);
            if (ClicksEnabled)
            {
                clickSynth.Mix(scratch.AsSpan(0, sampleCount), channels, start, Clicks);
                for (int i = 0; i < sampleCount; i++)
                    scratch[i] = Math.Clamp(scratch[i], -1f, 1f); // a loud click on a loud song must not wrap
            }
            for (int i = 0; i < sampleCount; i++)
                buffer[offset + i] = scratch[i];

            Interlocked.Add(ref frame, frames);
            return sampleCount;
        }
    }
}
