using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "Leash detail steps down with distance".
public class LeashDetailTests
{
    [Theory]
    [InlineData(30f, LeashDetail.Full)]
    [InlineData(10f, LeashDetail.Reduced)]
    [InlineData(6f, LeashDetail.Strokes)]
    [InlineData(2f, LeashDetail.Line)]
    public void Zooming_out_steps_down(float pixels, LeashDetail expected)
    {
        Assert.Equal(expected, LeashDetails.Next(LeashDetail.Full, pixels));
    }

    [Fact]
    public void Coming_back_needs_the_gap()
    {
        var detail = LeashDetails.Next(LeashDetail.Full, LeashDetails.ReducedBelow - 0.5f);
        Assert.Equal(LeashDetail.Reduced, detail);
        // Hovering just above the mark keeps the coarser level.
        detail = LeashDetails.Next(detail, LeashDetails.ReducedBelow + 0.5f);
        Assert.Equal(LeashDetail.Reduced, detail);
        detail = LeashDetails.Next(detail, LeashDetails.ReducedBelow + LeashDetails.Gap + 0.5f);
        Assert.Equal(LeashDetail.Full, detail);
    }

    [Fact]
    public void Off_screen_keeps_the_level()
    {
        Assert.Equal(LeashDetail.Strokes, LeashDetails.Next(LeashDetail.Strokes, 0f));
    }
}
