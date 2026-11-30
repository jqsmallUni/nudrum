using Wordrum.Analysis.Language;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Workspace;

/// <summary>
/// Runs the rhyme suggester over a song (Docs/PLAN.md §7): each verse on its own, every syllable read as the Syllables
/// page reads it (the dictionary and word lists, split as the song splits it, with the syllable's own corrections).
/// </summary>
public static class RhymeSuggestions
{
    private static readonly Lazy<Pronouncer> Pronouncer = new(() => new Pronouncer());

    public static IReadOnlyList<VerseCommands.SuggestedRhyme> For(Project project, IReadOnlyDictionary<string, WordListEntry>? sharedWords = null)
    {
        var batches = new List<(string Label, List<RhymeSyllable> Syllables)>();
        var bySection = new Dictionary<SectionId, List<RhymeSyllable>>();
        var outside = new List<RhymeSyllable>();
        int wordIndex = 0;
        foreach (Phrase phrase in project.Song.Lyrics.Phrases)
        {
            for (int w = 0; w < phrase.Words.Length; w++, wordIndex++)
            {
                Word word = phrase.Words[w];
                if (word.Syllables.IsDefaultOrEmpty)
                    continue;
                WordReading reading = Pronouncer.Value.ReadSplit(word.Text, [.. word.Syllables.Select(s => s.Text)], project.Song.WordList, sharedWords);
                for (int i = 0; i < word.Syllables.Length && i < reading.Syllables.Length; i++)
                {
                    Syllable syllable = word.Syllables[i];
                    if (!syllable.IsPlaced)
                        continue;
                    bool endsLine = w == phrase.Words.Length - 1 && i == word.Syllables.Length - 1;
                    var item = new RhymeSyllable(syllable.Id, Apply(reading.Syllables[i].Sound, syllable.SoundOverride), syllable.SungOnset.Beats, word.Text, wordIndex, endsLine);
                    Section? section = project.Song.Sections.FirstOrDefault(s => syllable.Onset >= s.Start && syllable.Onset < s.End);
                    if (section is null)
                        outside.Add(item);
                    else if (bySection.TryGetValue(section.Id, out var list))
                        list.Add(item);
                    else
                        bySection[section.Id] = [item];
                }
            }
        }
        foreach (Section section in project.Song.Sections)
        {
            if (bySection.TryGetValue(section.Id, out var list))
                batches.Add((section.Name, list));
        }
        batches.Add(("", outside));

        var suggestions = new List<VerseCommands.SuggestedRhyme>();
        bool named = batches.Count(b => b.Syllables.Count > 0) > 1;
        foreach ((string label, List<RhymeSyllable> verse) in batches)
        {
            verse.Sort((a, b) => a.Beat.CompareTo(b.Beat));
            foreach (RhymeSuggestion s in RhymeSuggester.Suggest(verse))
                suggestions.Add(new VerseCommands.SuggestedRhyme(named && label.Length > 0 ? $"{label}: {Name(s.Key)}" : Name(s.Key), s.Members));
        }
        return suggestions;
    }

    /// <summary>"EH" → "EH rhyme"; a multi-syllable rhyme's follow-on "EH+" → "EH rhyme, 2nd syllable".</summary>
    private static string Name(string key) =>
        key.EndsWith('+') ? $"{key.TrimEnd('+')} rhyme, 2nd syllable" : $"{key} rhyme";

    private static SyllableSound Apply(SyllableSound sound, SyllableSoundOverride? o) => o is null
        ? sound
        : new SyllableSound(
            o.Onset is { } onset ? [.. onset] : sound.Onset,
            o.Nucleus ?? sound.Nucleus,
            o.Coda is { } coda ? [.. coda] : sound.Coda,
            o.Stress ?? sound.Stress);
}
