using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering;

/// <summary>
/// Drum effects for one frame (Docs/PLAN.md §6.6): every hit whose effect is still running adds its shapes. Each
/// effect is placed where its anchor was at the moment of the hit and stays there while it plays out. Its random
/// variation comes from the hit's seed, drawn in a fixed order, so a frame looks the same every time it's evaluated.
/// </summary>
public static class DrumEffects
{
    public static void Add(FrameDescription frame, CompiledScene scene, double seconds)
    {
        if (scene.Drums is not { } track || track.Events.IsDefaultOrEmpty)
            return;
        int end = track.FirstAtOrAfter(seconds + 1e-9);
        for (int i = track.FirstAtOrAfter(seconds - track.LongestLifetime); i < end; i++)
        {
            DrumEvent hit = track.Events[i];
            double age = seconds - hit.Seconds;
            if (age < 0 || age >= hit.Effect.Lifetime)
                continue;
            AddEffect(frame, scene, hit, (float)(age / hit.Effect.Lifetime));
        }
    }

    private static void AddEffect(FrameDescription frame, CompiledScene scene, DrumEvent hit, float p)
    {
        DrumEffect effect = hit.Effect;
        var random = new SeededRandom(hit.Seed);
        float h = scene.Height, randomness = (float)Math.Clamp(effect.Randomness, 0, 1), velocity = Math.Clamp(hit.Velocity, 0, 1);

        // Where and how big this hit's effect is: decided once, from the seed (always drawn in this order).
        SKPoint centre = Anchor(scene, hit, random.Next());
        float radius = (float)effect.Size * h * (0.6f + 0.4f * velocity) * (1 + randomness * 0.7f * (random.Next() - 0.5f));
        centre.X += randomness * radius * 0.8f * (random.Next() * 2 - 1);
        centre.Y += randomness * radius * 0.8f * (random.Next() * 2 - 1);
        float strength = (float)Math.Clamp(effect.Intensity, 0, 1) * velocity;
        float fade = 1 - p, eased = 1 - fade * fade * fade;

        switch (effect.Kind)
        {
            case DrumEffectKind.Flash:
                frame.Effects.Add(new EffectItem(EffectShape.Glow, centre, radius * (0.55f + 0.45f * eased), 0, hit.Colour, strength * MathF.Pow(fade, 1.5f)));
                break;

            case DrumEffectKind.Shockwave:
            {
                float stroke = Math.Max(0.5f, (float)effect.Thickness * h * (0.5f + 0.5f * velocity) * fade);
                frame.Effects.Add(new EffectItem(EffectShape.Ring, centre, radius * (0.1f + 0.9f * eased), stroke, hit.Colour, strength * fade));
                break;
            }

            case DrumEffectKind.Particles:
            {
                int count = Math.Max(1, (int)Math.Round(Math.Max(1, effect.Count) * (0.5 + 0.5 * velocity)));
                float spin = random.Next() * MathF.Tau;
                for (int k = 0; k < count; k++)
                {
                    // Evenly spread directions, each nudged by the randomness; speeds and sizes vary with it too.
                    float angle = spin + MathF.Tau * (k + randomness * (random.Next() - 0.5f)) / count;
                    float reach = radius * (1 - randomness * 0.6f * random.Next());
                    float dot = radius * 0.1f * (1 + randomness * (random.Next() - 0.5f));
                    var at = new SKPoint(centre.X + MathF.Cos(angle) * reach * eased, centre.Y + MathF.Sin(angle) * reach * eased);
                    frame.Effects.Add(new EffectItem(EffectShape.Dot, at, Math.Max(0.5f, dot * (1 - 0.5f * p)), 0, hit.Colour, strength * fade));
                }
                break;
            }
        }
    }

    /// <summary>
    /// Where the effect's centre is on screen, worked out at the moment of the hit: across, at random within the
    /// camera's width, at the hit's beat on the active row, or fixed; down, on the active row or fixed.
    /// </summary>
    private static SKPoint Anchor(CompiledScene scene, DrumEvent hit, float randomX)
    {
        DrumEffect effect = hit.Effect;
        GridRect camera = scene.Camera.At(hit.Seconds);
        float bw = scene.BeatWidth, spacing = scene.RowSpacing;
        CompiledRow? row = null;
        if (!scene.Rows.IsDefaultOrEmpty)
        {
            int fallback = (int)Math.Round(scene.Camera.ActiveRowAt(hit.Seconds));
            row = scene.Rows[Math.Clamp(scene.RulerRowAt(hit.Seconds, fallback), 0, scene.Rows.Length - 1)];
        }

        float randomAcross = (float)((scene.Camera.CoreLeft + randomX * scene.Camera.CoreWidth) * bw);
        float x = effect.AnchorX switch
        {
            DrumAnchorX.Fixed => (float)effect.FixedX * scene.Width,
            DrumAnchorX.Beat when row is not null => Math.Clamp((float)((row.XOf(hit.Beat) - camera.X) * bw), 0, scene.Width),
            _ => randomAcross
        };
        float y = effect.AnchorY == DrumAnchorY.Fixed
            ? (float)effect.FixedY * scene.Height
            : (row is not null ? (float)(row.BaselineY - camera.Y * spacing) : (float)(scene.Camera.RowPosition * scene.Height))
              + (float)effect.OffsetY * scene.Height;
        return new SKPoint(x, y);
    }

    /// <summary>SplitMix64: small, fast, and the same on every platform.</summary>
    private struct SeededRandom(ulong seed)
    {
        private ulong state = seed;

        /// <summary>A number in [0, 1).</summary>
        public float Next()
        {
            ulong z = state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 40) / (float)(1UL << 24);
        }
    }
}
