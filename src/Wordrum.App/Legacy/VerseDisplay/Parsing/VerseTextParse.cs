using System.Globalization;
using System.Text.RegularExpressions;

namespace Wordrum.App.Legacy;

/*
PARSING INFORMATION
%X% used for enduring tags. Default %a/b% describes the length of a syllable relative to a bar
X>/<X used to indicate that a syllable should be moved left or right between a gap
(XYZ) used to indicate that syllables should be rendered as a single group
X* used to indicate a multiplier for the following group/syllable
" " used to incidate split syllables
"-" used to indicate conjoined syllables
"_" used to indicate empty syllable space
*/

public static class VerseTextParse
{
    public static void MergeVerses(VerseStream newVerse, VerseStream oldVerse, IReadOnlyList<string> retainedTags)
    {
        int newIndex = 0;
        int lastMatchedNewIndex = -1;

        foreach (Syllable oldSyllable in oldVerse.Syllables)
        {
            int matchingNewIndex = -1;
            for (int index = newIndex; index < newVerse.Syllables.Count; index++)
            {
                if (newVerse.Syllables[index].Text == oldSyllable.Text)
                {
                    matchingNewIndex = index;
                    break;
                }
            }

            if (matchingNewIndex < 0)
            {
                newIndex = lastMatchedNewIndex + 1;
                continue;
            }

            Syllable newSyllable = newVerse.Syllables[matchingNewIndex];
            foreach ((string tag, float value) in oldSyllable.Tags)
            {
                if (retainedTags.Contains(tag) && !newSyllable.Tags.Any(existingTag => existingTag.Item1 == tag))
                    newSyllable.Tags.Add(new(tag, value));
            }

            lastMatchedNewIndex = matchingNewIndex;
            newIndex = matchingNewIndex + 1;
        }
    }

    public static VerseStream ParseTaggedVerse(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ');
        List<Syllable> rawSyllables = SplitSyllables(text).Syllables;
        VerseStream parsedVerse = new();

        /* TIMING LOOP; Handle extended modifiers for rhythm lengths and single length modifiers.
        Determine the time positions of syllables. */
        int syllableCount = 0;
        float position = 0f;
        float rhythmLength = 1/4f;
        for (int i = 0; i < rawSyllables.Count; i++)
        {
            Syllable s = rawSyllables[i];
			if (string.IsNullOrEmpty(s.Text))
				continue;

            // Handle extended modifiers %X%
            if (s.Text[0] == '%' && s.Text[^1] == '%') {
                if (s.Text.Contains('/')) {
                    string numerator = s.Text[1..s.Text.IndexOf('/')];
                    string denominator = s.Text[(s.Text.IndexOf('/') + 1)..^1];
                    //DebugOutput.WriteLine("num: "+ numerator + " denom: " + denominator);
                    if (int.TryParse(numerator, out int numeratorVal) && int.TryParse(denominator, out int denominatorVal))
                        rhythmLength = (float)numeratorVal / denominatorVal;
                }

                continue;
            }

            // Handle single length modifier X*s
            int multiplierIndex = s.Text.IndexOf("*");
            float multiplier = 1f;
            if (multiplierIndex > 0) {
                int a = 0;
                while (a < s.Text.Length && "<>()".Contains(s.Text[a])) a++;
                _ = float.TryParse(s.Text[a..multiplierIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier);
                s.Text = s.Text[0..a] + s.Text[(multiplierIndex + 1)..];
            }

            if (s.Text.EndsWith('.'))
            {
                s.Text = s.Text[..^1];
                s.Tags.Add(new("FULL", 0));
            }
            
            s.BeatPosition = position;
            s.LengthInBeats = rhythmLength * multiplier;
            position += s.LengthInBeats;

            if (!s.Text.Equals("_"))
            {
                //DebugOutput.WriteLine("Adding: " + s.Text);
                parsedVerse.Syllables.Add(s);
                syllableCount++;
            }
        }

        // Handle syllable placement modifiers <<X>>
        for (int i = 0; i < syllableCount; i++)
        {
            Syllable s = parsedVerse.Syllables[i];
			if (string.IsNullOrEmpty(s.Text))
				continue;

            if (s.Text[0].Equals('<'))
            {
                int pushLeft = 1;
                while (pushLeft < s.Text.Length && s.Text[pushLeft].Equals('<')) pushLeft++;
                
                s.Text = s.Text[pushLeft..];
                s.Tags.Add(new("PL", pushLeft));
                if (i > 0) parsedVerse.Syllables[i - 1].Tags.Add(new("PNL", 0));
            }

            if (s.Text.Length > 0 && s.Text[^1].Equals('>'))
            {
                int pushRight = 1;
                while (pushRight < s.Text.Length && s.Text[^(pushRight + 1)].Equals('>')) pushRight++;

                s.Text = s.Text[..(s.Text.Length - pushRight)];
                s.Tags.Add(new("PR", pushRight));
            }

        }

        
        // Handle group modifier (s ... s)
        Queue<int> groupStartQueue = new ();
        for (int i = 0; i < syllableCount; i++)
        {
            Syllable s = parsedVerse.Syllables[i];
			if (string.IsNullOrEmpty(s.Text))
				continue;

            if (s.Text[0].Equals('(')) {
                groupStartQueue.Enqueue(i);
                s.Text = s.Text[1..];
            }
            if (s.Text.Length > 0 && s.Text[^1].Equals(')')) {
                if (!groupStartQueue.TryDequeue(out int groupStart)) break;
                s.Text = s.Text[..^1];
                parsedVerse.Syllables[groupStart].Tags.Add(new("G", i));
            }
        }

        // Drop syllables left empty by modifier stripping (e.g. a lone "(" or "<"). Group tags hold syllable
        // indices, so remap them to the surviving syllables; a group starting on a dropped syllable moves to the next one.
        List<Syllable> syllables = parsedVerse.Syllables;
        int[] keptIndex = new int[syllables.Count];
        int keptCount = 0;
        for (int i = 0; i < syllables.Count; i++)
        {
            if (!string.IsNullOrEmpty(syllables[i].Text)) keptCount++;
            keptIndex[i] = keptCount - 1;
        }

        List<Tuple<string, float>> carriedGroupTags = [];
        for (int i = 0; i < syllables.Count; i++)
        {
            Syllable s = syllables[i];
            carriedGroupTags.AddRange(s.Tags.Where(tag => tag.Item1 == "G"));
            s.Tags.RemoveAll(tag => tag.Item1 == "G");
            if (string.IsNullOrEmpty(s.Text))
                continue;

            foreach ((string tag, float end) in carriedGroupTags)
            {
                int newEnd = keptIndex[(int)end];
                if (newEnd >= keptIndex[i])
                    s.Tags.Add(new(tag, newEnd));
            }
            carriedGroupTags.Clear();
        }

        syllables.RemoveAll(s => string.IsNullOrEmpty(s.Text));
        return parsedVerse;
    }

    public static string VerseStreamToParsedText(VerseStream verse)
    {
        Dictionary<int, int> groupsStartingAt = [];
        Dictionary<int, int> groupsEndingAt = [];
        Dictionary<int, (float BaseLength, int Multiplier)> timings = [];
        float activeLength = 1 / 4f;

        for (int index = 0; index < verse.Syllables.Count; index++)
        {
            Syllable syllable = verse.Syllables[index];
            foreach ((string tag, float value) in syllable.Tags)
            {
                if (tag != "G" || value < index || value >= verse.Syllables.Count)
                    continue;

                int groupEnd = (int)value;
                groupsStartingAt[index] = groupsStartingAt.GetValueOrDefault(index) + 1;
                groupsEndingAt[groupEnd] = groupsEndingAt.GetValueOrDefault(groupEnd) + 1;
            }
        }

        for (int index = 0; index < verse.Syllables.Count;)
        {
            float firstLength = verse.Syllables[index].LengthInBeats;
            (_, int denominator) = FloatToFraction(firstLength);
            int runEnd = index + 1;
            bool useDenominatorBase = false;

            while (runEnd < verse.Syllables.Count)
            {
                float length = verse.Syllables[runEnd].LengthInBeats;
                (_, int candidateDenominator) = FloatToFraction(length);
                bool hasSameDenominator = candidateDenominator == denominator;
                bool isIntegerMultiple = TryGetIntegerMultiple(length, firstLength, out _);
                if (!hasSameDenominator && !isIntegerMultiple)
                    break;

                useDenominatorBase |= hasSameDenominator && !isIntegerMultiple;
                runEnd++;
            }

            float baseLength = useDenominatorBase ? 1f / denominator : firstLength;
            for (int syllableIndex = index; syllableIndex < runEnd; syllableIndex++)
            {
                TryGetIntegerMultiple(verse.Syllables[syllableIndex].LengthInBeats, baseLength, out int multiplier);
                timings[syllableIndex] = (baseLength, multiplier);
            }

            index = runEnd;
        }

        List<string> serializedSyllables = [];
        float position = 0f;
        for (int index = 0; index < verse.Syllables.Count; index++)
        {
            Syllable syllable = verse.Syllables[index];
            float gapLength = syllable.BeatPosition - position;
            if (gapLength > 0.0001f)
            {
                string gapTiming = GetGapTimingPrefix(gapLength, ref activeLength);
                serializedSyllables.Add($"{gapTiming}_ ");
                position += gapLength;
            }

            string groupStart = new('(', groupsStartingAt.GetValueOrDefault(index));
            string pushLeft = new('<', (int)syllable.GetTag("PL"));
            string pushRight = new('>', (int)syllable.GetTag("PR"));
            string groupEnd = new(')', groupsEndingAt.GetValueOrDefault(index));
            string separator = syllable.ConnectToNext ? "-" : " ";
            (float baseLength, int multiplier) = timings[index];
            bool mustStartWithModifier = index == 0 && !LengthsMatch(syllable.LengthInBeats, 1 / 4f);
            string timingPrefix = GetStreamTimingPrefix(baseLength, ref activeLength, mustStartWithModifier)
                + (multiplier == 1 ? string.Empty : FormatMultiplier(multiplier));

            serializedSyllables.Add($"{timingPrefix}{pushLeft}{groupStart}{syllable.Text}{groupEnd}{pushRight}{separator}");
            position += syllable.LengthInBeats;
        }

        return string.Concat(serializedSyllables).TrimEnd();
    }

    public static VerseStream SplitSyllables(string text)
	{
        VerseStream verse = new();

		var syllableStart = 0;
		float positionInBeats = 0;

		for (int i = 0; i < text.Length; i++)
		{
			if (text[i] is not (' ' or '-'))
				continue;

			if (i > syllableStart)
			{
				verse.Syllables.Add(new Syllable(verse, text[syllableStart..i], text[i] == '-'));
				positionInBeats++;
			}
			syllableStart = i + 1;
		}

		if (syllableStart < text.Length)
			verse.Syllables.Add(new Syllable(verse, text[syllableStart..]));

		return verse;        
	}

    private static bool LengthsMatch(float first, float second) =>
        MathF.Abs(first - second) < 0.0001f;

    private static string GetStreamTimingPrefix(float baseLength, ref float activeLength, bool forceModifier)
    {
        if (!forceModifier && LengthsMatch(baseLength, activeLength))
            return string.Empty;

        activeLength = baseLength;
        return FormatRhythmLength(baseLength);
    }

    private static string GetGapTimingPrefix(float gapLength, ref float activeLength)
    {
        if (TryGetIntegerMultiple(gapLength, activeLength, out int multiplier))
            return multiplier == 1 ? string.Empty : FormatMultiplier(multiplier);

        activeLength = gapLength;
        return FormatRhythmLength(gapLength);
    }

    private static bool TryGetIntegerMultiple(float length, float baseLength, out int multiplier)
    {
        multiplier = 0;
        if (LengthsMatch(baseLength, 0f))
            return false;

        float ratio = length / baseLength;
        int roundedRatio = (int)MathF.Round(ratio);
        if (roundedRatio < 1 || !LengthsMatch(ratio, roundedRatio))
            return false;

        multiplier = roundedRatio;
        return true;
    }

    private static string FormatMultiplier(int multiplier) => $"{multiplier}*";

    private static string FormatRhythmLength(float length)
    {
        (int numerator, int denominator) = FloatToFraction(length);
        return $"%{numerator}/{denominator}% ";
    }

    private static (int Numerator, int Denominator) FloatToFraction(float value)
    {
        const int maximumDenominator = 128;
        int denominator = 1;
        while (denominator < maximumDenominator && !LengthsMatch(value * denominator, MathF.Round(value * denominator)))
            denominator++;

        int numerator = (int)MathF.Round(value * denominator);
        int divisor = GreatestCommonDivisor(Math.Abs(numerator), denominator);
        return (numerator / divisor, denominator / divisor);
    }

    private static int GreatestCommonDivisor(int first, int second)
    {
        while (second != 0)
        {
            (first, second) = (second, first % second);
        }

        return first;
    }
}