using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Time;

public class QuantizeGridTests
{
    [Theory]
    [InlineData(100, 0)]
    [InlineData(130, 240)]
    [InlineData(120, 0)]     // tie goes to the earlier position
    [InlineData(1000, 960)]
    [InlineData(-130, -240)]
    public void Straight_sixteenths(long input, long expected)
    {
        var grid = new QuantizeGrid(GridDivision.Sixteenth);

        Assert.Equal(expected, grid.Quantize(new Tick(input)).Value);
    }

    [Fact]
    public void Triplet_swing_moves_the_offbeat_sixteenth_to_two_thirds()
    {
        var grid = new QuantizeGrid(GridDivision.Sixteenth, Swing: 2.0 / 3);

        Assert.Equal(80, grid.SwingDelayTicks);
        Assert.Equal(320, grid.Quantize(new Tick(300)).Value);
        Assert.Equal(480, grid.Quantize(new Tick(420)).Value);
    }

    [Theory]
    [InlineData(GridDivision.EighthTriplet, 320)]
    [InlineData(GridDivision.SixteenthTriplet, 160)]
    [InlineData(GridDivision.ThirtySecondTriplet, 80)]
    public void Triplet_step_sizes(GridDivision division, long step)
    {
        Assert.Equal(step, new QuantizeGrid(division).StepTicks);
    }

    [Fact]
    public void Floor_is_the_start_of_the_step_a_tick_is_in_with_swing()
    {
        var straight = new QuantizeGrid(GridDivision.Eighth);
        Assert.Equal(480, straight.Floor(new Tick(959)).Value);
        Assert.Equal(960, straight.Floor(new Tick(960)).Value);
        Assert.Equal(-480, straight.Floor(new Tick(-1)).Value);

        var swung = new QuantizeGrid(GridDivision.Eighth, 1);          // the off-beat moves to 720
        Assert.Equal(0, swung.Floor(new Tick(700)).Value);
        Assert.Equal(720, swung.Floor(new Tick(721)).Value);
    }
}
