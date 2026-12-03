using SkiaSharp;
using Wordrum.Core.Model;
using Wordrum.Layout.Placement;
using Wordrum.Layout.Scene;

namespace Wordrum.Rendering;

/// <summary>
/// The drum overlay for one frame (Docs/PLAN.md §6.6): each hit whose symbol is still on screen adds it. A symbol sits
/// at its hit's beat on the row of words that holds that beat (or a row the user moved it to), at its voice's height against the words (measured in
/// text sizes), and moves with the row as the display scrolls. It arrives as its hit plays (fading in, moving into place along its in velocity and
/// swelling briefly), holds, then fades out over the last quarter of its lifetime.
/// </summary>
public static class DrumSymbols
{
    /// <summary>How long a symbol takes to fade in, in seconds.</summary>
    private const double AppearSeconds = 0.05;

    /// <summary>The share of the lifetime spent fading out, at the end.</summary>
    private const double FadeShare = 0.25;

    /// <summary>How long a symbol that leaves with its row takes to fade, in seconds.</summary>
    private const double RowFadeSeconds = 0.22;

    public static void Add(FrameDescription frame, CompiledScene scene, double seconds)
    {
        if (scene.Drums is not { } track || track.Events.IsDefaultOrEmpty)
            return;
        int end = track.FirstAtOrAfter(seconds + 1e-9);
        GridRect camera = scene.Camera.At(seconds);
        double beatNow = scene.TempoMap.BeatAtSeconds(seconds);
        for (int i = track.FirstAtOrAfter(seconds - track.LongestLifetime); i < end; i++)
        {
            DrumEvent hit = track.Events[i];
            if (seconds < hit.Seconds || seconds >= hit.EndSeconds)
                continue;
            AddSymbol(frame, scene, camera, track.TextSize, hit, seconds, Math.Max(0, beatNow - hit.Beat), track.Loop);
        }
    }

    private static void AddSymbol(FrameDescription frame, CompiledScene scene, GridRect camera, float em, DrumEvent hit, double seconds, double ageBeats, bool loop)
    {
        DrumSymbol symbol = hit.Symbol;
        double ageSeconds = seconds - hit.Seconds;
        float velocity = Math.Clamp(hit.Velocity, 0, 1);
        int? row = RowIndex(scene, hit);
        SKPoint rest = Rest(scene, camera, em, hit, row), centre = rest;

        // The entrance: moving at the in velocity as it appears, slowing to a stop at its place after InBeats. So it
        // starts v·T/2 back along its path, and is (T − a)²·v / 2T short of its place at age a.
        double inBeats = Math.Max(0, symbol.InBeats);
        if (inBeats > 0 && ageBeats < inBeats)
        {
            double behind = (inBeats - ageBeats) * (inBeats - ageBeats) / (2 * inBeats);
            centre.X -= (float)(symbol.InVelocityX * behind * em);
            centre.Y += (float)(symbol.InVelocityY * behind * em); // positive is up, and screen y grows downwards
        }

        // Fading: in at once, out over the last quarter of the lifetime, or as the next row starts for symbols that
        // leave with their row.
        double appear = Math.Min(1, ageSeconds / AppearSeconds), fade = 1;
        if (!symbol.LivesForever)
        {
            double lifetime = symbol.LifetimeBeats, fadeFrom = lifetime * (1 - FadeShare);
            fade = ageBeats <= fadeFrom ? 1 : Math.Max(0, (lifetime - ageBeats) / (lifetime - fadeFrom));
        }
        if (symbol.FadeWithRow && row is int r && r + 1 < scene.Rows.Length && scene.Rows[r + 1].ActiveFrom > hit.Seconds)
        {
            double gone = (seconds - scene.Rows[r + 1].ActiveFrom) / RowFadeSeconds;
            if (gone > 0)
                fade = Math.Min(fade, 1 - EaseOut(Math.Min(1, gone)));
        }
        float alpha = (float)(appear * fade * Math.Clamp(symbol.Opacity, 0, 1)) * (0.35f + 0.65f * velocity);

        float size = (float)symbol.Size * em * PopScale(Math.Max(0, symbol.Pop), ageSeconds);
        float rotation = (float)(symbol.SpinDegrees * SpinShare(ageSeconds));
        SKColor colour = hit.WordColour ?? hit.Colour;
        if (alpha <= 0.002f || size <= 0)
            return;
        var item = new SymbolItem(symbol.Shape, centre, size, symbol.Outline, colour, alpha, symbol.Invert, hit.Hit)
        {
            Rotation = rotation,
            Glow = (float)Math.Clamp(symbol.Glow, 0, 1),
            GlowRadius = (float)Math.Max(0, symbol.GlowRadius) * em,
            Blur = (float)Math.Max(0, symbol.Blur) * em
        };
        frame.Symbols.Add(item);

        // Loop: the same symbol, moving and fading together, on the other rows of its section that show its beat on
        // screen now (a beat near a row's end is also in the padding at the start of the next, and the other way round).
        if (!loop || row is not int main)
            return;
        SKPoint moved = new(centre.X - rest.X, centre.Y - rest.Y);
        for (int other = Math.Max(0, main - LoopReach); other <= Math.Min(scene.Rows.Length - 1, main + LoopReach); other++)
        {
            if (other == main || scene.Rows[other].Section != scene.Rows[main].Section || scene.Rows[other].HiddenFrom <= seconds)
                continue;
            SKPoint at = Rest(scene, camera, em, hit, other);
            at.Offset(moved);
            if (at.X >= -size && at.X <= scene.Width + size && at.Y >= -size && at.Y <= scene.Height + size)
                frame.Symbols.Add(item with { Centre = at });
        }
    }

    /// <summary>How many rows either side of its own a looped symbol is looked for on.</summary>
    private const int LoopReach = 4;

    /// <summary>
    /// The pop's size over time, after the designs: from 15% to 1 + pop in 60 ms, down to 1 − 0.3 × pop by 140 ms, and
    /// settled at full size by 220 ms, easing in and out between. With no pop it's full size at once.
    /// </summary>
    public static float PopScale(double pop, double ageSeconds)
    {
        if (pop <= 0)
            return 1;
        ReadOnlySpan<(double T, double Scale)> keys = [(0, 0.15), (0.06, 1 + pop), (0.14, 1 - 0.3 * pop), (0.22, 1)];
        return (float)Keyframes(keys, ageSeconds);
    }

    /// <summary>The share of the spin still left: all of it at the hit, swinging a quarter past upright at 160 ms, upright by 300 ms.</summary>
    public static double SpinShare(double ageSeconds)
    {
        ReadOnlySpan<(double T, double Share)> keys = [(0, 1), (0.16, -0.24), (0.3, 0)];
        return Keyframes(keys, ageSeconds);
    }

    /// <summary>Eases in and out between keyframes; holds the first before them and the last after.</summary>
    internal static double Keyframes(ReadOnlySpan<(double T, double Value)> keys, double t)
    {
        if (t <= keys[0].T)
            return keys[0].Value;
        for (int k = 1; k < keys.Length; k++)
        {
            if (t < keys[k].T)
            {
                double u = (t - keys[k - 1].T) / (keys[k].T - keys[k - 1].T);
                double eased = u * u * (3 - 2 * u);
                return keys[k - 1].Value + (keys[k].Value - keys[k - 1].Value) * eased;
            }
        }
        return keys[^1].Value;
    }

    private static double EaseOut(double u) => 1 - (1 - u) * (1 - u);

    /// <summary>
    /// Where the symbol settles on screen now: across at the hit's beat on its row, down at its height against that
    /// row's baseline. Both are world positions, so it moves with the words as the camera does. Without rows of lyrics
    /// the beats wrap across the camera's width, at the active row's height.
    /// </summary>
    private static SKPoint Rest(CompiledScene scene, GridRect camera, float em, DrumEvent hit, int? rowIndex)
    {
        float bw = scene.BeatWidth, spacing = scene.RowSpacing;
        float below = (float)hit.Symbol.Y * em;
        if (rowIndex is int index && scene.Rows[index] is { } row)
            return new SKPoint((float)((row.XOf(hit.Beat) - camera.X) * bw), row.BaselineY - (float)(camera.Y * spacing) + below);

        double width = Math.Max(1e-6, scene.Camera.CoreWidth);
        double across = scene.Camera.CoreLeft + (hit.Beat % width + width) % width;
        return new SKPoint((float)(across * bw), (float)(scene.Camera.RowPosition * scene.Height) + below);
    }

    /// <summary>The row a hit's symbol is drawn on: its default row, moved by the user's <see cref="DrumEvent.RowShift"/>.</summary>
    private static int? RowIndex(CompiledScene scene, DrumEvent hit) =>
        DefaultRow(scene, hit) is int row ? Math.Clamp(row + hit.RowShift, 0, scene.Rows.Length - 1) : null;

    /// <summary>
    /// The row a hit's symbol goes on unless the user moves it, or null when there are no rows. Of the rows that hold
    /// its beat (with rows that overlap, a beat is at the end of one row and the start of the next), the one being sung
    /// when the hit plays, so the symbol sits with the words around it; else the one nearest it. When no row holds the
    /// beat (an intro with no lyrics), the row being sung.
    /// </summary>
    public static int? DefaultRow(CompiledScene scene, DrumEvent hit)
    {
        if (scene.Rows.IsDefaultOrEmpty)
            return null;
        int fallback = (int)Math.Round(scene.Camera.ActiveRowAt(hit.Seconds));
        int active = Math.Clamp(scene.RulerRowAt(hit.Seconds, fallback), 0, scene.Rows.Length - 1);
        int best = -1;
        for (int r = 0; r < scene.Rows.Length; r++)
        {
            if (scene.Rows[r].Holds(hit.Beat) && (best < 0 || Math.Abs(r - active) < Math.Abs(best - active)))
                best = r;
        }
        return best >= 0 && Math.Abs(best - active) <= 1 ? best : active;
    }

    /// <summary>
    /// Where a hit sits by default: its row and how many beats into that row. Hits of one voice with the same place in
    /// their rows are the "same" hit from row to row, for moving them all at once.
    /// </summary>
    public static (int Row, double BeatInRow)? DefaultPlace(CompiledScene scene, DrumEvent hit) =>
        DefaultRow(scene, hit) is int row ? (row, hit.Beat - scene.Rows[row].StartBeat) : null;
}
