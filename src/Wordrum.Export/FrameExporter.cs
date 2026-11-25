using System.Runtime.InteropServices;
using SkiaSharp;
using Wordrum.Audio;
using Wordrum.Layout.Scene;
using Wordrum.Rendering;

namespace Wordrum.Export;

/// <summary>What to export. Times are seconds on the audio's clock; the size keeps the canvas's aspect ratio.</summary>
public sealed record ExportRequest
{
    public double StartSeconds { get; init; }
    public double EndSeconds { get; init; }
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int FramesPerSecond { get; init; } = 30;
    public VideoFormat Format { get; init; } = VideoFormat.H264Mp4;

    /// <summary>Muxed in for the range when set.</summary>
    public DecodedAudio? Audio { get; init; }

    public PaintOptions Paint { get; init; } = PaintOptions.Default;

    public int FrameCount => Math.Max(0, (int)Math.Ceiling((EndSeconds - StartSeconds) * FramesPerSecond - 1e-9));

    /// <summary>The video's length: a whole number of frames, so the last (partial) frame isn't cut off.</summary>
    public double DurationSeconds => (double)FrameCount / FramesPerSecond;

    /// <summary>Frame <paramref name="index"/>'s time: <c>start + n / fps</c>, so every export of a range samples the same instants.</summary>
    public double FrameTime(int index) => StartSeconds + (double)index / FramesPerSecond;
}

public readonly record struct ExportProgress(int Frame, int FrameCount)
{
    public double Fraction => FrameCount == 0 ? 1 : (double)Frame / FrameCount;
}

/// <summary>
/// The export frame loop (Docs/PLAN.md §9): for each frame, evaluate the scene at <c>start + n / fps</c>, paint it
/// offscreen at the output size with the same code as the preview, and hand the pixels to the encoder.
/// </summary>
public static class FrameExporter
{
    /// <summary>
    /// The output size for a canvas scaled so its shorter side is <paramref name="shortSide"/> pixels, rounded to
    /// even numbers (H.264 needs them).
    /// </summary>
    public static (int Width, int Height) SizeFor(float canvasWidth, float canvasHeight, int shortSide)
    {
        double scale = shortSide / Math.Min(canvasWidth, canvasHeight);
        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
        return (Even(canvasWidth * scale), Even(canvasHeight * scale));
    }

    public static async Task ExportAsync(
        CompiledScene scene,
        ExportRequest request,
        IVideoEncoder encoder,
        string destination,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (request.EndSeconds <= request.StartSeconds)
            throw new ArgumentException("The export range is empty: its end must come after its start.", nameof(request));
        if (!encoder.SupportedFormats.Contains(request.Format))
            throw new NotSupportedException($"This encoder can't write {request.Format}.");

        await encoder.BeginAsync(new VideoEncodeSettings(
            request.Width, request.Height, request.FramesPerSecond, request.Format,
            request.Audio, request.StartSeconds, request.DurationSeconds), destination, cancellationToken);

        var info = new SKImageInfo(request.Width, request.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        byte[] pixels = new byte[info.BytesSize];
        GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using SKSurface surface = SKSurface.Create(info, pin.AddrOfPinnedObject(), info.RowBytes)
                ?? throw new InvalidOperationException($"Couldn't create a {request.Width}×{request.Height} drawing surface.");
            int count = request.FrameCount;
            for (int n = 0; n < count; n++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RenderFrame(surface.Canvas, scene, request, n);
                surface.Flush();
                await encoder.WriteFrameAsync(pixels, cancellationToken);
                progress?.Report(new ExportProgress(n + 1, count));
            }
        }
        finally
        {
            pin.Free();
        }

        await encoder.FinishAsync(cancellationToken);
    }

    /// <summary>Paints frame <paramref name="index"/> onto a canvas of the request's size.</summary>
    public static void RenderFrame(SKCanvas canvas, CompiledScene scene, ExportRequest request, int index)
    {
        canvas.Clear(SKColors.Transparent);
        FrameDescription frame = FrameEvaluator.Evaluate(scene, request.FrameTime(index));
        FramePainter.PaintFitted(canvas, frame, new SKRect(0, 0, request.Width, request.Height), request.Paint);
    }
}
