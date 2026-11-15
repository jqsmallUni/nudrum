namespace Wordrum.Core.Model;

/// <summary>
/// One song and how it is visualised. Immutable: every edit produces a new snapshot (see <c>ProjectSession</c>),
/// so the render thread can hold one without locks. See Docs/PLAN.md §4.
/// </summary>
public sealed record Project
{
    public ProjectMeta Meta { get; init; } = new();
    public Song Song { get; init; } = new();
    public Visualisation Visualisation { get; init; } = new();

    public static Project CreateNew(string name) => new()
    {
        Meta = new ProjectMeta
        {
            ProjectId = Guid.NewGuid(),
            Name = name,
            RandomSeed = Random.Shared.Next()
        }
    };

    /// <summary>Takes the next unused entity ID. The returned project has the counter advanced.</summary>
    public Project AllocateId(out int id)
    {
        id = Meta.NextId;
        return this with { Meta = Meta with { NextId = id + 1 } };
    }
}

public sealed record ProjectMeta
{
    public Guid ProjectId { get; init; }
    public string Name { get; init; } = "Untitled";

    /// <summary>Seeds every random choice in the display (drum effects etc.), so preview and export always match.</summary>
    public int RandomSeed { get; init; }

    public int NextId { get; init; } = 1;

    /// <summary>Set on an aspect-ratio variant: the project it was copied from (Docs/PLAN.md §5.3).</summary>
    public VariantSource? VariantOf { get; init; }
}

public sealed record VariantSource(Guid ProjectId, string Path);
