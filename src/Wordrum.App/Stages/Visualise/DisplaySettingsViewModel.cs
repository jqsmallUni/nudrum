using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.Visualise;

/// <summary>
/// The Visualise inspectors' settings: ruler, lyric display, style and canvas. Each value is read from the current
/// project and each change is an undoable command. Ruler values are keyframed: the inspector shows and edits the values
/// at the playhead's bar. The other settings are one value for the whole song.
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
                OnPropertyChanged(string.Empty);
        };
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectWorkspace.HasProject))
                OnPropertyChanged(string.Empty);
        };
        workspace.Transport.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Transport.PositionSeconds))
                OnPlayheadMoved();
        };
    }

    public ProjectWorkspace Workspace => workspace;

    public bool HasProject => workspace.HasProject;

    private Visualisation Vis => workspace.Project?.Visualisation ?? new Visualisation();
    private RulerSettings Ruler => Vis.Layout.Ruler;
    private LyricDisplay Display => Vis.Look.LyricDisplay;
    private LyricStyle Style => Vis.Look.Typography.Styles.IsDefaultOrEmpty ? new LyricStyle() : Vis.Look.Typography.Styles[0];
    private CanvasSettings Canvas => Vis.Layout.Canvas;

    // ---------- Ruler ----------
    // Ruler values can change across the song. The inspector shows the values in force at the playhead's beat; editing
    // one changes it from the key before the playhead up to the next key. ◆ adds a key on the playhead's beat (or
    // removes the key that's there).

    /// <summary>The beat the playhead is on (rounded down): where ◆ puts a key.</summary>
    public Tick KeyTick
    {
        get
        {
            if (workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
                return Tick.Zero;
            double beat = map.BeatAtSeconds(workspace.Transport.PositionSeconds);
            return Tick.FromBeats(Math.Max(0, Math.Floor(beat + 1e-6)));
        }
    }

    /// <summary>"Values at bar 12, beat 3" for the inspector.</summary>
    public string KeyBarText
    {
        get
        {
            if (workspace.Project?.Song.TempoMap is not { HasGrid: true } map)
                return "";
            BarPosition where = map.BarAt(KeyTick);
            int keys = Enum.GetValues<RulerParam>().Sum(p => Math.Max(0, KeyframeCommands.Track(Ruler, p).Keys.Length - 1));
            return $"Values at bar {where.Bar}, beat {where.BeatInBar + 1} (the playhead's beat). ◆ adds a key there; " +
                   (keys == 0 ? "each value is the same for the whole song now." : $"{keys} key{(keys == 1 ? "" : "s")} so far, shown on the timeline.");
        }
    }

    private double RulerValue(RulerParam param) => KeyframeCommands.ValueAt(Ruler, param, KeyTick);

    private void SetRulerValue(RulerParam param, double value)
    {
        if (Math.Abs(RulerValue(param) - value) > 1e-9)
            workspace.Execute(KeyframeCommands.SetValueAt(param, KeyTick, value));
    }

    private bool HasKeyHere(RulerParam param) => KeyTick > Tick.Zero && KeyframeCommands.Track(Ruler, param).KeyAt(KeyTick) is not null;

    /// <summary>Beats across the screen (S).</summary>
    public decimal ScreenWidth
    {
        get => (decimal)RulerValue(RulerParam.ScreenWidth);
        set => SetRulerValue(RulerParam.ScreenWidth, (double)value);
    }

    /// <summary>Beats between rows (L).</summary>
    public decimal LoopWidth
    {
        get => (decimal)RulerValue(RulerParam.LoopWidth);
        set => SetRulerValue(RulerParam.LoopWidth, (double)value);
    }

    /// <summary>Beat-widths from the left edge of the screen to each row's first downbeat.</summary>
    public decimal DownbeatBeats
    {
        get => Math.Round((decimal)Math.Clamp(RulerValue(RulerParam.Downbeat), 0, RulerValue(RulerParam.ScreenWidth)), 3);
        set => SetRulerValue(RulerParam.Downbeat, Math.Clamp((double)value, 0, RulerValue(RulerParam.ScreenWidth)));
    }

    /// <summary>Where the active row sits down the screen, in percent.</summary>
    public decimal VerticalPercent
    {
        get => Percent(RulerValue(RulerParam.VerticalPosition));
        set => SetRulerValue(RulerParam.VerticalPosition, (double)value / 100);
    }

    public bool ScreenWidthKeyed => HasKeyHere(RulerParam.ScreenWidth);
    public bool LoopWidthKeyed => HasKeyHere(RulerParam.LoopWidth);
    public bool DownbeatKeyed => HasKeyHere(RulerParam.Downbeat);
    public bool VerticalKeyed => HasKeyHere(RulerParam.VerticalPosition);

    /// <summary>◆: adds a key at the playhead's bar, or removes the key that's there. The parameter is a <see cref="RulerParam"/> name.</summary>
    [RelayCommand]
    private void ToggleKey(string param)
    {
        RulerParam which = Enum.Parse<RulerParam>(param);
        Tick at = KeyTick;
        if (at == Tick.Zero)
            return; // the start of the song holds the starting value; it is always there
        workspace.Execute(HasKeyHere(which) ? KeyframeCommands.DeleteKey(which, at) : KeyframeCommands.AddKey(which, at));
    }

    private Tick lastKeyTick = Tick.Zero;

    /// <summary>The playhead moved: when it enters another bar, the ruler values shown change.</summary>
    private void OnPlayheadMoved()
    {
        Tick now = KeyTick;
        if (now == lastKeyTick)
            return;
        lastKeyTick = now;
        foreach (string name in new[] { nameof(KeyTick), nameof(KeyBarText), nameof(ScreenWidth), nameof(LoopWidth), nameof(DownbeatBeats),
                     nameof(VerticalPercent), nameof(ScreenWidthKeyed), nameof(LoopWidthKeyed), nameof(DownbeatKeyed), nameof(VerticalKeyed) })
            OnPropertyChanged(name);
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

    public RowMode[] RowModes { get; } = Enum.GetValues<RowMode>();

    /// <summary>The row mode of every word without its own setting.</summary>
    public RowMode RowMode
    {
        get => Display.RowMode;
        set
        {
            if (value != Display.RowMode)
                SetDisplay(d => d with { RowMode = value }, value == RowMode.Loop ? "Words on every row" : "Words on one row");
        }
    }

    /// <summary>How many words have their own row mode or pinned row.</summary>
    public int WordOverrides => Vis.Layout.WordRows.Count;

    public string WordOverridesText => WordOverrides switch
    {
        0 => "No words have their own row setting.",
        1 => "1 word has its own row mode or pinned row.",
        _ => $"{WordOverrides} words have their own row mode or pinned row."
    };

    /// <summary>Applies the row mode to every word, clearing words' own row modes and pinned rows.</summary>
    [RelayCommand]
    private void ApplyRowModeToAll() => workspace.Execute(VerseCommands.SetRowModeForAll(RowMode));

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

    private void SetRuler(Func<RulerSettings, RulerSettings> update, string name) => workspace.Execute(ProjectCommands.SetRuler(update, name));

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
