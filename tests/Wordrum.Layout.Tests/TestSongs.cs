using System.Collections.Immutable;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Layout.Tests;

/// <summary>Builds small projects for layout tests. Each phrase is a list of words; each word a list of syllables.</summary>
internal static class TestSongs
{
    public sealed record Syl(string Text, double Onset, double Beats);

    /// <summary>A 120 BPM 4/4 song (one beat = 0.5 s) with one section per <paramref name="sections"/> entry.</summary>
    public static Project Build(Syl[][][] phrases, RulerSettings? ruler = null, (double StartBeat, double EndBeat, DisplayBreak Break)[]? sections = null)
    {
        int id = 1;
        var builtPhrases = phrases.Select(words => new Phrase
        {
            Id = new PhraseId(id++),
            Words = [.. words.Select(syllables => new Word
            {
                Id = new WordId(id++),
                Syllables = [.. syllables.Select(s => new Syllable
                {
                    Id = new SyllableId(id++),
                    Text = s.Text,
                    Onset = Tick.FromBeats(s.Onset),
                    Duration = Tick.FromBeats(s.Beats)
                })]
            })]
        }).ToImmutableArray();

        ImmutableArray<Section> builtSections = sections is null
            ? []
            : [.. sections.Select(s => new Section
            {
                Id = new SectionId(id++),
                Name = "S",
                Start = Tick.FromBeats(s.StartBeat),
                End = Tick.FromBeats(s.EndBeat),
                DisplayBreak = s.Break
            })];

        return new Project
        {
            Meta = new ProjectMeta { Name = "Test", NextId = id },
            Song = new Song
            {
                TempoMap = TempoMap.Constant(120, 0, 64),
                Sections = builtSections,
                Lyrics = new Lyrics { Phrases = builtPhrases }
            },
            Visualisation = new Visualisation
            {
                Layout = new VisualLayout { Ruler = ruler ?? new RulerSettings() }
            }
        };
    }

    /// <summary>One-syllable words.</summary>
    public static Syl[] W(string text, double onset, double beats) => [new Syl(text, onset, beats)];

    /// <param name="placement">Where the downbeat sits as a fraction of the screen (stored as beats: placement × screen).</param>
    public static RulerSettings RulerOf(double screen, double loop, double placement) => new()
    {
        ScreenWidth = ParamTrack<double>.Constant(screen),
        LoopWidth = ParamTrack<double>.Constant(loop),
        Downbeat = ParamTrack<double>.Constant(placement * screen)
    };
}
