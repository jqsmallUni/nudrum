using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering;

/// <summary>
/// Drum effects for one frame (Docs/PLAN.md §6.6): every hit whose effect is still running adds its shapes. Where an
/// effect is anchored is worked out at the moment of the hit. An effect anchored to the active row (at the hit's beat,
/// or on the row) belongs to that row: it moves with it as the display scrolls, like the lyrics. A fixed anchor stays
/// put on screen. Random variation comes from the hit's seed, drawn in a fixed order, so a frame looks the same every
/// time it's evaluated.
/// </summary>
public static class DrumEffects
{
    /// <summary>How long a point takes to pop in, in seconds.</summary>
    private const float PointAppearSeconds = 0.08f;

    /// <summary>The share of a point's lifetime spent fading out, at the end.</summary>
    private const float PointFadeShare = 0.35f;

    public static void Add(FrameDescription frame, CompiledScene scene, double seconds)
    {
        if (scene.Drums is not { } track || track.Events.IsDefaultOrEmpty)
            return;
        int end = track.FirstAtOrAfter(seconds + 1e-9);
        GridRect camera = scene.Camera.At(seconds);
        for (int i = track.FirstAtOrAfter(seconds - track.LongestLifetime); i < end; i++)
        {
            DrumEvent hit = track.Events[i];
            double age = seconds - hit.Seconds;
            if (age < 0 || age >= hit.Effect.Lifetime)
                continue;
            AddEffect(frame, scene, camera, hit, (float)age);
        }
    }

    private static void AddEffect(FrameDescription frame, CompiledScene scene, GridRect camera, DrumEvent hit, float age)
    {
        DrumEffect effect = hit.Effect;
        var random = new SeededRandom(hit.Seed);
        float h = scene.Height, randomness = (float)Math.Clamp(effect.Randomness, 0, 1), velocity = Math.Clamp(hit.Velocity, 0, 1);
        float p = age / (float)effect.Lifetime;

        // Where and how big this hit's effect is: decided once, from the seed (always drawn in this order).
        SKPoint centre = Anchor(scene, camera, hit, random.Next());
        float sizeJitter = 1 + randomness * 0.7f * (random.Next() - 0.5f);
        float radius = (float)effect.Size * h * (0.6f + 0.4f * velocity) * sizeJitter;
        float jitter = effect.Kind == DrumEffectKind.Point ? Math.Max(radius * 4, 0.02f * h) : radius;
        centre.X += randomness * jitter * 0.8f * (random.Next() * 2 - 1);
        centre.Y += randomness * jitter * 0.8f * (random.Next() * 2 - 1);
        float strength = (float)Math.Clamp(effect.Intensity, 0, 1) * velocity;
        float fade = 1 - p, eased = 1 - fade * fade * fade;

        switch (effect.Kind)
        {
            case DrumEffectKind.Point:
            {
                // Pops in (a small overshoot), holds, then fades over the end of its life. Softer hits are fainter,
                // as on the Drums page, and only a little smaller.
                float t = Math.Min(1, age / PointAppearSeconds);
                float pop = t < 1 ? t * (1.25f - 0.25f * t) : 1;
                float alpha = p < 1 - PointFadeShare ? 1 : (1 - p) / PointFadeShare;
                float pointRadius = (float)effect.Size * h * (0.85f + 0.15f * velocity) * sizeJitter;
                frame.Effects.Add(new EffectItem(EffectShape.Dot, centre, pointRadius * pop, 0, hit.Colour, (float)Math.Clamp(effect.Intensity, 0, 1) * (0.35f + 0.65f * velocity) * alpha));
                break;
            }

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
    /// Where the effect's centre is on screen now. Across: at the hit's beat on the row that was active at the hit, at
    /// random within the camera's width at that moment, or fixed. Down: on that row (plus the offset), or fixed. The
    /// row-based ones are positions in the world, so they move with the camera like the lyrics do.
    /// </summary>
    private static SKPoint Anchor(CompiledScene scene, GridRect now, DrumEvent hit, float randomX)
    {
        DrumEffect effect = hit.Effect;
        GridRect then = scene.Camera.At(hit.Seconds);
        float bw = scene.BeatWidth, spacing = scene.RowSpacing;
        CompiledRow? row = RowOf(scene, hit);

        // Across, in grid x: where the beat falls on the row (kept on the screen as it was at the hit), or anywhere
        // in the camera's own width at the hit.
        double randomGridX = then.X + scene.Camera.CoreLeft + randomX * scene.Camera.CoreWidth;
        double? gridX = effect.AnchorX switch
        {
            DrumAnchorX.Fixed => null,
            DrumAnchorX.Beat when row is not null => Math.Clamp(row.XOf(hit.Beat), then.X, then.X + then.Width),
            _ => randomGridX
        };
        float x = gridX is { } gx ? (float)((gx - now.X) * bw) : (float)effect.FixedX * scene.Width;

        // Down, in world y: the row's baseline (without rows, where the active row sits on screen at the hit).
        float offset = (float)effect.OffsetY * scene.Height;
        float y = effect.AnchorY == DrumAnchorY.Fixed
            ? (float)effect.FixedY * scene.Height
            : row is not null
                ? (float)(row.BaselineY - now.Y * spacing) + offset
                : (float)((then.Y - now.Y) * spacing + scene.Camera.RowPosition * scene.Height) + offset;
        return new SKPoint(x, y);
    }

    /// <summary>
    /// The row a hit belongs to: the one whose beats include the hit's beat, so its effect lines up with the lyrics
    /// sung on that beat. When that row is more than a row away from the active one (drums with no lyrics nearby, such
    /// as an intro), the active row instead. Null when there are no rows.
    /// </summary>
    private static CompiledRow? RowOf(CompiledScene scene, DrumEvent hit)
    {
        if (scene.Rows.IsDefaultOrEmpty)
            return null;
        int fallback = (int)Math.Round(scene.Camera.ActiveRowAt(hit.Seconds));
        int active = Math.Clamp(scene.RulerRowAt(hit.Seconds, fallback), 0, scene.Rows.Length - 1);

        int lo = 0, hi = scene.Rows.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (scene.Rows[mid].StartBeat <= hit.Beat + 1e-9)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return scene.Rows[found >= 0 && Math.Abs(found - active) <= 1 ? found : active];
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
