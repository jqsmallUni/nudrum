using Wordrum.Analysis.Language;

namespace Wordrum.Analysis.Tests;

public class IpaTests
{
    [Theory]
    [InlineData("block", "ˈblɑk")]
    [InlineData("sunset", "ˈsʌnˌsɛt")]      // "set" has secondary stress
    [InlineData("about", "əˈbaʊt")]
    [InlineData("thinking", "ˈθɪŋ.kɪŋ")]
    public void Words_read_in_ipa(string word, string ipa)
    {
        WordReading reading = new Pronouncer().Read(word);
        Assert.Equal(ipa, Ipa.Of([.. reading.Syllables.Select(s => s.Sound)]));
    }

    [Fact]
    public void Every_arpabet_sound_has_an_ipa_symbol_and_an_example()
    {
        foreach (string symbol in Arpabet.Vowels.Concat(Arpabet.Consonants))
        {
            SoundInfo info = Assert.IsType<SoundInfo>(Ipa.Info(symbol));
            Assert.False(string.IsNullOrEmpty(info.Ipa));
            Assert.Contains(info.Letters, info.Example);
        }
    }

    [Fact]
    public void Unstressed_ah_and_er_are_schwas()
    {
        Assert.Equal("ʌ", Ipa.Of("AH1"));
        Assert.Equal("ə", Ipa.Of("AH0", 0));
        Assert.Equal("ɚ", Ipa.Of("ER", 0));
    }
}
