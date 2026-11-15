using System.Collections.Immutable;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

/// <summary>What happens in the music: the transcription. Never holds anything about how it looks.</summary>
public sealed record Song
{
    public AudioSource? Audio { get; init; }
    public TempoMap TempoMap { get; init; } = new();
    public ImmutableArray<Section> Sections { get; init; } = [];
    public Lyrics Lyrics { get; init; } = new();
    public ImmutableArray<RhymeGroup> Rhymes { get; init; } = [];
    public Drums Drums { get; init; } = new();
}

/// <summary>The mix. <see cref="Path"/> is relative to the project folder when the audio was copied into it.</summary>
public sealed record AudioSource
{
    public string Path { get; init; } = "";
    public string ContentHash { get; init; } = "";
    public double DurationSeconds { get; init; }
    public int SampleRate { get; init; }
    public Stems Stems { get; init; } = new();
}

/// <summary>Optional separated tracks from an external separator (Docs/PLAN.md §7.1).</summary>
public sealed record Stems
{
    public StemFile? Vocals { get; init; }
    public StemFile? Drums { get; init; }
}

/// <summary><see cref="OffsetSeconds"/> lines the stem up with the mix, in case the separator padded the start.</summary>
public sealed record StemFile(string Path, string ContentHash, double OffsetSeconds = 0);

public enum DisplayBreak
{
    /// <summary>Keep scrolling the previous section's rows.</summary>
    Continue,

    /// <summary>Start the section on an empty screen.</summary>
    Clear
}

public sealed record Section
{
    public SectionId Id { get; init; }
    public string Name { get; init; } = "";
    public Tick Start { get; init; }
    public Tick End { get; init; }
    public DisplayBreak DisplayBreak { get; init; }
}

/// <summary>Which syllables rhyme. How a group looks lives in <c>VisualLook</c>, so a group can guide line breaking unhighlighted.</summary>
public sealed record RhymeGroup
{
    public RhymeGroupId Id { get; init; }
    public string Name { get; init; } = "";
    public ImmutableArray<RhymeMember> Members { get; init; } = [];
}

public sealed record RhymeMember(SyllableId SyllableId, Source Source = Source.Manual);
