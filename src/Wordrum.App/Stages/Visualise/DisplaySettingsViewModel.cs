using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Stages.Visualise;

/// <summary>
/// The Visualise inspectors' settings: placement, lyric display, style and canvas. Each value is read from the current
/// project and each change is an undoable command. Every setting is one value for the whole song (keyframes are off for
/// now).
/// </summary>
public sealed partial class DisplaySettingsViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;

    public DisplaySettingsViewModel(ProjectWorkspace workspace)
    {
        this.workspace = workspace;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace || (e.Scope & (ChangeScope.Layout | ChangeScope.Look)) != 0)
            {
                SyncRowPatterns();
                OnPropertyChanged(string.Empty);
            }
        };
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectWorkspace.HasProject))
            {
                SyncRowPatterns();
                OnPropertyChanged(string.Empty);
            }
        };
        SyncRowPatterns();
    }

    public ProjectWorkspace Workspace => workspace;

    public bool HasProject => workspace.HasProject;

    private Visualisation Vis => workspace.Project?.Visualisation ?? new Visualisation();
    private StandardRegimeSettings Standard => Vis.Layout.Placement.Standard;
    private LyricDisplay Display => Vis.Look.LyricDisplay;
    private LyricStyle Style => Vis.Look.Typography.Styles.IsDefaultOrEmpty ? new LyricStyle() : Vis.Look.Typography.Styles[0];
    private CanvasSettings Canvas => Vis.Layout.Canvas;

    // ---------- Full screen ----------

    /// <summary>The preview fills the window: only the top bar stays; the menu, timeline and inspector are hidden.</summary>
    [ObservableProperty]
    private bool isFullscreen;

    [RelayCommand]
    private void ToggleFullscreen() => IsFullscreen = !IsFullscreen;

    // ---------- Variants ----------

    /// <summary>A canvas shape a variant can be made for.</summary>
    public sealed record Shape(string Label, int Width, int Height)
    {
        public override string ToString() => $"{Label}  ({Width}×{Height})";
    }

    public Shape[] VariantShapes { get; } =
    [
        new("9:16", 1080, 1920),
        new("1:1", 1080, 1080),
        new("4:5", 1080, 1350),
        new("16:9", 1920, 1080)
    ];

    [ObservableProperty]
    private Shape? variantShape;

    /// <summary>Whether Pull changes also brings the source's look (styles, transitions, rhyme colours).</summary>
    [ObservableProperty]
    private bool pullIncludesLook = true;

    public bool IsVariant => workspace.IsVariant;

    /// <summary>"Variant of …" for a variant.</summary>
    public string VariantText => workspace.Project?.Meta.VariantOf is { } link
        ? $"This is a variant of {(link.Path.Length > 0 ? System.IO.Path.GetFileNameWithoutExtension(link.Path) : "another project")}. Its layout (canvas, placement, pinned rows) is its own."
        : "Make a copy of this project for another screen shape. The copy keeps a link here, so it can pull later changes to the song.";

    [RelayCommand]
    private Task CreateVariant()
    {
        Shape shape = VariantShape ?? VariantShapes[0];
        return workspace.CreateVariantAsync(shape.Width, shape.Height, shape.Label);
    }

    [RelayCommand]
    private Task PullFromSource() => workspace.PullFromSourceAsync(PullIncludesLook);

    // ---------- Placement ----------
    // The placement regime decides where the lyrics go and how the camera moves (Docs/placement algorithm.txt). There
    // is one regime for now, the standard one: rows of beats, each shifted against the one before.

    public PlacementRegimeKind[] Regimes { get; } = Enum.GetValues<PlacementRegimeKind>();

    public PlacementRegimeKind Regime
    {
        get => Vis.Layout.Placement.Regime;
        set
        {
            if (value != Vis.Layout.Placement.Regime)
                workspace.Execute(ProjectCommands.SetPlacement(p => p with { Regime = value }, "Set placement regime"));
        }
    }

    /// <summary>The standard regime's row layouts, in order (the last repeats for the rest of the song).</summary>
    public ObservableCollection<RowPatternItem> RowPatterns { get; } = [];

    /// <summary>Brings <see cref="RowPatterns"/> up to date in place: existing items are updated, extras added or removed.</summary>
    private void SyncRowPatterns()
    {
        var patterns = Standard.Rows.IsDefaultOrEmpty ? [new RowPattern()] : Standard.Rows.ToArray();
        int firstRow = 0;
        for (int i = 0; i < patterns.Length; i++)
        {
            bool isLast = i == patterns.Length - 1, removable = patterns.Length > 1;
            if (i < RowPatterns.Count)
                RowPatterns[i].Update(i, patterns[i], firstRow, isLast, removable);
            else
                RowPatterns.Add(new RowPatternItem(this, i, patterns[i], firstRow, isLast, removable));
            firstRow += Math.Max(1, patterns[i].Repeat);
        }
        while (RowPatterns.Count > patterns.Length)
            RowPatterns.RemoveAt(RowPatterns.Count - 1);
    }

    /// <summary>Changes one row layout.</summary>
    public void SetRowPattern(int index, Func<RowPattern, RowPattern> change, string name) => SetStandard(s =>
    {
        var rows = s.Rows.IsDefaultOrEmpty ? [new RowPattern()] : s.Rows;
        return index < 0 || index >= rows.Length ? s : s with { Rows = rows.SetItem(index, change(rows[index])) };
    }, name);

    /// <summary>Removes one row layout; there is always at least one.</summary>
    public void RemoveRowPattern(int index) => SetStandard(s =>
        s.Rows.Length <= 1 || index < 0 || index >= s.Rows.Length ? s : s with { Rows = s.Rows.RemoveAt(index) }, "Remove row layout");

    /// <summary>Adds a row layout after the last, the same as it (so nothing moves until it's changed).</summary>
    [RelayCommand]
    private void AddRowPattern() => SetStandard(s =>
    {
        var rows = s.Rows.IsDefaultOrEmpty ? [new RowPattern()] : s.Rows;
        return s with { Rows = rows.Add(rows[^1] with { Repeat = 1 }) };
    }, "Add row layout");

    /// <summary>How many beats of a row the camera keeps in view.</summary>
    public decimal CameraWidth
    {
        get => (decimal)Standard.CameraWidth;
        set => SetStandard(s => s with { CameraWidth = Math.Max(0.25, (double)value) }, "Set camera width");
    }

    /// <summary>Beats of padding the camera shows left of its width.</summary>
    public decimal CameraPaddingLeft
    {
        get => (decimal)Standard.CameraPaddingLeft;
        set => SetStandard(s => s with { CameraPaddingLeft = Math.Max(0, (double)value) }, "Set left padding");
    }

    /// <summary>Beats of padding the camera shows right of its width.</summary>
    public decimal CameraPaddingRight
    {
        get => (decimal)Standard.CameraPaddingRight;
        set => SetStandard(s => s with { CameraPaddingRight = Math.Max(0, (double)value) }, "Set right padding");
    }

    /// <summary>Where the active row sits down the screen, in percent.</summary>
    public decimal ActiveRowPercent
    {
        get => Percent(Standard.ActiveRowPosition);
        set => SetStandard(s => s with { ActiveRowPosition = Math.Clamp((double)value / 100, 0, 1) }, "Set active row height");
    }

    /// <summary>The colour of the beat lines behind the text.</summary>
    public string BeatLineColour
    {
        get => Standard.BeatLineColour;
        set
        {
            if (TryNormaliseColour(value, out string colour))
                SetStandard(s => s with { BeatLineColour = colour }, "Set beat line colour");
            else
                OnPropertyChanged();
        }
    }

    /// <summary>How thick the beat lines are, in canvas pixels (0 hides them).</summary>
    public decimal BeatLineThickness
    {
        get => (decimal)Standard.BeatLineThickness;
        set => SetStandard(s => s with { BeatLineThickness = Math.Max(0, (double)value) }, "Set beat line thickness");
    }

    // ---------- Beat ruler ----------
    // The strip along the bottom showing the active row's beats and syllables.

    private BeatRulerSettings RulerSettings => Standard.Ruler;

    private void SetRuler(Func<BeatRulerSettings, BeatRulerSettings> update, string name) => SetStandard(s => s with { Ruler = update(s.Ruler) }, name);

    private void SetRulerColour(string? value, Func<BeatRulerSettings, string, BeatRulerSettings> update, string name, [System.Runtime.CompilerServices.CallerMemberName] string property = "")
    {
        if (TryNormaliseColour(value, out string colour))
            SetRuler(r => update(r, colour), "Set " + name);
        else
            OnPropertyChanged(property);
    }

    public bool RulerVisible
    {
        get => RulerSettings.Visible;
        set => SetRuler(r => r with { Visible = value }, value ? "Show the beat ruler" : "Hide the beat ruler");
    }

    /// <summary>Label each bar's downbeat with the bar's number rather than "1".</summary>
    public static Choice<RulerLook>[] RulerLooks { get; } =
    [
        new(RulerLook.Grid, "Grid behind the words"),
        new(RulerLook.Strip, "Strip along the bottom")
    ];

    public Choice<RulerLook> RulerLookChoice
    {
        get => RulerLooks.First(l => l.Value == RulerSettings.Look);
        set
        {
            if (value is not null && value.Value != RulerSettings.Look)
                SetRuler(r => r with { Look = value.Value }, "Set ruler look");
        }
    }

    public bool IsStripRuler => RulerSettings.Look == RulerLook.Strip;

    public static Choice<SyllableMark>[] SyllableMarks { get; } =
    [
        new(SyllableMark.Tick, "Ticks"),
        new(SyllableMark.Diamond, "Diamonds"),
        new(SyllableMark.None, "None")
    ];

    public Choice<SyllableMark> SyllableMarkChoice
    {
        get => SyllableMarks.First(m => m.Value == RulerSettings.SyllableMarks);
        set
        {
            if (value is not null && value.Value != RulerSettings.SyllableMarks)
                SetRuler(r => r with { SyllableMarks = value.Value }, "Set syllable marks");
        }
    }

    public bool RulerBarNumbers
    {
        get => RulerSettings.BarNumbers;
        set => SetRuler(r => r with { BarNumbers = value }, value ? "Show bar numbers on the ruler" : "Show 1 on each downbeat");
    }

    /// <summary>The strip's height, in percent of the screen height.</summary>
    public decimal RulerHeightPercent
    {
        get => Percent(RulerSettings.Height);
        set => SetRuler(r => r with { Height = Math.Max(0.01, (double)value / 100) }, "Set ruler height");
    }

    public decimal RulerBottomPercent
    {
        get => Percent(RulerSettings.BottomMargin);
        set => SetRuler(r => r with { BottomMargin = Math.Max(0, (double)value / 100) }, "Set ruler bottom margin");
    }

    public decimal RulerSidePercent
    {
        get => Percent(RulerSettings.SideMargin);
        set => SetRuler(r => r with { SideMargin = Math.Max(0, (double)value / 100) }, "Set ruler side margin");
    }

    public string RulerBackground
    {
        get => RulerSettings.Background;
        set => SetRulerColour(value, (r, c) => r with { Background = c }, "ruler background");
    }

    public string RulerBorder
    {
        get => RulerSettings.Border;
        set => SetRulerColour(value, (r, c) => r with { Border = c }, "ruler border");
    }

    public string RulerBarLine
    {
        get => RulerSettings.BarLine;
        set => SetRulerColour(value, (r, c) => r with { BarLine = c }, "bar line colour");
    }

    public string RulerBeatLine
    {
        get => RulerSettings.BeatLine;
        set => SetRulerColour(value, (r, c) => r with { BeatLine = c }, "beat tick colour");
    }

    public string RulerOffbeatLine
    {
        get => RulerSettings.OffbeatLine;
        set => SetRulerColour(value, (r, c) => r with { OffbeatLine = c }, "off-beat tick colour");
    }

    public string RulerBarLabel
    {
        get => RulerSettings.BarLabel;
        set => SetRulerColour(value, (r, c) => r with { BarLabel = c }, "bar number colour");
    }

    public string RulerBeatLabel
    {
        get => RulerSettings.BeatLabel;
        set => SetRulerColour(value, (r, c) => r with { BeatLabel = c }, "beat number colour");
    }

    public string RulerStressed
    {
        get => RulerSettings.Stressed;
        set => SetRulerColour(value, (r, c) => r with { Stressed = c }, "stressed syllable colour");
    }

    public string RulerUnstressed
    {
        get => RulerSettings.Unstressed;
        set => SetRulerColour(value, (r, c) => r with { Unstressed = c }, "unstressed syllable colour");
    }

    public string RulerPlayhead
    {
        get => RulerSettings.Playhead;
        set => SetRulerColour(value, (r, c) => r with { Playhead = c }, "playhead colour");
    }

    /// <summary>The colour of the bolder lines on each bar's downbeat.</summary>
    public string BarLineColour
    {
        get => Standard.BarLineColour;
        set
        {
            if (TryNormaliseColour(value, out string colour))
                SetStandard(s => s with { BarLineColour = colour }, "Set bar line colour");
            else
                OnPropertyChanged();
        }
    }

    /// <summary>How thick the downbeat lines are, in canvas pixels (0: like the other beats).</summary>
    public decimal BarLineThickness
    {
        get => (decimal)Standard.BarLineThickness;
        set => SetStandard(s => s with { BarLineThickness = Math.Max(0, (double)value) }, "Set bar line thickness");
    }

    public RowMode[] RowModes { get; } = Enum.GetValues<RowMode>();

    /// <summary>Simple: each word on one row. Loop: each word also on every other row it overlaps.</summary>
    public RowMode RowMode
    {
        get => Standard.RowMode;
        set
        {
            if (value != Standard.RowMode)
                SetStandard(s => s with { RowMode = value }, value == RowMode.Loop ? "Words on every row" : "Words on one row");
        }
    }

    // ---------- Lyric display ----------

    public TransitionKind[] TransitionKinds { get; } = Enum.GetValues<TransitionKind>();

    public TransitionSpan[] TransitionSpans { get; } = Enum.GetValues<TransitionSpan>();

    public TransitionKind Transition
    {
        get => Display.Transition;
        set => SetDisplay(d => d with { Transition = value }, "Set transition");
    }

    public TransitionSpan TransitionSpan
    {
        get => Display.TransitionSpan;
        set => SetDisplay(d => d with { TransitionSpan = value }, "Set transition span");
    }

    /// <summary>The lead-in length only matters when the transition runs over the lead-in.</summary>
    public bool ShowsLeadIn => Display.TransitionSpan == TransitionSpan.LeadIn;

    public decimal LeadInBeats
    {
        get => (decimal)Display.DefaultLeadInBeats;
        set => SetDisplay(d => d with { DefaultLeadInBeats = (double)value }, "Set lead-in");
    }

    /// <summary>Draw syllables where they're sung (grid + slide) rather than on the grid.</summary>
    public bool ShowSlide
    {
        get => Display.ShowSlide;
        set => SetDisplay(d => d with { ShowSlide = value }, value ? "Show slide" : "Hide slide");
    }

    public static Choice<RhymeLook>[] RhymeLooks { get; } =
    [
        new(RhymeLook.Blocks, "Blocks behind the words"),
        new(RhymeLook.Text, "Coloured words")
    ];

    public Choice<RhymeLook> RhymeLookChoice
    {
        get => RhymeLooks.First(l => l.Value == Display.RhymeLook);
        set
        {
            if (value is not null && value.Value != Display.RhymeLook)
                SetDisplay(d => d with { RhymeLook = value.Value }, value.Value == RhymeLook.Text ? "Colour rhyming words" : "Show rhymes as blocks");
        }
    }

    public bool RhymeBlocks => Display.RhymeLook == RhymeLook.Blocks;

    /// <summary>Space every rhyme highlight gets around its text, in percent of the screen height.</summary>
    public decimal RhymePaddingPercent
    {
        get => Percent(Display.RhymePadding);
        set => SetDisplay(d => d with { RhymePadding = (double)value / 100 }, "Set rhyme padding");
    }

    public decimal WordGapBeats
    {
        get => (decimal)Display.WordGapBeats;
        set => SetDisplay(d => d with { WordGapBeats = (double)value }, "Set word gap");
    }

    public decimal RowSpacingPercent
    {
        get => Percent(Display.RowSpacing);
        set => SetDisplay(d => d with { RowSpacing = (double)value / 100 }, "Set row spacing");
    }

    /// <summary>How many words are pinned to a row.</summary>
    public int PinnedWords => Vis.Layout.WordRows.Count;

    public string PinnedWordsText => PinnedWords switch
    {
        0 => "No words are pinned to a row.",
        1 => "1 word is pinned to a row.",
        _ => $"{PinnedWords} words are pinned to a row."
    };

    /// <summary>Unpins every word, so the row choice places them all.</summary>
    [RelayCommand]
    private void ClearPins() => workspace.Execute(VerseCommands.ClearPins());

    public decimal HistoryRows
    {
        get => Display.HistoryRows;
        set => SetDisplay(d => d with { HistoryRows = (int)value }, "Set rows kept");
    }

    public decimal ScrollEaseBeats
    {
        get => (decimal)Display.ScrollEaseBeats;
        set => SetDisplay(d => d with { ScrollEaseBeats = (double)value }, "Set scroll ease");
    }

    // ---------- Lyric style ----------

    /// <summary>Text size as a percentage of the canvas height.</summary>
    public decimal SizePercent
    {
        get => Percent(Style.Size);
        set => SetStyle(s => s with { Size = (double)value / 100 }, "Set text size");
    }

    public decimal Weight
    {
        get => (decimal)Style.Weight;
        set => SetStyle(s => s with { Weight = (double)value }, "Set weight");
    }

    public bool AxisFitting
    {
        get => Style.AxisFitting;
        set => SetStyle(s => s with { AxisFitting = value }, value ? "Turn on axis fitting" : "Turn off axis fitting");
    }

    public decimal FitCurve
    {
        get => (decimal)Style.FitCurve;
        set => SetStyle(s => s with { FitCurve = (double)value }, "Set fitting curve");
    }

    public decimal MaxStretch
    {
        get => (decimal)Style.MaxScaleX;
        set => SetStyle(s => s with { MaxScaleX = (double)value }, "Set maximum stretch");
    }

    public string TextColour
    {
        get => Style.Fill;
        set
        {
            if (TryNormaliseColour(value, out string colour))
                SetStyle(s => s with { Fill = colour }, "Set text colour");
            else
                OnPropertyChanged();
        }
    }

    // ---------- Canvas ----------

    public decimal CanvasWidth
    {
        get => Canvas.Width;
        set => SetCanvas(c => c with { Width = (int)value }, "Set canvas width");
    }

    public decimal CanvasHeight
    {
        get => Canvas.Height;
        set => SetCanvas(c => c with { Height = (int)value }, "Set canvas height");
    }

    /// <summary>"16:9" for the top bar.</summary>
    public string AspectLabel
    {
        get
        {
            int divisor = Gcd(Canvas.Width, Canvas.Height);
            return $"{Canvas.Width / divisor}:{Canvas.Height / divisor}";
        }
    }

    /// <summary>"16:9 · 1920×1080" for the preview caption.</summary>
    public string CanvasCaption
    {
        get
        {
            int w = Canvas.Width, h = Canvas.Height;
            int divisor = Gcd(w, h);
            return $"PREVIEW · {w / divisor}:{h / divisor} · {w}×{h}";
        }
    }

    public string BackgroundColour
    {
        get => Canvas.Background;
        set
        {
            if (TryNormaliseColour(value, out string colour))
                SetCanvas(c => c with { Background = colour }, "Set background");
            else
                OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void Landscape() => SetCanvas(c => c with { Width = 1920, Height = 1080 }, "Canvas 16:9");

    [RelayCommand]
    private void Portrait() => SetCanvas(c => c with { Width = 1080, Height = 1920 }, "Canvas 9:16");

    // ---------- Helpers ----------

    private void SetStandard(Func<StandardRegimeSettings, StandardRegimeSettings> update, string name) =>
        workspace.Execute(ProjectCommands.SetPlacement(p => p with { Standard = update(p.Standard) }, name));

    private void SetDisplay(Func<LyricDisplay, LyricDisplay> update, string name) => workspace.Execute(ProjectCommands.SetLyricDisplay(update, name));

    private void SetStyle(Func<LyricStyle, LyricStyle> update, string name) => workspace.Execute(ProjectCommands.SetDefaultStyle(update, name));

    private void SetCanvas(Func<CanvasSettings, CanvasSettings> update, string name) => workspace.Execute(ProjectCommands.SetCanvas(update, name));

    private static decimal Percent(double fraction) => Math.Round((decimal)fraction * 100, 2);

    private static int Gcd(int a, int b) => b == 0 ? Math.Max(1, a) : Gcd(b, a % b);

    private bool TryNormaliseColour(string? text, out string colour)
    {
        colour = "";
        if (string.IsNullOrWhiteSpace(text) || !Color.TryParse(text.Trim(), out Color parsed))
        {
            workspace.Report($"'{text}' isn't a colour. Use a hex value such as #F0EEE7.");
            return false;
        }
        colour = parsed.A == 255 ? $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}" : $"#{parsed.A:X2}{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
        return true;
    }
}
