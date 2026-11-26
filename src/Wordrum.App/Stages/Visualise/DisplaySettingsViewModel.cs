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
/// project and each change is an undoable command. Phase 2 sets one value for the whole song; Phase 5 adds keyframes,
/// so a ruler value here is the one at bar 1 and setting it replaces the track with a constant.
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
    }

    public ProjectWorkspace Workspace => workspace;

    public bool HasProject => workspace.HasProject;

    private Visualisation Vis => workspace.Project?.Visualisation ?? new Visualisation();
    private RulerSettings Ruler => Vis.Layout.Ruler;
    private LyricDisplay Display => Vis.Look.LyricDisplay;
    private LyricStyle Style => Vis.Look.Typography.Styles.IsDefaultOrEmpty ? new LyricStyle() : Vis.Look.Typography.Styles[0];
    private CanvasSettings Canvas => Vis.Layout.Canvas;

    // ---------- Ruler ----------

    /// <summary>Beats across the screen (S).</summary>
    public decimal ScreenWidth
    {
        get => (decimal)Ruler.ScreenWidth.StepValueAt(Tick.Zero, RulerSettings.DefaultScreenWidth);
        set => SetRuler(r => r with { ScreenWidth = ParamTrack<double>.Constant((double)value) }, "Set screen width");
    }

    /// <summary>Beats between rows (L).</summary>
    public decimal LoopWidth
    {
        get => (decimal)Ruler.LoopWidth.StepValueAt(Tick.Zero, RulerSettings.DefaultLoopWidth);
        set => SetRuler(r => r with { LoopWidth = ParamTrack<double>.Constant((double)value) }, "Set loop width");
    }

    /// <summary>Beat-widths from the left edge of the screen to each row's first downbeat.</summary>
    public decimal DownbeatBeats
    {
        get => Math.Round((decimal)Ruler.Downbeat.StepValueAt(Tick.Zero, RulerSettings.DefaultDownbeat), 3);
        set => SetRuler(r => r with { Downbeat = ParamTrack<double>.Constant((double)value) }, "Set downbeat");
    }

    /// <summary>Where the active row sits down the screen, in percent.</summary>
    public decimal VerticalPercent
    {
        get => Percent(Ruler.VerticalPosition.StepValueAt(Tick.Zero, RulerSettings.DefaultVerticalPosition));
        set => SetRuler(r => r with { VerticalPosition = ParamTrack<double>.Constant((double)value / 100) }, "Set ruler height");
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
