using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace rapdrumMAUI;

public partial class MainPage : ContentPage
{
	private SKTypeface? typeface;
	private VerseRenderer? verseRenderer;
	private VerseEditorUI? verseEditorUI;
	private string? currentRendererType;
	private SKImage? verseImage;
	private bool verseImageNeedsPainting = true;
	private bool animationRunning;
	private string? syllableText;
	private VerseStream currentVerse = new();
	private int selectedRhymeColourIndex;

	public MainPage()
	{
		InitializeComponent();
		DebugOutput.WriteLine("Main page created");
		Loaded += OnLoaded;

		VerseRenderInfo.Current.Changed += OnVerseInfoChanged;
	}

	private async void OnLoaded(object? sender, EventArgs e)
	{
		await using var stream = await FileSystem.OpenAppPackageFileAsync("RobotoVariable.ttf");
		typeface = SKTypeface.FromStream(stream);
		CreateRenderer(VerseRenderInfo.Current.RendererType);
		DebugOutput.WriteLine("Font renderer loaded");
		fontCanvas.InvalidateSurface();
	}

	private void CreateRenderer(string rendererType)
	{
		if (typeface == null)
			return;

		if (verseEditorUI != null)
		{
			verseEditorUI.RhymeColourChanged -= RequestVerseImageRefresh;
			verseEditorUI.StressChanged -= RequestVerseImageRefresh;
			verseEditorUI.CrosshairChanged -= RequestVerseImageRefresh;
		}

		verseRenderer = rendererType == "byPosition"
			? new VerseRendererByPosition(typeface, fontCanvas)
			: new VerseRendererSimple(typeface, fontCanvas);
		currentRendererType = rendererType;
		VerseRhymePainter.InvalidateCache();

		verseEditorUI = new VerseEditorUI(verseRenderer, fontCanvas, StartAnimation);
		verseEditorUI.RhymeColourChanged += RequestVerseImageRefresh;
		verseEditorUI.StressChanged += RequestVerseImageRefresh;
		verseEditorUI.CrosshairChanged += RequestVerseImageRefresh;

		RequestVerseImageRefresh();
	}

	private void OnVerseInfoChanged(object? sender, EventArgs e)
	{
		MainThread.BeginInvokeOnMainThread(() =>
		{
			var state = VerseRenderInfo.Current;
			if (currentRendererType != state.RendererType)
				CreateRenderer(state.RendererType);

			if (state.LoadedVerse != null)
			{
				currentVerse = state.LoadedVerse;
				syllableText = state.Text;
			}
			else if (syllableText != state.Text)
			{
				currentVerse = VerseTextParse.ParseTaggedVerse(state.Text);
				syllableText = state.Text;
			}
			
			currentVerse.SetRhymeColours(state.RhymeColours);
			selectedRhymeColourIndex = state.SelectedRhymeColourIndex;
			VerseRhymePainter.InvalidateCache();

			RequestVerseImageRefresh();

			fontCanvas.IsVisible = state.IsVisible;
			fontScrollView.IsVisible = state.IsVisible;
			fontCanvas.InvalidateSurface();
		});
	}

	private void OnVerseCanvasPaint(object? sender, SKPaintSurfaceEventArgs e)
	{
		var state = VerseRenderInfo.Current;
		if (verseRenderer == null || !state.IsVisible)
			return;

		if (verseImageNeedsPainting || verseImage == null ||
		verseImage.Width != e.Info.Width || verseImage.Height != e.Info.Height)
		{
			float leftPadding = e.Info.Width * state.PaddingLeft;
			float rightPadding = e.Info.Width * state.PaddingRight;
			SKPoint crosshairPosition = verseEditorUI?.CrosshairPosition ?? new(leftPadding, 0f);
			SKRect verseRect = new(leftPadding, 0f, e.Info.Width - rightPadding, e.Info.Height);
			verseRenderer.PaintVerse(currentVerse, e, verseRect, crosshairPosition, currentVerse.Syllables[^1].BeatPosition);
			verseImage?.Dispose();
			verseImage = e.Surface.Snapshot();
			verseImageNeedsPainting = false;
		}
		else
		{
			e.Surface.Canvas.Clear();
			e.Surface.Canvas.DrawImage(verseImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
		}

		verseEditorUI?.PaintHoveredSyllable(e.Surface.Canvas, state);
		verseEditorUI?.PaintCrosshair(e.Surface.Canvas);
	}

	private void OnVerseCanvasTouch(object? sender, SKTouchEventArgs e)
	{
		if (verseEditorUI == null)
			return;

		verseEditorUI.HandleTouch(e);
	}

	private bool isDraggingCanvasSplitter;
	private double canvasColumnStartWidth;
	private Point canvasSplitterStartPoint;

	private void OnCanvasSplitterPointerPressed(object? sender, Microsoft.Maui.Controls.PointerEventArgs e)
	{
		Point? point = e.GetPosition(this);
		if (point == null)
			return;

		isDraggingCanvasSplitter = true;
		canvasColumnStartWidth = canvasColumn.Width.Value;
		canvasSplitterStartPoint = point.Value;

		// Capture the pointer so drag/release keep firing even outside the splitter's bounds.
		if (e.PlatformArgs?.PointerRoutedEventArgs is { } args && canvasSplitter.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
			element.CapturePointer(args.Pointer);
	}

	private void OnCanvasSplitterPointerMoved(object? sender, Microsoft.Maui.Controls.PointerEventArgs e)
	{
		if (!isDraggingCanvasSplitter)
			return;

		Point? point = e.GetPosition(this);
		if (point == null)
			return;

		double deltaX = point.Value.X - canvasSplitterStartPoint.X;
		canvasColumn.Width = new GridLength(Math.Clamp(canvasColumnStartWidth - deltaX, 240, 900));
	}

	private void OnCanvasSplitterPointerReleased(object? sender, Microsoft.Maui.Controls.PointerEventArgs e)
	{
		isDraggingCanvasSplitter = false;

		if (e.PlatformArgs?.PointerRoutedEventArgs is { } args && canvasSplitter.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
			element.ReleasePointerCapture(args.Pointer);

		RequestVerseImageRefresh();
	}

	private void StartAnimation(Func<bool> isAnimating)
	{
		if (animationRunning)
			return;

		animationRunning = true;
		Dispatcher.StartTimer(TimeSpan.FromMilliseconds(1000d / 60d), () =>
		{
			fontCanvas.InvalidateSurface();
			if (isAnimating())
				return true;

			animationRunning = false;
			return false;
		});
	}

	private void RequestVerseImageRefresh(object? sender = null, EventArgs? e = null)
	{
		VerseRhymePainter.InvalidateCache();
		verseImageNeedsPainting = true;
		verseImage?.Dispose();
		verseImage = null;
		fontCanvas.InvalidateSurface();
	}

	protected override void OnDisappearing()
	{
		verseImage?.Dispose();
		if (verseEditorUI != null)
			verseEditorUI.RhymeColourChanged -= RequestVerseImageRefresh;
		if (verseEditorUI != null)
			verseEditorUI.StressChanged -= RequestVerseImageRefresh;
		if (verseEditorUI != null)
			verseEditorUI.CrosshairChanged -= RequestVerseImageRefresh;
		VerseRenderInfo.Current.Changed -= OnVerseInfoChanged;
		base.OnDisappearing();
	}
}
