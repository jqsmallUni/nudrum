using System.Text.Json.Serialization;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

/// <summary>
/// One note of the song's rhythm, as in the Transcriber: a span of the beat grid that is either sung or a rest. The
/// lyrics' syllables fill the sung notes in order (see <c>RhythmCommands.Pour</c>), so the rhythm can be built first
/// by subdividing bars and the words poured in after.
/// </summary>
/// <param name="Slide">
/// How far the singer is off the grid here, in ticks (a fraction of a beat; negative is early). The note keeps its
/// written position; it is sung at <c>Start + Slide</c>.
/// </param>
/// <param name="IsFixed">
/// The user set when this note is sung (moved its start or its timing): aligning the verse to the vocal again keeps
/// it exactly and aligns the syllables around it (Docs/PLAN.md §7, syllable alignment).
/// </param>
/// <param name="IsDoubtful">
/// Aligning the verse to the vocal placed this note but wasn't sure of it (the model heard its letters poorly there):
/// worth checking by ear. Fixing the note's timing clears it.
/// </param>
public sealed record RhythmNote(Tick Start, Tick Length, bool IsRest = false, Tick Slide = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsFixed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsDoubtful = false)
{
    [JsonIgnore]
    public Tick End => Start + Length;
}

/// <summary>
/// A word's corrected syllable split and/or pronunciation, so a word is fixed once for the whole song (or, from the
/// shared word list, for every song). <paramref name="Split"/> is the spelling with '-' between syllables
/// ("op-por-tu-ni-ty"); <paramref name="Pronunciation"/> is ARPAbet with stress ("AA2 P ER0 T UW1 N AH0 T IY0"), or
/// null to keep the dictionary's.
/// </summary>
public sealed record WordListEntry(string Split, string? Pronunciation = null);
