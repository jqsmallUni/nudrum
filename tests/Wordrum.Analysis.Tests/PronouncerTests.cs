using System.Collections.Immutable;
using Wordrum.Analysis.Language;
using Wordrum.Core.Model;

namespace Wordrum.Analysis.Tests;

public class PronouncerTests
{
    private static readonly Pronouncer Pronouncer = new();

    [Fact]
    public void The_dictionary_loads()
    {
        Assert.True(CmuDictionary.Default.Count > 120_000); // 135k lines, some of them alternative pronunciations
        Assert.Equal("B L AA1 K", string.Join(' ', CmuDictionary.Default.Lookup("block")[0]));
    }

    [Theory]
    [InlineData("opportunity", "op-por-tu-ni-ty")]
    [InlineData("preparation", "pre-pa-ra-tion")]
    [InlineData("block", "block")]
    [InlineData("table", "ta-ble")]
    [InlineData("little", "lit-tle")]
    [InlineData("father", "fa-ther")]
    [InlineData("pocket", "pock-et")]
    [InlineData("jumped", "jumped")]
    [InlineData("idea", "i-de-a")]
    [InlineData("monster", "mon-ster")]
    [InlineData("hundred", "hun-dred")]
    [InlineData("withdrawals", "with-draw-als")]
    [InlineData("didn't", "did-n't")]
    public void Splits_known_words(string word, string split)
    {
        WordReading reading = Pronouncer.Read(word);

        Assert.Equal(split, reading.Split);
        Assert.Equal(ReadingSource.Dictionary, reading.Source);
        Assert.False(reading.IsFlagged);
    }

    [Fact]
    public void Gives_each_syllable_its_sound()
    {
        WordReading reading = Pronouncer.Read("block");
        SyllableSound sound = Assert.Single(reading.Syllables).Sound;

        Assert.Equal(["B", "L"], sound.Onset.ToArray());
        Assert.Equal("AA", sound.Nucleus);
        Assert.Equal(["K"], sound.Coda.ToArray());
        Assert.Equal(1, sound.Stress);
    }

    [Fact]
    public void Consonants_between_vowels_go_to_the_next_syllable_when_they_can_start_one()
    {
        // "extra": EH1 K S T R AH0 → ek-stra (S T R is a legal onset; K S T R isn't).
        var sounds = Syllabifier.Split(["EH1", "K", "S", "T", "R", "AH0"]);

        Assert.Equal(["K"], sounds[0].Coda.ToArray());
        Assert.Equal(["S", "T", "R"], sounds[1].Onset.ToArray());
    }

    [Fact]
    public void Dropped_g_words_use_the_ing_word_sung_with_n()
    {
        WordReading reading = Pronouncer.Read("goin'");

        Assert.Equal("go-in'", reading.Split);
        Assert.Equal("IH", reading.Syllables[1].Sound.Nucleus);
        Assert.Equal(["N"], reading.Syllables[1].Sound.Coda.ToArray());
        Assert.False(reading.IsFlagged);
    }

    [Theory]
    [InlineData("tha")]
    [InlineData("'cause")]
    [InlineData("blocks")]
    [InlineData("Rapper's")]
    public void Rap_spellings_plurals_and_possessives_are_found(string word)
    {
        Assert.NotEqual(ReadingSource.Guess, Pronouncer.Read(word).Source);
    }

    [Fact]
    public void Unknown_words_are_guessed_and_flagged()
    {
        WordReading reading = Pronouncer.Read("skrrtington");

        Assert.Equal(ReadingSource.Guess, reading.Source);
        Assert.True(reading.IsFlagged);
        Assert.True(reading.Syllables.Length >= 2);
        Assert.Equal(1, reading.Syllables[0].Sound.Stress);
    }

    [Fact]
    public void The_songs_word_list_wins_then_the_shared_one()
    {
        var song = ImmutableDictionary<string, WordListEntry>.Empty.Add("drizzy", new WordListEntry("driz-zy", "D R IH1 Z IY0"));
        var shared = ImmutableDictionary<string, WordListEntry>.Empty
            .Add("drizzy", new WordListEntry("drizzy"))
            .Add("opportunity", new WordListEntry("oppor-tunity"));

        WordReading fromSong = Pronouncer.Read("Drizzy", song, shared);
        Assert.Equal("Driz-zy", fromSong.Split);                 // the occurrence's own capitals
        Assert.Equal(ReadingSource.WordList, fromSong.Source);
        Assert.Equal("IH", fromSong.Syllables[0].Sound.Nucleus);

        WordReading fromShared = Pronouncer.Read("opportunity", song, shared);
        Assert.Equal("oppor-tunity", fromShared.Split);
        Assert.Equal(ReadingSource.SharedWordList, fromShared.Source);
        Assert.True(fromShared.IsFlagged);                       // 2 pieces vs 5 spoken syllables
    }

    [Fact]
    public void A_typed_split_takes_the_dictionary_sounds_when_the_counts_match()
    {
        WordReading reading = Pronouncer.ReadSplit("opportunity", ["o", "ppor", "tu", "ni", "ty"]);

        Assert.False(reading.IsFlagged);
        Assert.Equal("o-ppor-tu-ni-ty", reading.Split);
        Assert.Equal("UW", reading.Syllables[2].Sound.Nucleus);
    }

    [Theory]
    [InlineData("Shawty!", "shawty")]
    [InlineData("'cause,", "'cause")]
    [InlineData("goin'", "goin'")]
    public void Word_keys_keep_apostrophes_and_drop_other_punctuation(string word, string key)
    {
        Assert.Equal(key, Pronouncer.WordKey(word));
    }
}
