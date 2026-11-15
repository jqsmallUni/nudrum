using System.Collections.Immutable;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

public sealed record Drums
{
    public ImmutableArray<DrumVoice> Kit { get; init; } = [];
    public ImmutableArray<DrumHit> Hits { get; init; } = [];
}

public enum DrumKind
{
    Kick,
    Snare,
    HiHat,
    Custom
}

public sealed record DrumVoice
{
    public DrumVoiceId Id { get; init; }
    public string Name { get; init; } = "";
    public DrumKind Kind { get; init; }
    public string Colour { get; init; } = "#FFFFFF";
}

/// <summary>
/// <see cref="DetectedSeconds"/> keeps the raw detection time separately from <see cref="At"/>, so hits can be
/// re-quantised with another grid or swing without losing information.
/// </summary>
public sealed record DrumHit
{
    public DrumHitId Id { get; init; }
    public DrumVoiceId VoiceId { get; init; }
    public Tick At { get; init; }
    public float Velocity { get; init; } = 1f;
    public double? DetectedSeconds { get; init; }
    public Source Source { get; init; }
}
