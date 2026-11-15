using SkiaSharp;
using Wordrum.App.Legacy.Models;

namespace Wordrum.App.Legacy;

public sealed class VerseTextStyler(SKTypeface typeface)
{
	private readonly FontTypefaceConfiguration fontDisplayer = new(typeface);

	public struct SyllableRenderInfo
	{
		public string Text;
		public float BeatX;
		public float LengthInBeats;
		public float ScaleX;
		public float TypefaceWeight;
		public float TypefaceWidth;
		public int GroupStart;
		public SKRect TextBounds;
	}

	/// <summary>Returns the cached typeface for a syllable. Owned by the cache: do not dispose.</summary>
	public SKTypeface GetTypeface(SyllableRenderInfo info) => fontDisplayer.GetTypeface(info.TypefaceWeight, info.TypefaceWidth);
	public SyllableRenderInfo[] StyleVerse(VerseStream verse, VerseRenderSettings settings, float beatWidth)
	{
		using var font = new SKFont();
		SyllableRenderInfo[] renderInfos = new SyllableRenderInfo[verse.Syllables.Count];
		for (int i = 0; i < renderInfos.Length; i++)
			renderInfos[i].GroupStart = -1;

	   	// Process all syllable groups, distributing syllables by natural spacing
		for (int i = 0; i < verse.Syllables.Count; i++)
		{
			if (verse.Syllables[i].TryGetTag("G", out float end))
			{
				int k = (int)end;

				// First get a combined group text and corresponding length for scaling
				string groupText = string.Empty;
				float groupLength = 0;
				int numGaps = 0;
				for (int groupIndex = i; groupIndex <= end; groupIndex++)
				{
					Syllable syllable = verse.Syllables[groupIndex];
					if (groupIndex > i && !verse.Syllables[groupIndex - 1].ConnectToNext)
						numGaps++;
					groupText += syllable.Text;
					groupLength += syllable.LengthInBeats;
				}
				if (!verse.Syllables[k].ConnectToNext) groupLength -= settings.WordSpacing;
				groupLength -= settings.WordSpacing * numGaps;

				// Determine scaling information for the group collectively 
				float scaleX = fontDisplayer.ScaleFont(font, groupText, groupLength * beatWidth, settings.FontSize, false, settings);

				// Assign each syllable a uniformed beatLength and x.
				float[] measuredWidths = [.. verse.Syllables[i..(k + 1)].Select(syllable => FontTypefaceConfiguration.MeasureFont(font, syllable.Text, out _) / beatWidth)];
				float position = verse.Syllables[i].BeatPosition;
				for (int j = i; j <= k; j++)
				{
					ref SyllableRenderInfo rInfo = ref renderInfos[j];
					rInfo.LengthInBeats = measuredWidths[j - i];
					rInfo.BeatX = position;
					rInfo.ScaleX = scaleX;
					rInfo.TypefaceWeight = fontDisplayer.LastWeightValue;
					rInfo.TypefaceWidth = fontDisplayer.LastWidthValue;
					rInfo.GroupStart = i;
					position += measuredWidths[j - i] + (verse.Syllables[j].ConnectToNext ? 0 : settings.WordSpacing);
				}
				i = k;
			}
		}

		float pushRightExt = 0;
        for (int i = 0; i < verse.Syllables.Count; i++)
        {
			ref SyllableRenderInfo rInfo = ref renderInfos[i];
			Syllable syllable = verse.Syllables[i];
			rInfo.Text = syllable.Text;
			
			// First determine x/y coordinates as well as syllable length for text rendering
			float pushLeft = syllable.GetTag("PL") * settings.PushExtent;
			float pushRight = syllable.GetTag("PR") * settings.PushExtent;
			
			if (rInfo.GroupStart < 0) { // If in a group, x and length have already been assigned
				rInfo.BeatX = syllable.BeatPosition;
				rInfo.LengthInBeats = syllable.LengthInBeats;
			}

			// If any pushes occur, we need to recalculate styling
			bool needsStyling = false;
			
			if (pushLeft != 0 || pushRight != 0) {
				needsStyling = true;
				rInfo.BeatX -= pushLeft;
				rInfo.LengthInBeats += pushLeft + pushRight;
			}

			float pushLeftExt = i + 1 < verse.Syllables.Count ? verse.Syllables[i + 1].GetTag("PL") * settings.PushExtent : 0;
			if (pushRight == 0 && pushLeftExt > 0) {
				needsStyling = true;
				rInfo.LengthInBeats -= pushLeftExt;
			}

			if (pushLeft == 0 && pushRightExt > 0) {
				needsStyling = true;
				rInfo.BeatX += pushRightExt;
				rInfo.LengthInBeats -= pushRightExt;
			}

			needsStyling |= rInfo.GroupStart == -1; // If not in a group we need to style
			if (needsStyling) {
				float spacedLengthInBeats = rInfo.LengthInBeats - (syllable.ConnectToNext || rInfo.GroupStart >= 0 ? 0 : settings.WordSpacing);
				rInfo.ScaleX = fontDisplayer.ScaleFont(font, syllable.Text, beatWidth * spacedLengthInBeats, settings.FontSize, syllable.IsStressed, settings);
				rInfo.TypefaceWeight = fontDisplayer.LastWeightValue;
				rInfo.TypefaceWidth = fontDisplayer.LastWidthValue;
			}
			if (!syllable.TryGetTag("FULL", out _) && pushRight == 0 && !syllable.ConnectToNext && rInfo.ScaleX > 1.3f) rInfo.ScaleX = 1.3f;

			fontDisplayer.SetTypeface(font, rInfo.TypefaceWeight, rInfo.TypefaceWidth, settings.FontSize, rInfo.ScaleX);
			FontTypefaceConfiguration.MeasureFont(font, rInfo.Text, out SKRect textBounds);
			rInfo.TextBounds = textBounds;
			
			pushRightExt = pushRight;
        }

		return renderInfos;
    }
}