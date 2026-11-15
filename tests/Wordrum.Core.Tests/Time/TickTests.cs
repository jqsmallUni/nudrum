using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Time;

public class TickTests
{
    [Theory]
    [InlineData(1, 4, 240)]   // 16th
    [InlineData(1, 8, 120)]   // 32nd
    [InlineData(1, 6, 160)]   // 16th triplet
    [InlineData(1, 12, 80)]   // 32nd triplet
    [InlineData(7, 2, 3360)]  // 3.5 beats
    public void FromBeats_fraction_is_exact_for_every_grid(long numerator, long denominator, long expected)
    {
        Assert.Equal(expected, Tick.FromBeats(numerator, denominator).Value);
    }

    [Fact]
    public void FromBeats_rejects_zero_denominator()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Tick.FromBeats(1, 0));
    }

    [Fact]
    public void Arithmetic_and_comparison()
    {
        Tick a = new(960), b = new(240);

        Assert.Equal(new Tick(1200), a + b);
        Assert.Equal(new Tick(720), a - b);
        Assert.True(b < a);
        Assert.Equal(1.0, a.Beats);
        Assert.Equal(b, Tick.Min(a, b));
    }
}
