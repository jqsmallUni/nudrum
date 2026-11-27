using System.Collections.Immutable;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

/// <summary>
/// The song's drums (Docs/PLAN.md §4): the kit (one voice per sound, such as kick or snare) and the hits, each on a
/// voice at a tick. <see cref="Grid"/> is the quantise grid the Drums page snaps to.
/// </summary>
public sealed record Drums
{
    public ImmutableArray<DrumVoice> Kit { get; set; } = [];
    public ImmutableArray<DrumHit> Hits { get; set; } = [];
    public DrumGrid Grid { get; set; } = new();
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

    /// <summary>A voice's colour when it's added: one per kind, then a palette for custom voices.</summary>
    public static string DefaultColour(DrumKind kind, int index) => kind switch
    {
        DrumKind.Kick => "#E07A5F",
        DrumKind.Snare => "#3D9BE9",
        DrumKind.HiHat => "#9BE564",
        _ => CustomColours[index % CustomColours.Length]
    };

    private static readonly string[] CustomColours = ["#F2B84B", "#B48EF0", "#4FD1C5", "#F06292", "#A1887F"];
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

    /// <summary>How hard the hit is, 0..1. Effects scale with it.</summary>
    public float Velocity { get; set; } = 1f;
    public double? DetectedSeconds { get; set; }
    public Source Source { get; set; }
}

/// <summary>The Drums page's quantise grid: a division of the beat and a swing amount (0 straight, 1 dotted).</summary>
public sealed record DrumGrid
{
    public GridDivision Division { get; set; } = GridDivision.Sixteenth;

    /// <summary>0..1; about 0.67 gives a triplet feel (see <see cref="QuantizeGrid"/>).</summary>
    public double Swing { get; set; }

    public QuantizeGrid ToQuantizeGrid() => new(Division, Math.Clamp(Swing, 0, 1));
}
