using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Wordrum.App.Controls.Timeline;
using Wordrum.App.Workspace;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.Syllables;

/// <summary>
/// The Transcriber-style rhythm editor: one row per bar, each note a block at its written position (shifted by its
/// slide), with its syllable inside. Click selects (Shift extends, double-click toggles a rest). Keys: 2–9 split the
/// selection evenly, 1 merges, 0 or R toggles rest, Left/Right nudge the timing 1 ms (Shift: 10 ms), Ctrl+Left/Right
/// move the selection. Notes can't be deleted (nothing could refill the gap): make them rests, or merge and re-split.
/// </summary>
public sealed class RhythmGrid : Control
{
    public const double RowHeight = 46;
    private const double LabelWidth = 40;
    private const double Pad = 4;

    private static readonly IBrush SungFill = new ImmutableSolidColorBrush(Color.Parse("#2B3A55"));
    private static readonly IBrush EmptyFill = new ImmutableSolidColorBrush(Color.Parse("#262626"));
    private static readonly IBrush PlayingFill = new ImmutableSolidColorBrush(Color.Parse("#4A6AA6"));
    private static readonly IPen RestPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A3A3A")), 1, new ImmutableDashStyle([3, 3], 0));
    private static readonly IPen SelectedPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#D05D3F")), 2);
    private static readonly IBrush StressBrush = new ImmutableSolidColorBrush(Color.Parse("#F2B84B"));
    private static readonly IPen DoubtfulPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#F08A24")), 2, new ImmutableDashStyle([2, 2], 0));
    private static readonly IBrush FixedBrush = new ImmutableSolidColorBrush(Color.Parse("#5CC8B0"));
    private static readonly IPen FlagPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#F5A742")), 2);
    private static readonly IPen GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#1E1E1E")), 1);
    private static readonly IPen BarPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#333333")), 1);

    public static readonly StyledProperty<SyllablesViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<RhythmGrid, SyllablesViewModel?>(nameof(ViewModel));

    private SyllablesViewModel? attached;

    public RhythmGrid()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public SyllablesViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewModelProperty)
            Attach(ViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(ViewModel);
    }

    private void Attach(SyllablesViewModel? vm)
    {
        if (ReferenceEquals(vm, attached))
            return;
        if (attached is not null)
        {
            attached.CellsChanged -= OnCellsChanged;
            attached.PropertyChanged -= OnViewModelChanged;
            attached.Workspace.Transport.PropertyChanged -= OnTransportChanged;
        }
        attached = vm;
        if (vm is not null)
        {
            vm.CellsChanged += OnCellsChanged;
            vm.PropertyChanged += OnViewModelChanged;
            vm.Workspace.Transport.PropertyChanged += OnTransportChanged;
        }
        OnCellsChanged(this, EventArgs.Empty);
    }

    private void OnCellsChanged(object? sender, EventArgs e)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SyllablesViewModel.Selection))
            InvalidateVisual();
    }

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Transport.PositionSeconds))
            InvalidateVisual();
    }

    private (int FirstBar, int LastBar, TempoMap Map)? Bars()
    {
        if (attached?.Workspace.Project is not { } project || attached.Cells.Count == 0)
            return null;
        TempoMap map = project.Song.TempoMap;
        int first = map.BarAt(attached.Cells[0].Note.Start).Bar;
        int last = map.BarAt(attached.Cells[^1].Note.End - new Tick(1)).Bar;
        return (first, Math.Max(first, last), map);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int rows = Bars() is { } b ? b.LastBar - b.FirstBar + 1 : 1;
        return new Size(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, rows * RowHeight + Pad * 2);
    }

    /// <summary>The y of a bar's row, for scrolling to it.</summary>
    public double RowTop(int bar) => Bars() is { } bars ? Pad + Math.Max(0, bar - bars.FirstBar) * RowHeight : 0;

    private (Tick Start, Tick Length) BarSpan(TempoMap map, int bar)
    {
        Tick start = Tick.FromBeats(map.FirstBeatOfBar(bar));
        return (start, Tick.FromBeats(map.FirstBeatOfBar(bar + 1)) - start);
    }

    private double TrackWidth => Math.Max(50, Bounds.Width - LabelWidth - Pad);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(TimelinePalette.Background, new Rect(Bounds.Size));
        if (attached is not { } vm || Bars() is not { } bars)
        {
            context.DrawText(TimelinePalette.Label("No bars yet. Make a beat grid and mark the verses on the Beat map page; each bar then starts as one note to split with 2–9.", 12, TimelinePalette.MutedText), new Point(12, 14));
            return;
        }

        (int firstBar, int lastBar, TempoMap map) = bars;
        double width = TrackWidth;
        double now = vm.Workspace.Transport.PositionSeconds;

        // Rows with beat lines.
        for (int bar = firstBar; bar <= lastBar; bar++)
        {
            double y = Pad + (bar - firstBar) * RowHeight;
            (Tick start, Tick length) = BarSpan(map, bar);
            context.DrawText(TimelinePalette.Label(bar.ToString(), 11, TimelinePalette.MutedText), new Point(8, y + 15));
            int beats = (int)Math.Round(length.Beats);
            for (int b = 0; b <= beats; b++)
            {
                double x = LabelWidth + width * b / Math.Max(1, beats);
                context.DrawLine(b == 0 || b == beats ? BarPen : GridPen, new Point(x, y + 2), new Point(x, y + RowHeight - 2));
            }
        }

        (int First, int Last)? selection = vm.Selection;
        foreach (RhythmCell cell in vm.Cells)
        {
            RhythmNote note = cell.Note;
            bool selected = selection is { } s && cell.Index >= s.First && cell.Index <= s.Last;
            bool playing = cell.Syllable is not null && now >= map.SecondsAt(note.Start + note.Slide) && now < map.SecondsAt(note.End + note.Slide);
            string label = note.IsRest ? "" : cell.Syllable?.Text ?? "·";

            foreach ((Rect rect, bool firstPiece) in Pieces(map, firstBar, note))
            {
                if (note.IsRest)
                    context.DrawRectangle(null, RestPen, rect.Deflate(1), 3, 3);
                else
                    context.FillRectangle(playing ? PlayingFill : cell.Syllable is null ? EmptyFill : SungFill, rect.Deflate(1), 3);
                // Stressed syllables carry an amber bar along the top of their note.
                if (cell.Stressed && firstPiece)
                    context.FillRectangle(StressBrush, new Rect(rect.Left + 2, rect.Top + 1, Math.Max(0, rect.Width - 4), 3), 1.5f);
                // A note the aligner wasn't sure of has an orange dashed outline: worth checking by ear.
                if (note.IsDoubtful && !note.IsFixed && !selected)
                    context.DrawRectangle(null, DoubtfulPen, rect.Deflate(2), 3, 3);
                if (selected)
                    context.DrawRectangle(null, SelectedPen, rect.Deflate(1), 3, 3);
                // A fixed note (its timing set by hand; aligning again keeps it) has a teal corner.
                if (note.IsFixed && firstPiece && rect.Width > 10)
                {
                    var corner = new StreamGeometry();
                    using (StreamGeometryContext g = corner.Open())
                    {
                        g.BeginFigure(new Point(rect.Right - 9, rect.Top + 1), true);
                        g.LineTo(new Point(rect.Right - 1, rect.Top + 1));
                        g.LineTo(new Point(rect.Right - 1, rect.Top + 9));
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(FixedBrush, null, corner);
                }
                if (cell.Flagged && firstPiece)
                    context.DrawLine(FlagPen, new Point(rect.Left + 3, rect.Bottom - 3), new Point(rect.Right - 3, rect.Bottom - 3));
                if (firstPiece && rect.Width > 8)
                {
                    using (context.PushClip(rect))
                    {
                        context.DrawText(TimelinePalette.Label(label, 13), new Point(rect.Left + 4, rect.Top + 6));
                        if (note.Slide != Tick.Zero && attached.Workspace.Project is { } project)
                        {
                            double ms = SyllablesViewModel.SlideMs(project, note);
                            context.DrawText(TimelinePalette.Label($"{(ms > 0 ? "+" : "")}{ms:0}ms", 9, TimelinePalette.MutedText), new Point(rect.Left + 4, rect.Bottom - 15));
                        }
                    }
                }
            }
        }
    }

    /// <summary>A note's rectangles: one per bar it spans, shifted by its slide.</summary>
    private IEnumerable<(Rect Rect, bool First)> Pieces(TempoMap map, int firstBar, RhythmNote note)
    {
        Tick from = note.Start + note.Slide, to = note.End + note.Slide;
        int bar = map.BarAt(from).Bar;
        bool first = true;
        while (true)
        {
            (Tick barStart, Tick barLength) = BarSpan(map, bar);
            Tick barEnd = barStart + barLength;
            Tick a = Tick.Max(from, barStart), b = Tick.Min(to, barEnd);
            if (b > a)
            {
                double y = Pad + (bar - firstBar) * RowHeight;
                double x0 = LabelWidth + TrackWidth * (a - barStart).Value / barLength.Value;
                double x1 = LabelWidth + TrackWidth * (b - barStart).Value / barLength.Value;
                yield return (new Rect(x0, y + 4, Math.Max(3, x1 - x0), RowHeight - 8), first);
                first = false;
            }
            if (to <= barEnd || barLength.Value <= 0)
                yield break;
            bar++;
        }
    }

    private int HitTest(Point point)
    {
        if (attached is not { } vm || Bars() is not { } bars)
            return -1;
        (int firstBar, _, TempoMap map) = bars;
        int bar = firstBar + (int)Math.Floor((point.Y - Pad) / RowHeight);
        (Tick barStart, Tick barLength) = BarSpan(map, bar);
        Tick at = barStart + new Tick((long)((point.X - LabelWidth) / TrackWidth * barLength.Value));
        foreach (RhythmCell cell in vm.Cells)
        {
            if (at >= cell.Note.Start + cell.Note.Slide && at < cell.Note.End + cell.Note.Slide)
                return cell.Index;
        }
        // Fall back to the written position (a slid note leaves its slot).
        return vm.Cells.FirstOrDefault(c => at >= c.Note.Start && at < c.Note.End)?.Index ?? -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (attached is not { } vm)
            return;
        int index = HitTest(e.GetPosition(this));
        if (e.ClickCount == 2 && index >= 0)
        {
            vm.Select(index, extend: false);
            vm.ToggleRest();
        }
        else
        {
            vm.Select(index, extend: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (attached is not { } vm)
            return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        int? digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
            _ => null
        };

        switch (e.Key)
        {
            case Key.Left when ctrl:
                vm.Step(-1);
                break;
            case Key.Right when ctrl:
                vm.Step(1);
                break;
            case Key.Left:
                vm.Nudge(shift ? -10 : -1);
                break;
            case Key.Right:
                vm.Nudge(shift ? 10 : 1);
                break;
            case Key.A when ctrl:
                vm.SelectAll();
                break;
            case Key.C when ctrl:
                vm.CopySelection();
                break;
            case Key.V when ctrl:
                vm.PasteAtSelection();
                break;
            case Key.Delete:
            case Key.Back:
                vm.ResetSelection();
                break;
            case Key.R:
                vm.ToggleRest();
                break;
            case Key.S when !ctrl:
                vm.ToggleSelectionStress();
                break;
            case Key.F when !ctrl:
                vm.ToggleFixed();
                break;
            case Key.N when !ctrl:
                vm.SelectDoubtful(shift ? -1 : 1);
                break;
            case Key.Escape:
                vm.Select(-1, false);
                break;
            default:
                if (digit is 0)
                    vm.ToggleRest();
                else if (digit is { } parts && !ctrl)
                    vm.Split(parts);
                else
                    return;
                break;
        }
        e.Handled = true;
    }
}
