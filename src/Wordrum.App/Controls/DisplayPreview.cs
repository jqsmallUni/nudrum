using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Wordrum.App.Shell;
using Wordrum.App.Stages.Visualise;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Rendering;

namespace Wordrum.App.Controls;

/// <summary>
/// The verse display. Each frame evaluates the current scene at the transport's position and paints it, scaled to
/// fit with the canvas's aspect ratio (Docs/PLAN.md §6). It redraws when the position or the scene changes; while
/// playing, the window's frame loop moves the position once per frame.
/// </summary>
public sealed class DisplayPreview : Control
{
    public static readonly StyledProperty<DisplayEngine?> EngineProperty =
        AvaloniaProperty.Register<DisplayPreview, DisplayEngine?>(nameof(Engine));

    /// <summary>When set, syllables can be selected by clicking them, and the selection is outlined.</summary>
    public static readonly StyledProperty<VerseSelection?> SelectionProperty =
        AvaloniaProperty.Register<DisplayPreview, VerseSelection?>(nameof(Selection));

    /// <summary>Which page shows the display: the Lyrics page gets note-edge handles.</summary>
    public static readonly StyledProperty<VisualiseMode> ModeProperty =
        AvaloniaProperty.Register<DisplayPreview, VisualiseMode>(nameof(Mode));

    /// <summary>The ruler settings the ruler handles change.</summary>
    /// <summary>The selection's note edits, for the edge handles.</summary>
    public static readonly StyledProperty<VerseSelectionViewModel?> NotesProperty =
        AvaloniaProperty.Register<DisplayPreview, VerseSelectionViewModel?>(nameof(Notes));

    /// <summary>The Drum overlay inspector: in its mode, clicking a drum symbol selects it there.</summary>
    public static readonly StyledProperty<DrumOverlayViewModel?> DrumOverlayProperty =
        AvaloniaProperty.Register<DisplayPreview, DrumOverlayViewModel?>(nameof(DrumOverlay));

    private DrumOverlayViewModel? attachedOverlay;

    public DrumOverlayViewModel? DrumOverlay
    {
        get => GetValue(DrumOverlayProperty);
        set => SetValue(DrumOverlayProperty, value);
    }

    private static readonly SKColor SelectionColour = new(0xF5, 0xC5, 0x42);
    private static readonly SKColor HandleColour = new(0xF2, 0xB8, 0x4B);

    /// <summary>How close (in control pixels) the pointer must be to grab a handle.</summary>
    private const double GrabDistance = 10;

    private enum HandleKind { NoteStart, NoteEnd }

    /// <summary>A handle on the display, in canvas units.</summary>
    private readonly record struct Handle(HandleKind Kind, SKPoint At, float Top, float Bottom);

    /// <summary>A drag in progress: the handle, where it started, and the value it would set now.</summary>
    private sealed class Drag(Handle handle, SKPoint start)
    {
        public Handle Handle { get; } = handle;
        public SKPoint Start { get; } = start;
        public float X { get; set; } = start.X;
        public double Value { get; set; } = double.NaN;
        public string Label { get; set; } = "";
    }

    private Drag? drag;

    private DisplayEngine? attachedEngine;
    private VerseSelection? attachedSelection;

    /// <summary>Canvas units to this control's pixels, as of the last frame drawn.</summary>
    private SKMatrix canvasToControl = SKMatrix.Identity;

    static DisplayPreview()
    {
        AffectsRender<DisplayPreview>(EngineProperty, SelectionProperty, ModeProperty);
    }

    public VisualiseMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public VerseSelectionViewModel? Notes
    {
        get => GetValue(NotesProperty);
        set => SetValue(NotesProperty, value);
    }

    public VerseSelection? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public DisplayPreview()
    {
        ClipToBounds = true;
    }

    public DisplayEngine? Engine
    {
        get => GetValue(EngineProperty);
        set => SetValue(EngineProperty, value);
    }

    /// <summary>The frame last drawn, in canvas units, and where it was drawn; for overlays and hit testing.</summary>
    public FrameDescription? LastFrame { get; private set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EngineProperty && VisualRoot is not null)
            Attach(Engine);
        if (change.Property == DrumOverlayProperty)
        {
            if (attachedOverlay is not null)
                attachedOverlay.HitSelectionChanged -= OnSelectionChanged;
            attachedOverlay = DrumOverlay;
            if (attachedOverlay is not null)
                attachedOverlay.HitSelectionChanged += OnSelectionChanged;
        }
        if (change.Property == SelectionProperty)
        {
            if (attachedSelection is not null)
                attachedSelection.Changed -= OnSelectionChanged;
            attachedSelection = Selection;
            if (attachedSelection is not null)
                attachedSelection.Changed += OnSelectionChanged;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(Engine);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    private void Attach(DisplayEngine? engine)
    {
        if (ReferenceEquals(engine, attachedEngine))
            return;
        if (attachedEngine is not null)
        {
            attachedEngine.SceneChanged -= OnSceneChanged;
            attachedEngine.Workspace.Transport.PropertyChanged -= OnTransportChanged;
        }
        attachedEngine = engine;
        if (engine is not null)
        {
            engine.SceneChanged += OnSceneChanged;
            engine.Workspace.Transport.PropertyChanged += OnTransportChanged;
        }
        InvalidateVisual();
    }

    private void OnSceneChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnSelectionChanged(object? sender, EventArgs e) => InvalidateVisual();

    /// <summary>
    /// A handle under the pointer starts a drag. Otherwise: click selects a syllable, Shift+click adds or removes one,
    /// double-click selects its word; empty space clears.
    /// </summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (LastFrame is not { } frame || !canvasToControl.TryInvert(out SKMatrix toCanvas))
            return;
        Point p = e.GetPosition(this);
        SKPoint at = toCanvas.MapPoint((float)p.X, (float)p.Y);

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && HandleAt(p) is { } handle)
        {
            drag = new Drag(handle, at);
            UpdateDrag(at.X, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Pointer.Capture(this);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (Mode == VisualiseMode.DrumOverlay && DrumOverlay is { } overlay)
        {
            // The symbol under the pointer (the last drawn wins), given a little room since symbols are small.
            DrumHitId? picked = null;
            foreach (SymbolItem symbol in frame.Symbols)
            {
                float reach = Math.Max(symbol.Size / 2, 6 / Math.Max(0.05f, canvasToControl.ScaleX)) + 4;
                if (Math.Abs(at.X - symbol.Centre.X) <= reach && Math.Abs(at.Y - symbol.Centre.Y) <= reach)
                    picked = symbol.Hit;
            }
            if (picked is { } hitId)
                overlay.SelectHit(hitId, e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control));
            else
                overlay.ClearHits();
            e.Handled = true;
            return;
        }

        if (Selection is not { } selection)
            return;
        HitRegion? hit = null;
        foreach (HitRegion region in frame.Hits)
        {
            SKRect grown = region.Rect;
            grown.Inflate(4, 4);
            if (grown.Contains(at))
                hit = region; // the last drawn (newest row) wins
        }

        if (hit is not { } h)
            selection.Set([]);
        else if (e.ClickCount >= 2)
            selection.SelectWord(h.Syllable);
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
            selection.Toggle(h.Syllable);
        else
            selection.Set([h.Syllable]);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Point p = e.GetPosition(this);
        if (drag is null)
        {
            Cursor = HandleAt(p) is not null ? new Cursor(StandardCursorType.SizeWestEast) : null;
            return;
        }
        if (!canvasToControl.TryInvert(out SKMatrix toCanvas))
            return;
        UpdateDrag(toCanvas.MapPoint((float)p.X, (float)p.Y).X, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (drag is not { } done)
            return;
        drag = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (double.IsNaN(done.Value) || Math.Abs(done.X - done.Start.X) < 0.5f)
            return; // a click on a handle, not a drag
        Commit(done);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        drag = null;
        InvalidateVisual();
    }

    /// <summary>The handles shown now, in canvas units.</summary>
    private List<Handle> Handles()
    {
        var handles = new List<Handle>();
        if (LastFrame is not { } frame || frame.BeatWidth <= 0)
            return handles;
        if (Mode == VisualiseMode.Lyrics && Notes?.SingleSyllable is { } syllable)
        {
            // The selected syllable's copy on its own row (or any copy).
            SlotItem? slot = null;
            foreach (SlotItem s in frame.Slots)
            {
                if (s.Syllable == syllable.Id && (slot is null || s.IsPrimary))
                    slot = s;
            }
            if (slot is { } at)
            {
                float top = at.Baseline - frame.Height * 0.08f, bottom = at.Baseline + frame.Height * 0.015f;
                handles.Add(new Handle(HandleKind.NoteStart, new SKPoint(at.X, at.Baseline), top, bottom));
                handles.Add(new Handle(HandleKind.NoteEnd, new SKPoint(at.X + (float)syllable.Duration.Beats * at.BeatWidth, at.Baseline), top, bottom));
            }
        }
        return handles;
    }

    private Handle? HandleAt(Point p)
    {
        foreach (Handle handle in Handles())
        {
            SKPoint top = canvasToControl.MapPoint(handle.At.X, handle.Top), bottom = canvasToControl.MapPoint(handle.At.X, handle.Bottom);
            if (Math.Abs(p.X - top.X) <= GrabDistance && p.Y >= top.Y - GrabDistance && p.Y <= bottom.Y + GrabDistance)
                return handle;
        }
        return null;
    }

    /// <summary>Works out the value the drag would set with the pointer at canvas x, snapped (finer with Shift).</summary>
    private void UpdateDrag(float x, bool fine)
    {
        if (drag is not { } d || LastFrame is not { } frame || frame.BeatWidth <= 0)
            return;
        d.X = x;
        float beatWidth = frame.BeatWidth;
        static double Snap(double value, double step) => Math.Round(value / step) * step;
        switch (d.Handle.Kind)
        {
            case HandleKind.NoteStart or HandleKind.NoteEnd:
            {
                if (Notes?.SingleSyllable is not { } syllable)
                    return;
                double edgeBeat = d.Handle.Kind == HandleKind.NoteStart ? syllable.Onset.Beats : syllable.End.Beats;
                // Snap to quarter and third beats (straight and triplet rhythms); Shift snaps to 1/48 beat.
                double raw = edgeBeat + (x - d.Handle.At.X) / beatWidth;
                double quarter = Snap(raw, 0.25), third = Snap(raw, 1.0 / 3);
                d.Value = fine ? Snap(raw, 1.0 / 48) : Math.Abs(quarter - raw) <= Math.Abs(third - raw) ? quarter : third;
                d.X = d.Handle.At.X + (float)((d.Value - edgeBeat) * beatWidth);
                double length = d.Handle.Kind == HandleKind.NoteStart ? syllable.End.Beats - d.Value : d.Value - syllable.Onset.Beats;
                if (length <= 0)
                    length = 1.0 / 32;
                d.Label = $"{(d.Handle.Kind == HandleKind.NoteStart ? "Start" : "End")} · {length:0.###} beats long";
                break;
            }
        }
    }

    private void Commit(Drag done)
    {
        switch (done.Handle.Kind)
        {
            case HandleKind.NoteStart or HandleKind.NoteEnd:
                if (Notes?.SingleSyllable is { } syllable)
                    Notes.MoveNoteEdge(syllable.Id, done.Handle.Kind == HandleKind.NoteStart, done.Value);
                break;
        }
    }

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.PositionSeconds))
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Engine is not { } engine)
            return;

        // Evaluate here, on the UI thread, with one consistent scene and time; the draw operation only paints.
        FrameDescription frame = FrameEvaluator.Evaluate(engine.Scene, engine.Workspace.Transport.PositionSeconds);
        LastFrame = frame;
        float scale = (float)Math.Min(Bounds.Width / frame.Width, Bounds.Height / frame.Height);
        canvasToControl = SKMatrix.CreateScaleTranslation(scale, scale,
            (float)(Bounds.Width - frame.Width * scale) / 2, (float)(Bounds.Height - frame.Height * scale) / 2);

        // Outlines around the selected syllables, drawn over the frame (editor only; never exported).
        SKRect[] outlines = Mode == VisualiseMode.DrumOverlay
            ? DrumOutlines(frame)
            : Selection is { IsEmpty: false } selection
                ? [.. frame.Hits.Where(h => selection.Syllables.Contains(h.Syllable)).Select(h => h.Rect)]
                : [];
        // Handles (editor only), and the drag's guide line and value.
        Handle[] handles = [.. Handles()];
        (float X, Handle Handle, string Label)? guide = drag is { } d && !double.IsNaN(d.Value) ? (d.X, d.Handle, d.Label) : null;
        context.Custom(new PaintOperation(new Rect(Bounds.Size), frame, outlines, handles, guide, buffer));
    }

    /// <summary>The offscreen image the frame is painted into at the canvas's own size; reused from frame to frame.</summary>
    private readonly FrameBuffer buffer = new();

    /// <summary>
    /// The frame painted at the canvas's own resolution (its design size, at most 4K), then scaled to fit the preview.
    /// Painting straight at the preview's size made blurs and glows, which are sized in canvas units, fall below a pixel
    /// in a small window, where they render differently (mostly vanish); this way the preview always looks as it does
    /// full screen and as an export at the canvas's size. Used only on the render thread.
    /// </summary>
    private sealed class FrameBuffer
    {
        private const int MaximumSide = 3840;
        private SKSurface? surface;
        private GRContext? context;
        private int width, height;

        /// <summary>Paints <paramref name="frame"/> at canvas resolution and returns the image to scale onto the screen.</summary>
        public SKImage? Paint(FrameDescription frame, GRContext? gpu)
        {
            float scale = Math.Min(1, MaximumSide / Math.Max(frame.Width, frame.Height));
            int w = Math.Max(1, (int)Math.Round(frame.Width * scale)), h = Math.Max(1, (int)Math.Round(frame.Height * scale));
            if (surface is null || w != width || h != height || !ReferenceEquals(gpu, context))
            {
                surface?.Dispose();
                var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
                surface = (gpu is not null ? SKSurface.Create(gpu, false, info) : null) ?? SKSurface.Create(info);
                (width, height, context) = (w, h, gpu);
            }
            if (surface is null)
                return null;
            SKCanvas canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.Save();
            canvas.Scale(scale);
            FramePainter.Paint(canvas, frame);
            canvas.Restore();
            canvas.Flush();
            return surface.Snapshot();
        }
    }

    /// <summary>Boxes around the selected drum symbols (the outline adds its own margin).</summary>
    private SKRect[] DrumOutlines(FrameDescription frame)
    {
        if (DrumOverlay is not { HasSelectedHits: true } overlay)
            return [];
        return [.. frame.Symbols.Where(s => overlay.SelectedHits.Contains(s.Hit)).Select(s =>
        {
            float half = Math.Max(2, s.Size / 2 - 4);
            return new SKRect(s.Centre.X - half, s.Centre.Y - half, s.Centre.X + half, s.Centre.Y + half);
        })];
    }

    private sealed class PaintOperation(Rect bounds, FrameDescription frame, SKRect[] outlines, Handle[] handles, (float X, Handle Handle, string Label)? guide, FrameBuffer buffer) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } leaseFeature)
                return;
            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            var area = new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height);
            if (area.Width < 2 || area.Height < 2)
                return;
            // Canvas units to the preview: scaled to fit, centred (as FramePainter.PaintFitted places it).
            float fit = Math.Min(area.Width / frame.Width, area.Height / frame.Height);
            SKMatrix matrix = SKMatrix.CreateScaleTranslation(fit, fit, (area.Width - frame.Width * fit) / 2, (area.Height - frame.Height * fit) / 2);
            using (SKImage? image = buffer.Paint(frame, lease.GrContext))
            {
                var target = new SKRect(matrix.TransX, matrix.TransY, matrix.TransX + frame.Width * fit, matrix.TransY + frame.Height * fit);
                if (image is not null)
                    lease.SkCanvas.DrawImage(image, target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                else
                    FramePainter.PaintFitted(lease.SkCanvas, frame, area);
            }
            if (outlines.Length == 0 && handles.Length == 0)
                return;
            SKCanvas canvas = lease.SkCanvas;
            int save = canvas.Save();
            canvas.Concat(in matrix);
            float px = 1 / Math.Max(0.05f, matrix.ScaleX); // one control pixel, in canvas units
            using var pen = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = SelectionColour, StrokeWidth = 3 * px };
            foreach (SKRect rect in outlines)
            {
                SKRect r = rect;
                r.Inflate(6, 6);
                canvas.DrawRoundRect(r, 6, 6, pen);
            }

            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = HandleColour.WithAlpha(150), StrokeWidth = 1.5f * px,
                PathEffect = SKPathEffect.CreateDash([6 * px, 5 * px], 0) };
            using var knob = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = HandleColour };
            using var knobEdge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = SKColors.Black, StrokeWidth = 1.5f * px };
            foreach (Handle handle in handles)
            {
                float x = guide is { } g && g.Handle == handle ? g.X : handle.At.X;
                canvas.DrawLine(x, handle.Top, x, handle.Bottom, line);
                var grip = new SKRect(x - 4 * px, handle.At.Y - 11 * px, x + 4 * px, handle.At.Y + 11 * px);
                canvas.DrawRoundRect(grip, 3 * px, 3 * px, knob);
                canvas.DrawRoundRect(grip, 3 * px, 3 * px, knobEdge);
            }

            if (guide is { } shown)
            {
                using var font = new SKFont(SKTypeface.Default, 13 * px);
                using var text = new SKPaint { IsAntialias = true, Color = SKColors.White };
                using var back = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 200) };
                float width = font.MeasureText(shown.Label);
                float lx = Math.Clamp(shown.X + 8 * px, 4 * px, frame.Width - width - 12 * px);
                float ly = Math.Max(shown.Handle.Top, 0) + 22 * px;
                canvas.DrawRoundRect(new SKRect(lx - 5 * px, ly - 15 * px, lx + width + 5 * px, ly + 5 * px), 4 * px, 4 * px, back);
                canvas.DrawText(shown.Label, lx, ly, SKTextAlign.Left, font, text);
            }
            canvas.RestoreToCount(save);
        }

        public void Dispose() { }
    }
}
