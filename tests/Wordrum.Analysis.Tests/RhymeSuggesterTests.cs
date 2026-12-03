using Wordrum.Analysis.Language;
using Wordrum.Core.Model;

namespace Wordrum.Analysis.Tests;

public class RhymeSuggesterTests
{
    private readonly Pronouncer pronouncer = new();

    // Lines of words sung one beat per syllable; words split as CMUdict splits them.
    private List<RhymeSyllable> Verse(params string[] lines)
    {
        var result = new List<RhymeSyllable>();
        int id = 1, word = 0;
        double beat = 0;
        foreach (string line in lines)
        {
            string[] words = line.Split(' ');
            for (int w = 0; w < words.Length; w++, word++)
            {
                WordReading reading = pronouncer.Read(words[w]);
                for (int s = 0; s < reading.Syllables.Length; s++)
                    result.Add(new RhymeSyllable(new SyllableId(id++), reading.Syllables[s].Sound, beat++, words[w], word, w == words.Length - 1 && s == reading.Syllables.Length - 1));
            }
        }
        return result;
    }

    private static string[] Texts(List<RhymeSyllable> verse, RhymeSuggestion group) =>
        [.. group.Members.Select(id => verse.First(s => s.Id == id).Word)];

    [Fact]
    public void Line_end_rhymes_are_grouped_by_vowel()
    {
        var verse = Verse("my mic check is life or death", "breathing a sniper's breath");

        IReadOnlyList<RhymeSuggestion> groups = RhymeSuggester.Suggest(verse);

        RhymeSuggestion eh = Assert.Single(groups, g => g.Key == "EH");
        Assert.Equal(["check", "death", "breath"], Texts(verse, eh));
    }

    [Fact]
    public void Function_words_and_repeats_are_not_rhymes()
    {
        var verse = Verse("I like the sky", "I like the sky", "I like the sky");

        Assert.Empty(RhymeSuggester.Suggest(verse));
    }

    [Fact]
    public void A_two_syllable_rhyme_groups_its_second_syllables_too()
    {
        var verse = Verse("shining like a diamond", "sneak on the island");

        IReadOnlyList<RhymeSuggestion> groups = RhymeSuggester.Suggest(verse);

        Assert.Contains(groups, g => g.Key == "AY" && Texts(verse, g).SequenceEqual(["shining", "diamond", "island"]));
        RhymeSuggestion follow = Assert.Single(groups, g => g.Key == "AY+");
        Assert.Equal(["shining", "diamond", "island"], Texts(verse, follow));
    }

    [Fact]
    public void Rhymes_too_far_apart_are_not_suggested()
    {
        var verse = Verse("check", "one two three four five six seven eight nine ten eleven twelve", "death");

        Assert.DoesNotContain(RhymeSuggester.Suggest(verse), g => g.Members.Contains(verse[0].Id));
    }
}
