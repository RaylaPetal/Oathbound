using System.Numerics;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "Slack and taut behavior" (the ground under the leash): interpolation between samples and filling misses.
public class LeashGroundTests
{
    private static readonly Vector3 A = new(0f, 1f, 0f);
    private static readonly Vector3 B = new(8f, 2f, 0f);

    [Fact]
    public void Projection_is_clamped_to_the_ends()
    {
        Assert.Equal(0f, LeashGround.Along(A, B, new Vector3(-3f, 0f, 2f)));
        Assert.Equal(1f, LeashGround.Along(A, B, new Vector3(12f, 0f, -1f)));
        Assert.Equal(0.5f, LeashGround.Along(A, B, new Vector3(4f, 9f, 3f)), 4);
    }

    [Fact]
    public void Heights_are_interpolated_between_samples()
    {
        float[] heights = [0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f];
        Assert.Equal(2.5f, LeashGround.Interpolate(A, B, heights, new Vector3(2.5f, 0f, 0f)), 4);
        Assert.Equal(8f, LeashGround.Interpolate(A, B, heights, new Vector3(20f, 0f, 0f)), 4);
    }

    [Fact]
    public void All_misses_fall_back()
    {
        var raw = new float?[LeashGround.Samples];
        var heights = new float[LeashGround.Samples];
        var hits = new bool[LeashGround.Samples];
        LeashGround.Fill(raw, -2f, heights, hits);
        Assert.All(heights, h => Assert.Equal(-2f, h));
        Assert.All(hits, Assert.False);
    }

    [Fact]
    public void A_miss_takes_its_neighbour()
    {
        float?[] raw = [null, 1f, 1f, null, 3f, 3f, 3f, 3f, null];
        var heights = new float[raw.Length];
        var hits = new bool[raw.Length];
        LeashGround.Fill(raw, -5f, heights, hits);
        Assert.Equal(1f, heights[0]);
        Assert.Equal(1f, heights[3]);
        Assert.Equal(3f, heights[8]);
        Assert.False(hits[3]);
        Assert.True(hits[4]);
    }
}
