using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Platform;
using Avalonia.Threading;
using Wordrum.App.Legacy.State;
using SkiaSharp;

namespace Wordrum.App.Legacy.Controls;

public sealed class VerseCanvas : Control
{
    private SKTypeface? typeface;
    private VerseRenderState? renderState;
    private VerseRenderer? renderer;
    private VerseEditorUI? editor;
    private string? rendererType;
    private VerseStream currentVerse = new();
    private bool animationRunning;
    private int heightUpdateQueued;
    private float requestedHeight = 260f;
    private float canvasWidth;
    private float canvasHeight = 260f;

    public VerseCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        Height = 260;
        PointerPressed += HandlePointerPressed;
        PointerMoved += HandlePointerMoved;
        PointerReleased += HandlePointerReleased;
        PointerCaptureLost += (_, _) => editor?.HandlePointer(VersePointerAction.Cancelled, default, false);
        LoadTypeface();
    }

    public void SetRenderState(VerseRenderState state)
    {
        if (ReferenceEquals(renderState, state))
            return;

        if (renderState is not null)
            renderState.Changed -= HandleVerseInfoChanged;

        renderState = state;
        state.Changed += HandleVerseInfoChanged;
        CreateRenderer(state.Settings.RendererType);
        HandleVerseInfoChanged(this, EventArgs.Empty);
    }

    private void LoadTypeface()
    {
        using Stream stream = AssetLoader.Open(new Uri("avares://Wordrum.App/Resources/Fonts/RobotoVariable.ttf"));
        typeface = SKTypeface.FromStream(stream);
    }

    private void CreateRenderer(string requestedRendererType)
    {
        if (typeface is null || renderState is null)
            return;

        VerseRenderState state = renderState;

        renderer = requestedRendererType == "byPosition"
            ? new VerseRendererByPosition(typeface, state, GetCanvasHeight, RequestCanvasHeight)
            : new VerseRendererSimple(typeface, state, GetCanvasHeight, RequestCanvasHeight);
        rendererType = requestedRendererType;
        
        editor = new VerseEditorUI(renderer, state, GetCanvasSize, InvalidateVisual, StartAnimation);
        editor.RhymeColourChanged += (_, _) =>
        {
            VerseRhymePainter.InvalidateCache();
            InvalidateVisual();
        };
        editor.StressChanged += (_, _) => InvalidateVisual();
        editor.CrosshairChanged += (_, _) => InvalidateVisual();
    }

    private void HandleVerseInfoChanged(object? sender, EventArgs e)
    {
        if (renderState is null)
            return;

        if (rendererType != renderState.Settings.RendererType)
            CreateRenderer(renderState.Settings.RendererType);

        if (renderState.Document.Verse is not null)
        {
            currentVerse = renderState.Document.Verse;
            currentVerse.SetRhymeColours(renderState.RhymeColours);
            VerseRhymePainter.InvalidateCache();
        }

        Dispatcher.UIThread.Post(() => RefreshCanvas(renderState.Document.Verse is not null), DispatcherPriority.Loaded);
    }

    private void RefreshCanvas(bool verseLoaded)
    {
        if (verseLoaded)
        {
            InvalidateMeasure();
            InvalidateArrange();
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.Custom(new VerseDrawOperation(new Rect(Bounds.Size), Paint));
    }

    private void Paint(SKCanvas canvas, SKRect bounds)
    {
        if (!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) || bounds.Width < 2f || bounds.Height < 2f)
            return;

        if (renderState is null)
        {
            canvas.Clear(SKColors.Black);
            return;
        }

        var settings = renderState.Settings;

        if (renderer is null || !renderState.IsVisible || renderState.Document.Verse is null || currentVerse.Syllables.Count == 0)
        {
            canvas.Clear(SKColor.Parse(settings.BackgroundColor));
            return;
        }

        try
        {
            float leftPadding = bounds.Width * settings.PaddingLeft;
            float rightPadding = bounds.Width * settings.PaddingRight;
            SKRect verseBounds = new(leftPadding, 0, bounds.Width - rightPadding, bounds.Height);
            if (verseBounds.Width < 2f)
                return;

            SKPoint crosshair = editor?.CrosshairPosition ?? new(leftPadding, 0f);
            renderer.PaintVerse(currentVerse, canvas, verseBounds, crosshair, currentVerse.Syllables[^1].BeatPosition);
            editor?.PaintHoveredSyllable(canvas, settings);
            editor?.PaintCrosshair(canvas);
        }
        catch (Exception ex)
        {
            canvas.Clear(SKColor.Parse(settings.BackgroundColor));
            DebugOutput.WriteLine($"Verse canvas render failed: {ex.Message}");
        }
    }

    private void RequestCanvasHeight(float value)
    {
        Volatile.Write(ref requestedHeight, Math.Max(260f, value));
        if (Interlocked.Exchange(ref heightUpdateQueued, 1) != 0)
            return;

        Dispatcher.UIThread.Post(ApplyRequestedCanvasHeight, DispatcherPriority.Render);
    }

    private void ApplyRequestedCanvasHeight()
    {
        Interlocked.Exchange(ref heightUpdateQueued, 0);
        float height = Volatile.Read(ref requestedHeight);
        if (Math.Abs((float)Height - height) <= 0.5f)
            return;

        Height = height;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size arrangedSize = base.ArrangeOverride(finalSize);
        float width = (float)finalSize.Width;
        float height = (float)finalSize.Height;
        bool sizeChanged = Math.Abs(Volatile.Read(ref canvasWidth) - width) > 0.5f ||
            Math.Abs(Volatile.Read(ref canvasHeight) - height) > 0.5f;

        Volatile.Write(ref canvasWidth, width);
        Volatile.Write(ref canvasHeight, height);
        if (sizeChanged && width >= 2f && height >= 2f)
            Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);

        return arrangedSize;
    }

    private float GetCanvasHeight() => Volatile.Read(ref canvasHeight);

    private SKSize GetCanvasSize() => new(Volatile.Read(ref canvasWidth), Volatile.Read(ref canvasHeight));

    private void HandlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        e.Pointer.Capture(this);
        HandlePointer(VersePointerAction.Pressed, e);
    }

    private void HandlePointerMoved(object? sender, PointerEventArgs e) => HandlePointer(VersePointerAction.Moved, e);

    private void HandlePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        HandlePointer(VersePointerAction.Released, e);
        e.Pointer.Capture(null);
    }

    private void HandlePointer(VersePointerAction action, PointerEventArgs e)
    {
        Point point = e.GetPosition(this);
        editor?.HandlePointer(action, new SKPoint((float)point.X, (float)point.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }

    private void StartAnimation(Func<bool> isAnimating)
    {
        if (animationRunning)
            return;

        animationRunning = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1d / 60d) };
        timer.Tick += (_, _) =>
        {
            InvalidateVisual();
            if (isAnimating())
                return;

            timer.Stop();
            animationRunning = false;
        };
        timer.Start();
    }

    private sealed class VerseDrawOperation(Rect bounds, Action<SKCanvas, SKRect> paint) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null)
                return;

            using var lease = feature.Lease();
            SKCanvas canvas = lease.SkCanvas;
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height));
            paint(canvas, new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height));
            canvas.Restore();
        }

        public bool HitTest(Point point) => Bounds.Contains(point);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose()
        {
        }
    }
}