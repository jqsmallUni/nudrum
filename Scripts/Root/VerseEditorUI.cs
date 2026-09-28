using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using System.Diagnostics;
using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace rapdrumMAUI;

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
    private readonly SKCanvasView canvasView;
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

    public VerseEditorUI(VerseRenderer renderer, SKCanvasView canvasView, Action<Func<bool>> startAnimation)
    {
        this.renderer = renderer;
        this.canvasView = canvasView;
        this.startAnimation = startAnimation;
    }

    public void HandleTouch(SkiaSharp.Views.Maui.SKTouchEventArgs e)
    {
        if (e.ActionType == SKTouchAction.Pressed)
        {
            if (IsNearCrosshair(e.Location))
            {
                isDraggingCrosshair = true;
                e.Handled = true;
                return;
            }

            pressedSyllable = FindSyllable(e.Location.X, e.Location.Y);
        }
        else if (e.ActionType == SKTouchAction.Moved)
        {
            if (isDraggingCrosshair)
            {
                CrosshairPosition = e.Location;
                CrosshairChanged?.Invoke(this, EventArgs.Empty);
                canvasView.InvalidateSurface();
                e.Handled = true;
                return;
            }

            int nextHoveredSyllable = renderer.FindSyllable(e.Location.X, e.Location.Y);

            if (nextHoveredSyllable != hoveredSyllable)
            {
                long tick = Stopwatch.GetTimestamp();
                if (hoveredSyllable >= 0)
                    StartHoverAnimation(hoveredSyllable, false, tick);
                hoveredSyllable = nextHoveredSyllable;
                if (hoveredSyllable >= 0)
                    StartHoverAnimation(hoveredSyllable, true, tick);
                startAnimation(IsHoverAnimating);
                canvasView.InvalidateSurface();
            }
        }
        else if (e.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled)
        {
            if (isDraggingCrosshair)
            {
                isDraggingCrosshair = false;
                e.Handled = true;
                return;
            }

            if (e.ActionType == SKTouchAction.Released && pressedSyllable == hoveredSyllable && hoveredSyllable >= 0)
            {
                if ((uint)hoveredSyllable < (uint)renderer.SyllableCount)
                {
                    if (IsShiftPressed())
                    {
                        int colourIndex = VerseRenderInfo.Current.SelectedRhymeColourIndex;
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

        e.Handled = true;
    }

    private static bool IsShiftPressed()
    {
        return InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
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
        SKSize size = canvasView.CanvasSize;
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
            Color = SKColor.TryParse(VerseRenderInfo.Current.HoverTextColor, out SKColor colour) ? colour.WithAlpha(220) : SKColors.White,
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
        canvasView.InvalidateSurface();
    }

    public void PaintHoveredSyllable(SKCanvas canvas, VerseRenderInfo state)
    {
        SKColor normalColor = SKColor.Parse(state.TextColor);
        SKColor hoverColor = SKColor.TryParse(state.HoverTextColor, out SKColor parsedColor) ? parsedColor : normalColor;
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
                : SKColor.Parse(state.BackgroundColor);
            using var backgroundPaint = new SKPaint { Color = backgroundColor };
            foreach (SKRect bounds in renderer.GetSyllableBounds(hoveredSyllable))
                canvas.DrawRect(bounds, backgroundPaint);
            renderer.PaintSyllable(canvas, hoveredSyllable, hoverColor);
        }
    }

    public bool IsHoverAnimating() => hoverAnimations.Count > 0;

    private void StartHoverAnimation(int syllableIndex, bool hovering, long startTick)
    {
        SKColor normalColor = SKColor.Parse(VerseRenderInfo.Current.TextColor);
        SKColor hoverColor = SKColor.TryParse(VerseRenderInfo.Current.HoverTextColor, out SKColor parsedColor) ? parsedColor : normalColor;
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
