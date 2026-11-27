using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Media;
using PlacementMode = Avalonia.Controls.PlacementMode;
using Avalonia.Threading;

namespace Wordrum.App.Controls;

/// <summary>Picks a colour from anywhere on the screen. The Windows head provides one; elsewhere there's none.</summary>
public interface IScreenColourPicker
{
    /// <summary>Lets the user click any pixel on screen. Null when they cancel (Escape or right-click).</summary>
    Task<Color?> PickAsync(TopLevel owner);
}

/// <summary>
/// A colour entry: a swatch that opens a colour wheel, the hex value to type in, and an eyedropper that picks a colour
/// from the screen. <see cref="Value"/> is a "#RRGGBB" string. Dragging around the wheel sends many colours; the swatch
/// follows at once, and <see cref="Value"/> is set once the colour stops changing, so a drag is one undoable change.
/// </summary>
public sealed class ColourField : UserControl
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<ColourField, string?>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The screen picker, set once by the app from its platform. Without one the eyedropper is hidden.</summary>
    public static IScreenColourPicker? ScreenPicker { get; set; }

    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(350);

    private readonly ColorView wheel;
    private readonly Button swatch;
    private readonly Border swatchFill;
    private readonly TextBox hex;
    private readonly Button eyedropper;
    private readonly DispatcherTimer settle;
    private Color? pending;
    private bool syncing;

    public ColourField()
    {
        wheel = new ColorView
        {
            ColorSpectrumShape = Avalonia.Controls.ColorSpectrumShape.Ring,
            IsAlphaEnabled = false,
            IsAlphaVisible = false
        };
        wheel.ColorChanged += (_, e) =>
        {
            if (syncing)
                return;
            pending = e.NewColor;
            swatchFill!.Background = new SolidColorBrush(e.NewColor);
            settle!.Stop();
            settle.Start();
        };
        swatchFill = new Border { CornerRadius = new CornerRadius(3), BorderBrush = new SolidColorBrush(Color.Parse("#44FFFFFF")), BorderThickness = new Thickness(1) };
        swatch = new Button
        {
            Width = 32,
            Height = 26,
            MinHeight = 0,
            Padding = new Thickness(3),
            Content = swatchFill,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Flyout = new Flyout { Content = wheel, Placement = PlacementMode.BottomEdgeAlignedLeft }
        };
        ToolTip.SetTip(swatch, "Pick the colour on the wheel");
        ((Flyout)swatch.Flyout).Closed += (_, _) => Commit();

        hex = new TextBox { MinHeight = 26, Padding = new Thickness(6, 2), VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(hex, "Or type a hex colour, e.g. #E07A5F");
        hex.LostFocus += (_, _) => CommitText();
        hex.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitText();
                e.Handled = true;
            }
        };

        eyedropper = new Button
        {
            Classes = { "icon" },
            Content = new LucideIcon { Data = Application.Current?.FindResource("Icon.Pipette") as Geometry, Width = 15, Height = 15 },
            Width = 28,
            MinHeight = 26,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsVisible = ScreenPicker is not null
        };
        ToolTip.SetTip(eyedropper, "Pick a colour from anywhere on the screen (Esc cancels)");
        eyedropper.Click += async (_, _) => await PickFromScreenAsync();

        settle = new DispatcherTimer(SettleTime, DispatcherPriority.Normal, (_, _) => Commit());
        settle.Stop();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 4 };
        grid.Children.Add(swatch);
        Grid.SetColumn(hex, 1);
        grid.Children.Add(hex);
        Grid.SetColumn(eyedropper, 2);
        grid.Children.Add(eyedropper);
        Content = grid;
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && pending is null)
            Show(Value);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Commit(); // a drag that hadn't settled yet still counts
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Saves a colour picked on the wheel that hasn't been saved yet.</summary>
    public void Commit()
    {
        settle.Stop();
        if (pending is not { } colour)
            return;
        pending = null;
        Set(colour);
    }

    private void CommitText()
    {
        if (Color.TryParse(hex.Text?.Trim(), out Color colour))
            Set(colour);
        else
            Show(Value); // not a colour: back to the current one
    }

    private async Task PickFromScreenAsync()
    {
        if (ScreenPicker is not { } picker || TopLevel.GetTopLevel(this) is not { } top)
            return;
        Commit();
        if (await picker.PickAsync(top) is { } colour)
            Set(colour);
    }

    private void Set(Color colour)
    {
        string text = ToHex(colour);
        Show(text);
        if (!string.Equals(text, Value, StringComparison.OrdinalIgnoreCase))
            Value = text;
    }

    private void Show(string? value)
    {
        syncing = true;
        try
        {
            hex.Text = value ?? "";
            if (Color.TryParse(value, out Color colour))
            {
                wheel.Color = colour;
                swatchFill.Background = new SolidColorBrush(colour);
            }
        }
        finally
        {
            syncing = false;
        }
    }

    public static string ToHex(Color colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
}
