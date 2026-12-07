using System.Numerics;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "Leash is drawn solid and lit".
public class LeashShadingTests
{
    private static readonly Vector3 Iron = new(0.3f, 0.3f, 0.32f);
    private static readonly Vector3 Forward = new(0f, 0f, 1f);
    private static readonly Vector3 Light = LeashShading.KeyLight(Forward);
    private static readonly Vector3 ToCamera = -Forward;

    private static float Brightness(Vector4 c) => c.X + c.Y + c.Z;

    [Fact]
    public void Light_comes_from_above_and_from_behind_the_viewer()
    {
        Assert.True(Light.Y > 0.5f);
        Assert.True(Vector3.Dot(Light, Forward) < 0f);
    }

    [Fact]
    public void A_face_toward_the_light_is_brighter_than_one_away()
    {
        var toward = LeashShading.Shade(Iron, Light, ToCamera, Light, LeashShading.MetalSpecular, 1f, 1f);
        var away = LeashShading.Shade(Iron, -Light, ToCamera, Light, LeashShading.MetalSpecular, 1f, 1f);
        Assert.True(Brightness(toward) > Brightness(away));
    }

    [Fact]
    public void Opacity_passes_through()
    {
        var shaded = LeashShading.Shade(Iron, Light, ToCamera, Light, LeashShading.MetalSpecular, 1f, 0.6f);
        Assert.Equal(0.6f, shaded.W, 4);
    }

    [Fact]
    public void Leather_has_a_weaker_highlight_than_metal()
    {
        // Facing halfway between the light and the camera is where the highlight peaks.
        var half = Vector3.Normalize(Light + ToCamera);
        var metal = LeashShading.Shade(Iron, half, ToCamera, Light, LeashShading.MetalSpecular, 1f, 1f);
        var leather = LeashShading.Shade(Iron, half, ToCamera, Light, LeashShading.LeatherSpecular, 1f, 1f);
        Assert.True(Brightness(metal) > Brightness(leather));
    }
}
