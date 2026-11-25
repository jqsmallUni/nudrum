using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Wordrum.Core.Time;

namespace Wordrum.Core.Model;

public sealed record Lyrics
{
    public ImmutableArray<Phrase> Phrases { get; init; } = [];

    public IEnumerable<Word> AllWords() => Phrases.SelectMany(phrase => phrase.Words);

    public IEnumerable<Syllable> AllSyllables() => AllWords().SelectMany(word => word.Syllables);

    public Syllable? FindSyllable(SyllableId id) => AllSyllables().FirstOrDefault(syllable => syllable.Id == id);

    /// <summary>Replaces one syllable. Returns this same instance when the ID isn't found, which callers treat as "no change".</summary>
    public Lyrics UpdateSyllable(SyllableId id, Func<Syllable, Syllable> update)
    {
        for (int p = 0; p < Phrases.Length; p++)
        {
            Phrase phrase = Phrases[p];
            for (int w = 0; w < phrase.Words.Length; w++)
            {
                Word word = phrase.Words[w];
                for (int s = 0; s < word.Syllables.Length; s++)
                {
                    if (word.Syllables[s].Id != id)
                        continue;

                    Word newWord = word with { Syllables = word.Syllables.SetItem(s, update(word.Syllables[s])) };
                    Phrase newPhrase = phrase with { Words = phrase.Words.SetItem(w, newWord) };
                    return this with { Phrases = Phrases.SetItem(p, newPhrase) };
                }
            }
        }

        return this;
    }
}

public sealed record Phrase
{
    public PhraseId Id { get; init; }
    public ImmutableArray<Word> Words { get; init; } = [];
}

public sealed record Word
{
    public WordId Id { get; init; }

    /// <summary>Punctuation that followed the word in the lyrics (e.g. ","). Used for line breaking.</summary>
    public string Punctuation { get; init; } = "";

    public ImmutableArray<Syllable> Syllables { get; init; } = [];

    /// <summary>The syllables' text joined; the syllables are the only stored copy.</summary>
    [JsonIgnore]
    public string Text => string.Concat(Syllables.Select(syllable => syllable.Text));
}

public sealed record Syllable
{
    public SyllableId Id { get; init; }
    public string Text { get; init; } = "";
    public Tick Onset { get; init; }
    public Tick Duration { get; init; }

    /// <summary>Off-grid timing from the rhythm note it fills: sung at <c>Onset + Slide</c>. See <see cref="RhythmNote"/>.</summary>
    public Tick Slide { get; init; }

    /// <summary>The entrance transition period before the onset. Null means "work it out from the tempo".</summary>
    public Tick? LeadIn { get; init; }

    /// <summary>The user's corrections to the dictionary pronunciation. Null fields keep the dictionary value.</summary>
    public SyllableSoundOverride? SoundOverride { get; init; }

    public double? DetectedOnsetSeconds { get; init; }
    public Source Source { get; init; }

    [JsonIgnore]
    public Tick End => Onset + Duration;

    /// <summary>When it's actually sung: the grid position plus the slide.</summary>
    [JsonIgnore]
    public Tick SungOnset => Onset + Slide;

    /// <summary>A syllable the rhythm has no sung note for yet; it isn't shown.</summary>
    [JsonIgnore]
    public bool IsPlaced => Duration > Tick.Zero;
}

/// <summary>
/// A syllable's sound in ARPAbet (CMUdict's symbols): onset consonants, nucleus vowel, coda consonants and stress
/// (0, 1 or 2). Rhyme matching compares nucleus and coda. Each field overrides the dictionary only when set.
/// </summary>
public sealed record SyllableSoundOverride
{
    public ImmutableList<string>? Onset { get; init; }
    public string? Nucleus { get; init; }
    public ImmutableList<string>? Coda { get; init; }
    public int? Stress { get; init; }
}
