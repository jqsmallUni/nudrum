using System.Collections.Immutable;
using Wordrum.Core.Model;

namespace Wordrum.Core.Editing;

/// <summary>
/// Aspect-ratio variants (Docs/PLAN.md §5.3): a variant is its own project with the source's song and look and a layout
/// of its own, and can pull the source's later changes in.
/// </summary>
public static class VariantCommands
{
    /// <summary>
    /// A new project for a canvas of <paramref name="width"/>×<paramref name="height"/>: the source's song and look, and a
    /// new layout. The camera width is scaled to the new width per height (rounded to quarter beats, at least 1 beat);
    /// the row layouts are kept; pinned rows are cleared, since they rarely suit another shape.
    /// </summary>
    public static Project MakeVariant(Project source, int width, int height, string name, string? sourceLocation)
    {
        CanvasSettings canvas = source.Visualisation.Layout.Canvas;
        double oldAspect = (double)Math.Max(1, canvas.Width) / Math.Max(1, canvas.Height);
        double newAspect = (double)Math.Max(1, width) / Math.Max(1, height);
        double factor = newAspect / oldAspect;

        PlacementSettings placement = source.Visualisation.Layout.Placement;
        StandardRegimeSettings standard = placement.Standard;

        return source with
        {
            Meta = source.Meta with
            {
                ProjectId = Guid.NewGuid(),
                Name = name,
                VariantOf = new VariantSource(source.Meta.ProjectId, sourceLocation ?? "")
            },
            Visualisation = source.Visualisation with
            {
                Layout = new VisualLayout
                {
                    Canvas = canvas with { Width = width, Height = height },
                    Placement = placement with { Standard = standard with { CameraWidth = Math.Max(1, Math.Round(standard.CameraWidth * factor * 4) / 4) } },
                    WordRows = ImmutableDictionary<WordId, WordRow>.Empty
                }
            }
        };
    }

    /// <summary>
    /// Copies the source's song (and, when <paramref name="includeLook"/>, its look) into this variant, keeping the
    /// variant's own layout and audio files. Pinned rows of words the source no longer has are dropped
    /// (<see cref="DroppedPins"/> counts them beforehand).
    /// </summary>
    public static IEditCommand PullFromSource(Project source, bool includeLook) => new EditCommand(
        includeLook ? "Pull song and look from source" : "Pull song from source",
        ChangeScope.All,
        variant =>
        {
            HashSet<WordId> words = [.. source.Song.Lyrics.AllWords().Select(w => w.Id)];
            return variant with
            {
                // Ids come from the source now, so the counter must be past both projects' ids.
                Meta = variant.Meta with { NextId = Math.Max(variant.Meta.NextId, source.Meta.NextId) },
                Song = source.Song with { Audio = variant.Song.Audio },
                Visualisation = variant.Visualisation with
                {
                    Look = includeLook ? source.Visualisation.Look : variant.Visualisation.Look,
                    Layout = variant.Visualisation.Layout with
                    {
                        WordRows = variant.Visualisation.Layout.WordRows.Where(r => words.Contains(r.Key)).ToImmutableDictionary()
                    }
                }
            };
        });

    /// <summary>How many of the variant's pinned rows belong to words the source no longer has.</summary>
    public static int DroppedPins(Project variant, Project source)
    {
        HashSet<WordId> words = [.. source.Song.Lyrics.AllWords().Select(w => w.Id)];
        return variant.Visualisation.Layout.WordRows.Keys.Count(w => !words.Contains(w));
    }
}
