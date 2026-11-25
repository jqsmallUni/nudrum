using Wordrum.Core.Model;
using Wordrum.Layout.Fonts;
using Wordrum.Layout.Scene;
using Wordrum.Layout.Text;

namespace Wordrum.Layout.Tests;

public class TextTests : IDisposable
{
    private readonly FontLibrary fonts = new();

    [Fact]
    public void Shaping_maps_glyphs_back_to_characters()
    {
        ShapedText shaped = fonts.Default.Shape("block");

        Assert.Equal(5, shaped.Glyphs.Length);
        Assert.Equal([0, 1, 2, 3, 4], shaped.Clusters);
        Assert.All(shaped.Advances, advance => Assert.True(advance > 0));
    }

    [Theory]
    [InlineData(60f)]
    [InlineData(200f)]
    [InlineData(600f)]
    public void A_syllable_fills_its_slot(float slot)
    {
        FittedText fitted = TextFitter.Fit(fonts.Default, "block", slot, 64, new LyricStyle(), capStretch: false);

        Assert.Equal(slot, fitted.AdvanceWidth, 0.5f);
        Assert.NotNull(fitted.Blob);
        Assert.True(fitted.InkBounds.Top < 0, "ink rises above the baseline");
    }

    [Fact]
    public void More_room_means_heavier_type()
    {
        var style = new LyricStyle();
        FittedText tight = TextFitter.Fit(fonts.Default, "block", 60, 64, style, false);
        FittedText roomy = TextFitter.Fit(fonts.Default, "block", 300, 64, style, false);

        Assert.True(roomy.Weight > tight.Weight);
    }

    [Fact]
    public void A_words_last_syllable_stops_stretching_at_the_cap()
    {
        var style = new LyricStyle { AxisFitting = false, MaxScaleX = 1.3 };
        FittedText fitted = TextFitter.Fit(fonts.Default, "go", 2000, 64, style, capStretch: true);

        Assert.Equal(1.3f, fitted.ScaleX, 3);
        Assert.True(fitted.AdvanceWidth < 2000);
    }

    [Fact]
    public void Empty_text_fits_to_nothing()
    {
        FittedText fitted = TextFitter.Fit(fonts.Default, "", 100, 64, new LyricStyle(), false);

        Assert.Empty(fitted.Glyphs);
        Assert.Null(fitted.Blob);
    }

    public void Dispose() => fonts.Dispose();
}
