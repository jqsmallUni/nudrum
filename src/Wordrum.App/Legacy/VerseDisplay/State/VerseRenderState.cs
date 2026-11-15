using Wordrum.App.Legacy.Models;

namespace Wordrum.App.Legacy.State;

public sealed class VerseRenderState
{
    private static readonly string[] RetainedSyllableTags = ["R", "S", "MUTE", "ADLIB"];
    private const string DefaultSourceText = "13*_ you know the pun will diss you if your whole 2*steez is un-of-fic-ial,  I'll come and get you and let the des-ert 2*eez 2*tongue kiss you, with 2*one pis-tol and 2*two 2*clips _ i'll make your crew 2*do 2*flips like (ac-ro-bat-ics) I'm (cha-ris-mat-ic,) my (gat is ma-gic!) _ it 2*makes rap-pers (di-sa-pp-ear) (whis-per) (in your) 2*ear (cry-stal) 2*clear come 2*here _ let me kiss you 2*tears (eve-ry-thing) you 2*fear is 2*here _ you ain't got-ta 2*search furt-her, the 2*first mur-der's the 2*worst (now i) 2*thirst fur-ther for re-2*verse 2*birth eve-ry 2*verse 2*hurts ev-ery 2*curse wor-d's al-rea-dy more off-end-ing than ed-die 2*murph's 2*worst i 2*thirist for 2*blood like a 2*vam-pi-re an-y man clai-ming his 2*game's tig-hter _ _ is a 2*god 2*damn li-ar i set him on fi-re re-ti-re your train of 2*thought drain a quart of";
    private readonly List<string> rhymeColours = ["#F06A6A", "#65B7E8", "#F2C14E"];

    public event EventHandler? Changed;
    public VerseDocument Document { get; private set; } = new(DefaultSourceText);
    public VerseRenderSettings Settings { get; private set; } = new()
    {
        Weight = 1000, Width = 100f, PaddingLeft = .05f, PaddingRight = .05f,
        BarsPerRow = 1f, WordSpacing = .02f, ScaleFactor = 1.65f,
        UnstressedWeight = 700, StressedWeight = 1000, PushExtent = .05f,
        RhymeColourPadding = 3f, FontSize = 52f, LinePadding = 6f, BarLoopExtent = 1f
    };
    public IReadOnlyList<string> RhymeColours => rhymeColours;
    public int SelectedRhymeColourIndex { get; private set; }
    public bool IsVisible { get; private set; }

    public void Update(VerseDocument document, VerseRenderSettings settings, IEnumerable<string> values, int selectedRhymeColourIndex)
    {
        Document = document;
        Settings = settings;
        rhymeColours.Clear();
        rhymeColours.AddRange(values);
        SelectedRhymeColourIndex = rhymeColours.Count == 0 ? 0 : Math.Clamp(selectedRhymeColourIndex, 0, rhymeColours.Count - 1);
        IsVisible = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetLoadedVerse(VerseStream verse)
    {
        if (Document.Verse is { } previousVerse)
            VerseTextParse.MergeVerses(verse, previousVerse, RetainedSyllableTags);

        verse.SetRhymeColours(rhymeColours);
        Document.SetVerse(verse);
        IsVisible = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
