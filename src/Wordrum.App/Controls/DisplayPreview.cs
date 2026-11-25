using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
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

    private DisplayEngine? attachedEngine;

    static DisplayPreview()
    {
        AffectsRender<DisplayPreview>(EngineProperty);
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
        context.Custom(new PaintOperation(new Rect(Bounds.Size), frame));
    }

    private sealed class PaintOperation(Rect bounds, FrameDescription frame) : ICustomDrawOperation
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
            FramePainter.PaintFitted(lease.SkCanvas, frame, area);
        }

        public void Dispose() { }
    }
}
