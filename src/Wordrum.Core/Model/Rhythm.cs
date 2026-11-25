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
public sealed record RhythmNote(Tick Start, Tick Length, bool IsRest = false, Tick Slide = default)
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
