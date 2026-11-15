namespace Wordrum.App.Legacy.Models;

public sealed class VerseDocument(string sourceText)
{
    public string SourceText { get; private set; } = sourceText;
    public VerseStream? Verse { get; private set; }

    public void UpdateSourceText(string value) => SourceText = value;

    public void SetVerse(VerseStream verse)
    {
        Verse = verse;
        SourceText = VerseTextParse.VerseStreamToParsedText(verse);
    }
}
