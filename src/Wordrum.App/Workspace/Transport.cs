using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Audio;
using Wordrum.Core.Time;

namespace Wordrum.App.Workspace;

/// <summary>
/// Play, pause and seek. The audio output's clock is the master: <see cref="Refresh"/> copies it into
/// <see cref="PositionSeconds"/> once per frame while playing, and everything on screen follows that value.
/// </summary>
public sealed partial class Transport : ObservableObject, IDisposable
{
    private readonly IAudioOutput output;

    [ObservableProperty]
    private bool isPlaying;

    [ObservableProperty]
    private double positionSeconds;

    [ObservableProperty]
    private double durationSeconds;

    [ObservableProperty]
    private bool hasAudio;

    [ObservableProperty]
    private bool clicksEnabled;

    /// <summary>1 = 100 %. Up to 4 (400 %) so the click can cut through a loud mix.</summary>
    [ObservableProperty]
    private double clickVolume = 1.5;

    private TempoMap beatGrid = new();

    /// <summary>
    /// Raised with a message when the audio output fails (the device can't be opened, say), so it can be reported
    /// instead of taking the app down.
    /// </summary>
    public event EventHandler<string>? Failed;

    /// <summary>Runs an output call; an error stops playback and is reported through <see cref="Failed"/>.</summary>
    private void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            DebugOutput.WriteLine(e);
            try
            {
                output.Pause();
            }
            catch (Exception)
            {
                // already broken; nothing more to stop
            }
            Failed?.Invoke(this, $"Couldn't play: the audio output failed ({e.Message}). Check the output device (Windows sound settings) and press play again.");
        }
    }

    public Transport(IAudioOutput output)
    {
        this.output = output;
        output.ClickVolume = (float)ClickVolume;
        output.PlaybackEnded += (_, _) => Dispatcher.UIThread.Post(Refresh);
    }

    public void Load(DecodedAudio? audio)
    {
        output.Load(audio);
        HasAudio = audio is not null;
        DurationSeconds = audio?.DurationSeconds ?? 0;
        SetBeatGrid(beatGrid);
        Refresh();
    }

    /// <summary>
    /// Where playback should start instead of resuming, or null to resume. The Syllables page uses it to play from the
    /// selected note.
    /// </summary>
    public Func<double?>? PlayFrom { get; set; }

    [RelayCommand]
    public void TogglePlay()
    {
        if (!HasAudio)
            return;
        if (output.IsPlaying)
        {
            output.Pause();
        }
        else
        {
            Guarded(() =>
            {
                if (PlayFrom?.Invoke() is { } start)
                    output.Seek(Math.Clamp(start, 0, DurationSeconds));
                output.Play();
            });
        }
        Refresh();
    }

    public void Pause()
    {
        output.Pause();
        Refresh();
    }

    public void Seek(double seconds)
    {
        Guarded(() => output.Seek(Math.Clamp(seconds, 0, DurationSeconds)));
        Refresh();
    }

    public void Refresh()
    {
        IsPlaying = output.IsPlaying;
        PositionSeconds = output.PositionSeconds;
    }

    /// <summary>One click per beat from the first beat to the end of the audio, accented on downbeats.</summary>
    public void SetBeatGrid(TempoMap tempoMap)
    {
        beatGrid = tempoMap;
        output.SetClicks([.. tempoMap.Beats(0, tempoMap.BeatAtSeconds(DurationSeconds))
            .Select(beat => new Click(tempoMap.SecondsAtBeat(beat), tempoMap.BarAt(Tick.FromBeats(beat)).BeatInBar == 0))]);
    }

    partial void OnClicksEnabledChanged(bool value) => output.ClicksEnabled = value;

    partial void OnClickVolumeChanged(double value) => output.ClickVolume = (float)value;

    public void Dispose() => output.Dispose();
}
