using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Wordrum.App.Workspace;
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

    private static readonly SKColor SelectionColour = new(0xF5, 0xC5, 0x42);

    private DisplayEngine? attachedEngine;
    private VerseSelection? attachedSelection;

    /// <summary>Canvas units to this control's pixels, as of the last frame drawn.</summary>
    private SKMatrix canvasToControl = SKMatrix.Identity;

    static DisplayPreview()
    {
        AffectsRender<DisplayPreview>(EngineProperty, SelectionProperty);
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

    /// <summary>Click selects a syllable, Shift+click adds or removes one, double-click selects its word; empty space clears.</summary>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Selection is not { } selection || LastFrame is not { } frame || !canvasToControl.TryInvert(out SKMatrix toCanvas))
            return;
        Point p = e.GetPosition(this);
        SKPoint at = toCanvas.MapPoint((float)p.X, (float)p.Y);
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
        SKRect[] outlines = Selection is { IsEmpty: false } selection
            ? [.. frame.Hits.Where(h => selection.Syllables.Contains(h.Syllable)).Select(h => h.Rect)]
            : [];
        context.Custom(new PaintOperation(new Rect(Bounds.Size), frame, outlines));
    }

    private sealed class PaintOperation(Rect bounds, FrameDescription frame, SKRect[] outlines) : ICustomDrawOperation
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
            SKMatrix matrix = FramePainter.PaintFitted(lease.SkCanvas, frame, area);
            if (outlines.Length == 0)
                return;
            SKCanvas canvas = lease.SkCanvas;
            int save = canvas.Save();
            canvas.Concat(in matrix);
            using var pen = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = SelectionColour, StrokeWidth = 3 / Math.Max(0.05f, matrix.ScaleX) };
            foreach (SKRect rect in outlines)
            {
                SKRect r = rect;
                r.Inflate(6, 6);
                canvas.DrawRoundRect(r, 6, 6, pen);
            }
            canvas.RestoreToCount(save);
        }

        public void Dispose() { }
    }
}
