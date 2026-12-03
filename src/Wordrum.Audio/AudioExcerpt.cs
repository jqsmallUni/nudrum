namespace Wordrum.Audio;

/// <summary>
/// Parts of a recording joined into one shorter clip, so slow processing (stem separation) only runs where it's needed,
/// and the processed clip can be put back at the original times. Each range is widened by <c>padSeconds</c> either
/// side (merging ranges that then overlap), and pieces are separated by <c>gapSeconds</c> of silence so one piece's
/// sound doesn't bleed into the next.
/// </summary>
public sealed class AudioExcerpt
{
    /// <summary>One piece: <see cref="Frames"/> frames from <see cref="SourceFrame"/> in the original, at <see cref="ExcerptFrame"/> in the clip.</summary>
    public readonly record struct Piece(long SourceFrame, long ExcerptFrame, long Frames);

    private AudioExcerpt(DecodedAudio source, DecodedAudio audio, IReadOnlyList<Piece> pieces)
    {
        Source = source;
        Audio = audio;
        Pieces = pieces;
    }

    public DecodedAudio Source { get; }

    /// <summary>The joined clip.</summary>
    public DecodedAudio Audio { get; }

    public IReadOnlyList<Piece> Pieces { get; }

    /// <summary>Seconds of the original the pieces cover.</summary>
    public double CoveredSeconds => Pieces.Sum(p => p.Frames) / (double)Source.SampleRate;

    public static AudioExcerpt Build(DecodedAudio source, IEnumerable<(double Start, double End)> ranges, double padSeconds = 1, double gapSeconds = 1)
    {
        int rate = source.SampleRate, channels = source.Channels;
        long total = source.FrameCount;

        // Widen, clamp, sort and merge (pieces closer than one gap are merged too: nothing is saved by splitting them).
        var spans = ranges
            .Select(r => (Start: Math.Clamp((long)Math.Floor((r.Start - padSeconds) * rate), 0, total), End: Math.Clamp((long)Math.Ceiling((r.End + padSeconds) * rate), 0, total)))
            .Where(r => r.End > r.Start)
            .OrderBy(r => r.Start)
            .ToList();
        long gap = (long)Math.Round(gapSeconds * rate);
        var merged = new List<(long Start, long End)>();
        foreach (var span in spans)
        {
            if (merged.Count > 0 && span.Start <= merged[^1].End + gap)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, span.End));
            else
                merged.Add(span);
        }

        var pieces = new List<Piece>();
        long at = 0;
        foreach (var (start, end) in merged)
        {
            if (pieces.Count > 0)
                at += gap;
            pieces.Add(new Piece(start, at, end - start));
            at += end - start;
        }

        var samples = new float[at * channels];
        foreach (Piece piece in pieces)
            Array.Copy(source.Samples, piece.SourceFrame * channels, samples, piece.ExcerptFrame * channels, piece.Frames * channels);
        return new AudioExcerpt(source, new DecodedAudio(rate, channels, samples), pieces);
    }

    /// <summary>
    /// The processed clip put back at the original times, as long as the original and silent elsewhere. Copes with a
    /// processed clip at another sample rate or channel count (it's resampled to the nearest frame and mixed or copied
    /// to the original's channels).
    /// </summary>
    public DecodedAudio PlaceBack(DecodedAudio processed)
    {
        int rate = Source.SampleRate, channels = Source.Channels;
        var samples = new float[Source.FrameCount * channels];
        double scale = (double)processed.SampleRate / rate;
        int inChannels = processed.Channels;
        long available = processed.FrameCount;
        foreach (Piece piece in Pieces)
        {
            for (long f = 0; f < piece.Frames; f++)
            {
                long from = (long)Math.Round((piece.ExcerptFrame + f) * scale);
                if (from >= available)
                    break;
                long to = (piece.SourceFrame + f) * channels;
                for (int c = 0; c < channels; c++)
                    samples[to + c] = processed.Samples[from * inChannels + Math.Min(c, inChannels - 1)];
            }
        }
        return new DecodedAudio(rate, channels, samples);
    }
}
