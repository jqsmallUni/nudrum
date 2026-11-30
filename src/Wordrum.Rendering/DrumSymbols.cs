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

    /// <summary>How long the swell on the hit takes to settle, in seconds.</summary>
    private const double PopSeconds = 0.16;

    /// <summary>The share of the lifetime spent fading out, at the end.</summary>
    private const double FadeShare = 0.25;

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
            AddSymbol(frame, scene, camera, track.TextSize, hit, seconds - hit.Seconds, Math.Max(0, beatNow - hit.Beat));
        }
    }

    private static void AddSymbol(FrameDescription frame, CompiledScene scene, GridRect camera, float em, DrumEvent hit, double ageSeconds, double ageBeats)
    {
        DrumSymbol symbol = hit.Symbol;
        float velocity = Math.Clamp(hit.Velocity, 0, 1);
        SKPoint centre = Rest(scene, camera, em, hit);

        // The entrance: moving at the in velocity as it appears, slowing to a stop at its place after InBeats. So it
        // starts v·T/2 back along its path, and is (T − a)²·v / 2T short of its place at age a.
        double inBeats = Math.Max(0, symbol.InBeats);
        if (inBeats > 0 && ageBeats < inBeats)
        {
            double behind = (inBeats - ageBeats) * (inBeats - ageBeats) / (2 * inBeats);
            centre.X -= (float)(symbol.InVelocityX * behind * em);
            centre.Y += (float)(symbol.InVelocityY * behind * em); // positive is up, and screen y grows downwards
        }

        double lifetime = Math.Max(1e-6, symbol.LifetimeBeats);
        double appear = Math.Min(1, ageSeconds / AppearSeconds);
        double fadeFrom = lifetime * (1 - FadeShare);
        double fade = ageBeats <= fadeFrom ? 1 : Math.Max(0, (lifetime - ageBeats) / (lifetime - fadeFrom));
        float alpha = (float)(appear * fade) * (0.35f + 0.65f * velocity);
        float pop = 1 + (float)(Math.Max(0, symbol.Pop) * Math.Max(0, 1 - ageSeconds / PopSeconds));
        float size = (float)symbol.Size * em * pop;
        if (alpha > 0.002f && size > 0)
            frame.Symbols.Add(new SymbolItem(symbol.Shape, centre, size, symbol.Outline, hit.Colour, alpha, symbol.Invert, hit.Hit));
    }

    /// <summary>
    /// Where the symbol settles on screen now: across at the hit's beat on its row, down at its height against that
    /// row's baseline. Both are world positions, so it moves with the words as the camera does. Without rows of lyrics
    /// the beats wrap across the camera's width, at the active row's height.
    /// </summary>
    private static SKPoint Rest(CompiledScene scene, GridRect camera, float em, DrumEvent hit)
    {
        float bw = scene.BeatWidth, spacing = scene.RowSpacing;
        float below = (float)hit.Symbol.Y * em;
        if (RowOf(scene, hit) is { } row)
            return new SKPoint((float)((row.XOf(hit.Beat) - camera.X) * bw), row.BaselineY - (float)(camera.Y * spacing) + below);

        double width = Math.Max(1e-6, scene.Camera.CoreWidth);
        double across = scene.Camera.CoreLeft + (hit.Beat % width + width) % width;
        return new SKPoint((float)(across * bw), (float)(scene.Camera.RowPosition * scene.Height) + below);
    }

    /// <summary>The row a hit's symbol is drawn on: its default row, moved by the user's <see cref="DrumEvent.RowShift"/>.</summary>
    private static CompiledRow? RowOf(CompiledScene scene, DrumEvent hit) =>
        DefaultRow(scene, hit) is int row ? scene.Rows[Math.Clamp(row + hit.RowShift, 0, scene.Rows.Length - 1)] : null;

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
