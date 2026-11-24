namespace Wordrum.App.Controls.Timeline;

/// <summary>The visible slice of the song: where it starts and how zoomed in it is. Shared by every lane.</summary>
public sealed class TimelineViewport
{
    public const double MinPixelsPerSecond = 2;
    public const double MaxPixelsPerSecond = 4000;

    public double StartSeconds { get; private set; }

    public double PixelsPerSecond { get; private set; } = 100;

    public event EventHandler? Changed;

    public double ToX(double seconds) => (seconds - StartSeconds) * PixelsPerSecond;

    public double ToSeconds(double x) => StartSeconds + x / PixelsPerSecond;

    public void ScrollTo(double startSeconds)
    {
        double clamped = Math.Max(0, startSeconds);
        if (clamped == StartSeconds)
            return;
        StartSeconds = clamped;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ScrollByPixels(double dx) => ScrollTo(StartSeconds + dx / PixelsPerSecond);

    /// <summary>Zooms so the time under <paramref name="x"/> stays put.</summary>
    public void ZoomAt(double x, double factor)
    {
        double anchor = ToSeconds(x);
        PixelsPerSecond = Math.Clamp(PixelsPerSecond * factor, MinPixelsPerSecond, MaxPixelsPerSecond);
        StartSeconds = Math.Max(0, anchor - x / PixelsPerSecond);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Fit(double durationSeconds, double width)
    {
        if (durationSeconds <= 0 || width <= 0)
            return;
        PixelsPerSecond = Math.Clamp(width / durationSeconds, MinPixelsPerSecond, MaxPixelsPerSecond);
        StartSeconds = 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Pages the view forward (or back) when the playhead leaves it.</summary>
    public void Follow(double seconds, double width)
    {
        double x = ToX(seconds);
        if (x < 0 || x > width * 0.9)
            ScrollTo(seconds - width * 0.1 / PixelsPerSecond);
    }
}
