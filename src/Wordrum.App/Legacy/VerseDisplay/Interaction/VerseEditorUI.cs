using SkiaSharp;
using System.Diagnostics;
using Wordrum.App.Legacy.Models;
using Wordrum.App.Legacy.State;

namespace Wordrum.App.Legacy;

public sealed class VerseEditorUI
{
    private const double HoverAnimationSeconds = 0.05;
    private sealed class HoverAnimation
    {
        public int SyllableIndex;
        public SKColor StartColor;
        public SKColor DestinationColor;
        public long StartTick;
        public long EndTick;
    }

    private readonly VerseRenderer renderer;
    private readonly VerseRenderState renderState;
    private readonly Func<SKSize> getCanvasSize;
    private readonly Action invalidate;
    private readonly Action<Func<bool>> startAnimation;
    private readonly Dictionary<int, HoverAnimation> hoverAnimations = [];
    private int hoveredSyllable = -1;
    private int pressedSyllable = -1;
    private bool isDraggingCrosshair;
    private const float CrosshairHitRadius = 14f;

    public event EventHandler? StressChanged;
    public event EventHandler? RhymeColourChanged;
    public event EventHandler? CrosshairChanged;
    public SKPoint CrosshairPosition { get; private set; } = new(0f, 0f);

    public VerseEditorUI(VerseRenderer renderer, VerseRenderState renderState, Func<SKSize> getCanvasSize, Action invalidate, Action<Func<bool>> startAnimation)
    {
        this.renderer = renderer;
        this.renderState = renderState;
        this.getCanvasSize = getCanvasSize;
        this.invalidate = invalidate;
        this.startAnimation = startAnimation;
    }

    public void HandlePointer(VersePointerAction action, SKPoint location, bool isShiftPressed)
    {
        if (action == VersePointerAction.Pressed)
        {
            if (IsNearCrosshair(location))
            {
                isDraggingCrosshair = true;
                return;
            }

            pressedSyllable = FindSyllable(location.X, location.Y);
        }
        else if (action == VersePointerAction.Moved)
        {
            if (isDraggingCrosshair)
            {
                CrosshairPosition = location;
                CrosshairChanged?.Invoke(this, EventArgs.Empty);
                invalidate();
                return;
            }

            int nextHoveredSyllable = renderer.FindSyllable(location.X, location.Y);

            if (nextHoveredSyllable != hoveredSyllable)
            {
                long tick = Stopwatch.GetTimestamp();
                if (hoveredSyllable >= 0)
                    StartHoverAnimation(hoveredSyllable, false, tick);
                hoveredSyllable = nextHoveredSyllable;
                if (hoveredSyllable >= 0)
                    StartHoverAnimation(hoveredSyllable, true, tick);
                startAnimation(IsHoverAnimating);
                invalidate();
            }
        }
        else if (action is VersePointerAction.Released or VersePointerAction.Cancelled)
        {
            if (isDraggingCrosshair)
            {
                isDraggingCrosshair = false;
                return;
            }

            if (action == VersePointerAction.Released && pressedSyllable == hoveredSyllable && hoveredSyllable >= 0)
            {
                if ((uint)hoveredSyllable < (uint)renderer.SyllableCount)
                {
                    if (isShiftPressed)
                    {
                        int colourIndex = renderState.SelectedRhymeColourIndex;
                        if (renderer.TryToggleRhymeColour(hoveredSyllable, colourIndex))
                        {
                            RhymeColourChanged?.Invoke(this, EventArgs.Empty);
                        }
                    }
                    else
                    {
                        renderer.ToggleStress(hoveredSyllable);
                        StressChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
            }

            pressedSyllable = -1;
            ClearHover();
        }
    }

    private bool IsNearCrosshair(SKPoint location)
    {
        SKPoint displayed = GetDisplayedCrosshairPosition();
        float dx = location.X - displayed.X;
        float dy = location.Y - displayed.Y;
        return dx * dx + dy * dy <= CrosshairHitRadius * CrosshairHitRadius;
    }

    private SKPoint GetDisplayedCrosshairPosition()
    {
        SKSize size = getCanvasSize();
        float x = Math.Clamp(CrosshairPosition.X, 0f, size.Width);
        float y = Math.Clamp(CrosshairPosition.Y, 0f, size.Height);
        return new SKPoint(x, y);
    }

    public void PaintCrosshair(SKCanvas canvas)
    {
        SKPoint p = GetDisplayedCrosshairPosition();
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColor.TryParse(renderState.Settings.HoverTextColor, out SKColor colour) ? colour.WithAlpha(220) : SKColors.White,
            StrokeWidth = 2f,
            Style = SKPaintStyle.Stroke
        };
        const float armLength = 10f;
        canvas.DrawLine(p.X - armLength, p.Y, p.X + armLength, p.Y, paint);
        canvas.DrawLine(p.X, p.Y - armLength, p.X, p.Y + armLength, paint);
        canvas.DrawCircle(p.X, p.Y, 6f, paint);
    }

    private int FindSyllable(float x, float y)
    {
        return renderer.FindSyllable(x, y);
    }

    public void ClearHover()
    {
        if (hoveredSyllable >= 0)
        {
            long tick = Stopwatch.GetTimestamp();
            StartHoverAnimation(hoveredSyllable, false, tick);
            startAnimation(IsHoverAnimating);
        }
        hoveredSyllable = -1;
        invalidate();
    }

    public void PaintHoveredSyllable(SKCanvas canvas, VerseRenderSettings settings)
    {
        SKColor normalColor = SKColor.Parse(settings.TextColor);
        SKColor hoverColor = SKColor.TryParse(settings.HoverTextColor, out SKColor parsedColor) ? parsedColor : normalColor;
        long now = Stopwatch.GetTimestamp();
        List<int> completed = [];

        foreach (HoverAnimation animation in hoverAnimations.Values)
        {
            float progress = animation.EndTick == animation.StartTick
                ? 1f
                : Math.Clamp((float)(now - animation.StartTick) / (animation.EndTick - animation.StartTick), 0f, 1f);
            SKColor color = LerpColor(animation.StartColor, animation.DestinationColor, progress);
            renderer.PaintSyllable(canvas, animation.SyllableIndex, color);

            if (progress >= 1f)
                completed.Add(animation.SyllableIndex);
        }

        foreach (int syllableIndex in completed)
            hoverAnimations.Remove(syllableIndex);

        if (hoveredSyllable >= 0 && !hoverAnimations.ContainsKey(hoveredSyllable))
        {
            SKColor backgroundColor = renderer.TryGetRhymeColour(hoveredSyllable, out SKColor rhymeColor)
                ? rhymeColor
                : SKColor.Parse(settings.BackgroundColor);
            using var backgroundPaint = new SKPaint { Color = backgroundColor };
            foreach (SKRect bounds in renderer.GetSyllableBounds(hoveredSyllable))
                canvas.DrawRect(bounds, backgroundPaint);
            renderer.PaintSyllable(canvas, hoveredSyllable, hoverColor);
        }
    }

    public bool IsHoverAnimating() => hoverAnimations.Count > 0;

    private void StartHoverAnimation(int syllableIndex, bool hovering, long startTick)
    {
        SKColor normalColor = SKColor.Parse(renderState.Settings.TextColor);
        SKColor hoverColor = SKColor.TryParse(renderState.Settings.HoverTextColor, out SKColor parsedColor) ? parsedColor : normalColor;
        SKColor startColor = normalColor;
        if (hoverAnimations.TryGetValue(syllableIndex, out HoverAnimation? existing))
            startColor = GetAnimationColor(existing, startTick);

        hoverAnimations[syllableIndex] = new HoverAnimation
        {
            SyllableIndex = syllableIndex,
            StartColor = startColor,
            DestinationColor = hovering ? hoverColor : normalColor,
            StartTick = startTick,
            EndTick = startTick + (long)(HoverAnimationSeconds * Stopwatch.Frequency)
        };
    }

    private static SKColor GetAnimationColor(HoverAnimation animation, long tick)
    {
        float progress = animation.EndTick == animation.StartTick
            ? 1f
            : Math.Clamp((float)(tick - animation.StartTick) / (animation.EndTick - animation.StartTick), 0f, 1f);
        return LerpColor(animation.StartColor, animation.DestinationColor, progress);
    }

    private static SKColor LerpColor(SKColor from, SKColor to, float amount) => new(
        (byte)(from.Red + (to.Red - from.Red) * amount),
        (byte)(from.Green + (to.Green - from.Green) * amount),
        (byte)(from.Blue + (to.Blue - from.Blue) * amount),
        (byte)(from.Alpha + (to.Alpha - from.Alpha) * amount));
}
