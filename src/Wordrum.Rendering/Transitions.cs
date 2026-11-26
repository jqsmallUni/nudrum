using Wordrum.Core.Model;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering;

/// <summary>How a syllable looks at one moment. Transitions change it; the evaluator turns it into draw items.</summary>
public struct SyllableVisual
{
    public float Alpha;

    /// <summary>Uniform scale about the middle of the syllable's baseline.</summary>
    public float Scale;

    /// <summary>The visible part of the syllable from the left, 0..1. Below 1 the text is clipped (a wipe).</summary>
    public float Reveal;

    /// <summary>Horizontal scale about the syllable's left edge (stretch).</summary>
    public float WidthScale;

    /// <summary>For a typewriter: how much of the syllable's letters are typed, 0..1; null otherwise.</summary>
    public float? Typed;

    public static SyllableVisual Shown => new() { Alpha = 1, Scale = 1, Reveal = 1, WidthScale = 1 };
}

/// <summary>A syllable's entrance. <paramref name="progress"/> runs 0 → 1 across the span (Docs/PLAN.md §6.6).</summary>
public interface ITransition
{
    void Apply(ref SyllableVisual visual, float progress);
}

public static class Transitions
{
    private sealed class Cut : ITransition
    {
        public void Apply(ref SyllableVisual visual, float progress) { }
    }

    private sealed class Fade : ITransition
    {
        public void Apply(ref SyllableVisual visual, float progress) => visual.Alpha *= progress;
    }

    private sealed class Wipe : ITransition
    {
        public void Apply(ref SyllableVisual visual, float progress) => visual.Reveal = progress;
    }

    private sealed class Pop : ITransition
    {
        private const float StartScale = 0.4f;

        public void Apply(ref SyllableVisual visual, float progress)
        {
            // Ease-out-back: overshoots slightly past full size, then settles.
            const float c1 = 1.70158f, c3 = c1 + 1;
            float p = progress - 1;
            float eased = 1 + c3 * p * p * p + c1 * p * p;
            visual.Scale *= StartScale + (1 - StartScale) * eased;
            visual.Alpha *= Math.Min(1, progress * 4);
        }
    }

    private sealed class Stretch : ITransition
    {
        private const float StartWidth = 0.15f;

        public void Apply(ref SyllableVisual visual, float progress)
        {
            float eased = 1 - (1 - progress) * (1 - progress); // ease out
            visual.WidthScale = StartWidth + (1 - StartWidth) * eased;
        }
    }

    private sealed class Typewriter : ITransition
    {
        public void Apply(ref SyllableVisual visual, float progress) => visual.Typed = progress;
    }

    private static readonly ITransition CutInstance = new Cut();
    private static readonly ITransition StretchInstance = new Stretch();
    private static readonly ITransition TypewriterInstance = new Typewriter();
    private static readonly ITransition FadeInstance = new Fade();
    private static readonly ITransition WipeInstance = new Wipe();
    private static readonly ITransition PopInstance = new Pop();

    public static ITransition For(TransitionKind kind) => kind switch
    {
        TransitionKind.Fade => FadeInstance,
        TransitionKind.Wipe => WipeInstance,
        TransitionKind.Pop => PopInstance,
        TransitionKind.Stretch => StretchInstance,
        TransitionKind.Typewriter => TypewriterInstance,
        _ => CutInstance
    };

    /// <summary>The span a transition runs over for one syllable, in seconds.</summary>
    public static (double Start, double End) Span(SyllableTiming timing, TransitionSpan span) => span switch
    {
        TransitionSpan.Duration => (timing.Onset, timing.End),
        _ => (timing.LeadInStart, timing.Onset)
    };

    /// <summary>
    /// The syllable's look at <paramref name="seconds"/>, or null before its span starts (it isn't drawn yet).
    /// A span of zero length jumps straight to the end state.
    /// </summary>
    public static SyllableVisual? Evaluate(SyllableTiming timing, TransitionKind kind, TransitionSpan span, double seconds)
    {
        (double start, double end) = Span(timing, span);
        if (seconds < start)
            return null;
        float progress = end > start ? (float)Math.Clamp((seconds - start) / (end - start), 0, 1) : 1;
        SyllableVisual visual = SyllableVisual.Shown;
        For(kind).Apply(ref visual, progress);
        return visual;
    }
}
