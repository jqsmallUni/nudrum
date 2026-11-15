using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.Core.Tests.Model;

public class ParamTrackTests
{
    private static readonly ParamTrack<double> Track = new()
    {
        Keys =
        [
            new Keyframe<double>(new Tick(0), 0, Interp.Linear),
            new Keyframe<double>(new Tick(1000), 10, Interp.Step),
            new Keyframe<double>(new Tick(2000), 20)
        ]
    };

    [Theory]
    [InlineData(-5, 0)]      // before the first key
    [InlineData(500, 5)]     // linear
    [InlineData(1500, 10)]   // step holds
    [InlineData(2000, 20)]
    [InlineData(9000, 20)]   // after the last key
    public void ValueAt_interpolates_by_the_earlier_key(long tick, double expected)
    {
        Assert.Equal(expected, Track.ValueAt(new Tick(tick)), 1e-9);
    }

    [Fact]
    public void EaseInOut_is_symmetric_around_the_midpoint()
    {
        var track = new ParamTrack<double>
        {
            Keys = [new Keyframe<double>(new Tick(0), 0, Interp.EaseInOut), new Keyframe<double>(new Tick(100), 1)]
        };

        Assert.Equal(0.5, track.ValueAt(new Tick(50)), 1e-9);
        Assert.True(track.ValueAt(new Tick(10)) < 0.1);
    }

    [Fact]
    public void Empty_track_uses_the_fallback()
    {
        Assert.Equal(3, new ParamTrack<double>().ValueAt(Tick.Zero, fallback: 3));
        Assert.Equal("x", new ParamTrack<string>().StepValueAt(Tick.Zero, "x"));
    }
}
