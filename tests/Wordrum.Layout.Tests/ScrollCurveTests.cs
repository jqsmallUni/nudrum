using Wordrum.Layout.Scene;

namespace Wordrum.Layout.Tests;

public class ScrollCurveTests
{
    private static readonly ScrollCurve Curve = new([
        new ScrollCurve.Step(1.0, 1.0, 0),
        new ScrollCurve.Step(3.0, 2.0, 1),
        new ScrollCurve.Step(5.0, 4.5, 3)
    ]);

    [Theory]
    [InlineData(0.0, 0.0)]   // before the first row: the first row waits at the ruler
    [InlineData(1.5, 0.0)]
    [InlineData(2.0, 0.0)]   // ease starts
    [InlineData(2.5, 0.5)]   // half way (smoothstep is symmetric)
    [InlineData(3.0, 1.0)]
    [InlineData(4.75, 2.0)]  // half way from row 1 to row 3, skipping an empty row
    [InlineData(9.0, 3.0)]
    public void Value_holds_then_eases(double seconds, double expected)
    {
        Assert.Equal(expected, Curve.ValueAt(seconds), 9);
    }

    [Fact]
    public void Empty_curve_stays_on_row_zero() => Assert.Equal(0, ScrollCurve.Empty.ValueAt(12));

    [Fact]
    public void Steps_must_be_in_time_order()
    {
        Assert.Throws<ArgumentException>(() => new ScrollCurve([new(2, 2, 0), new(1, 1, 1)]));
    }
}
