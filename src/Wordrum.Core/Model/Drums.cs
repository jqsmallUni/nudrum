using System.Collections.Immutable;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

public sealed record Drums
{
    public ImmutableArray<DrumVoice> Kit { get; set; } = [];
    public ImmutableArray<DrumHit> Hits { get; set; } = [];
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
    public DrumVoiceId Id { get; set; }
    public string Name { get; set; } = "";
    public DrumKind Kind { get; set; }
    public string Colour { get; set; } = "#FFFFFF";
}

/// <summary>
/// <see cref="DetectedSeconds"/> keeps the raw detection time separately from <see cref="At"/>, so hits can be
/// re-quantised with another grid or swing without losing information.
/// </summary>
public sealed record DrumHit
{
    public DrumHitId Id { get; set; }
    public DrumVoiceId VoiceId { get; set; }
    public Tick At { get; set; }
    public float Velocity { get; set; } = 1f;
    public double? DetectedSeconds { get; set; }
    public Source Source { get; set; }
}
