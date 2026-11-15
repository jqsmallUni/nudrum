namespace Wordrum.App.Legacy;

public sealed class Syllable
{
	public Syllable(VerseStream verse, string text, bool connectToNext = false) {
		Verse = verse;
		Text = text;
		ConnectToNext = connectToNext;
		LengthInBeats = 0;
		BeatPosition = 0;
		Tags = [];
	}
	
	public Syllable(VerseStream verse, string text, float lengthInBeats, float positionInBeats, bool connectToNext = false)
	{
		Verse = verse;
		Text = text;
		LengthInBeats = lengthInBeats;
		BeatPosition = positionInBeats;
		ConnectToNext = connectToNext;
		Tags = [];
	}

	public string Text { get; set; }
	public float LengthInBeats { get; set; }
	public bool IsStressed { get; set; }
	public float BeatPosition { get; set; }
	public bool ConnectToNext { get; set; }
	public List<Tuple<string, float>> Tags { get; set; }

	public VerseStream Verse { get; set; }

	public float BeatPositionInBar { get {
		float pos = BeatPosition - Bar * Verse.beatsPerBar;
		return pos;
	}}

	public static int BarFromBeatPosition(float beatPosition, float beatsPerBar)
	{ return (int)float.Floor(beatPosition / beatsPerBar); }
	public int Bar { get { return BarFromBeatPosition(BeatPosition, Verse.beatsPerBar); }}

	public bool TryGetTag(string tag, out float value)
	{
		foreach ((string t, float v) in Tags) {
			if (tag.Equals(t)) {
				value = v;
				return true;
			}
		}

		value = 0;
		return false;
	}

	public float GetTag(string tag)
	{
		foreach ((string t, float v) in Tags) {
			if (tag.Equals(t)) {
				return v;
			}
		}
		return 0;
	}

	public bool HasAdditionalData => Tags.Count > 0;

	public void ToggleRhymeColour(int colourIndex)
	{
		int existingTagIndex = Tags.FindIndex(tag => tag.Item1 == "R");
		if (existingTagIndex >= 0 && (int)Tags[existingTagIndex].Item2 == colourIndex)
			Tags.RemoveAt(existingTagIndex);
		else if (existingTagIndex >= 0)
			Tags[existingTagIndex] = new("R", colourIndex);
		else
			Tags.Add(new("R", colourIndex));
	}

	public void ToggleStress()
	{
		IsStressed = !IsStressed;
	} 
}

public sealed class VerseStream
{
	public List<Syllable> Syllables { get; } = [];
	public List<string> RhymeColours { get; } = [];

	public void SetRhymeColours(IEnumerable<string> colours)
	{
		RhymeColours.Clear();
		RhymeColours.AddRange(colours);
	}

	public IEnumerable<Syllable> GetSyllables(int startIndex = 0, int length = -1)
	{
		if (startIndex < 0 || startIndex > Syllables.Count)
			throw new ArgumentOutOfRangeException(nameof(startIndex));
		if (length < -1 || (length >= 0 && startIndex + length > Syllables.Count))
			throw new ArgumentOutOfRangeException(nameof(length));

		return length == -1 ? Syllables.Skip(startIndex) : Syllables.Skip(startIndex).Take(length);
	}

	public int beatsPerBar = 4;

	public bool SyllableIntersectsBar(int i)
	{
		return Syllables[i].BeatPositionInBar + Syllables[i].LengthInBeats > beatsPerBar;
	}

}