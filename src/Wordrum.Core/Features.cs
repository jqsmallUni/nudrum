namespace Wordrum.Core;

/// <summary>
/// Features that are built but switched off for now, to keep the editor simple. Their code, model fields and tests
/// stay; switching one back on restores its behaviour and its UI (each hidden control is marked with a comment naming
/// the switch).
/// </summary>
public static class Features
{
    /// <summary>
    /// Styles that change with a syllable's phase: entering (the lead-in), while sung and after, song-wide
    /// (<see cref="Model.LyricDisplay.PreStyle"/>, <c>ActiveStyle</c>, <c>PostStyle</c>) and per syllable
    /// (<see cref="Model.SyllableDisplay"/>'s phase styles). Off: a syllable has one style, its own or the stressed or
    /// base style, for its whole life; phase styles already set in a project are kept but not drawn.
    /// Hidden UI: the Selection panel's Entrance / While sung / After rows, and those rows of the Style changes panel.
    /// </summary>
    public const bool PhaseStyles = false;

    /// <summary>
    /// Keyframes: values that change across the song (<see cref="Model.ParamTrack{T}"/> keys). Off: every setting is one
    /// value for the whole song. Hidden UI: the timeline's keyframe lane (<c>TimelinePanel.ShowKeyframeLane</c>) and the
    /// ◆ key buttons. The track model and its editing (<c>ParamTrackEditing</c>) stay.
    /// </summary>
    public const bool Keyframes = false;
}
