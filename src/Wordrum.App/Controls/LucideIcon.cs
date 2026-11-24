using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Wordrum.App.Controls;

/// <summary>
/// An outline icon: a 24×24 path (see Theme/Icons.axaml) stroked at 2 px with round caps, scaled to the control's size.
/// The colour follows the surrounding text colour, so icons in menus and buttons change with hover and selection.
/// </summary>
public sealed class LucideIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<LucideIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<LucideIcon>();

    static LucideIcon()
    {
        AffectsRender<LucideIcon>(DataProperty, ForegroundProperty);
        WidthProperty.OverrideDefaultValue<LucideIcon>(18);
        HeightProperty.OverrideDefaultValue<LucideIcon>(18);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Foreground is not { } brush)
            return;

        double scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        double dx = (Bounds.Width - 24 * scale) / 2, dy = (Bounds.Height - 24 * scale) / 2;
        var pen = new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy)))
            context.DrawGeometry(null, pen, data);
    }
}
