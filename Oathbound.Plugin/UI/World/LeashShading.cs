using System;
using System.Numerics;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.UI;

/// Lighting for the drawn leash. The light follows the camera rather than the game's sun, so the leash reads the same
/// at night or with the sun behind the viewer.
public static class LeashShading
{
    public const float Ambient = 0.28f;
    public const float Diffuse = 0.72f;
    public const float MetalSpecular = 0.55f;
    public const float LeatherSpecular = MetalSpecular * 0.2f;
    private const float Shininess = 24f;
    /// How much of the highlight takes the surface's own colour; the rest is white.
    private const float HighlightTint = 0.3f;

    /// From above, a little to the camera's left and from behind the viewer.
    public static Vector3 KeyLight(Vector3 cameraForward)
    {
        var forward = cameraForward.LengthSquared() > 1e-8f ? Vector3.Normalize(cameraForward) : -Vector3.UnitZ;
        var left = Vector3.Cross(Vector3.UnitY, forward);
        left = left.LengthSquared() > 1e-8f ? Vector3.Normalize(left) : Vector3.UnitX;
        return Vector3.Normalize(0.8f * Vector3.UnitY + 0.35f * left - 0.45f * forward);
    }

    /// ImGui's packed colour (red in the low byte). Not ImGui's own converter: this runs per face.
    public static uint Pack(Vector4 color)
    {
        static uint Byte(float v) => (uint)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);
        return Byte(color.X) | Byte(color.Y) << 8 | Byte(color.Z) << 16 | Byte(color.W) << 24;
    }

    /// RGBA for a face, with the viewer's brightness and opacity applied. `toCamera` points from the face to the camera.
    public static Vector4 Shade(Vector3 baseColor, Vector3 normal, Vector3 toCamera, Vector3 light, float specular,
        float brightness, float opacity)
    {
        var lambert = MathF.Max(0f, Vector3.Dot(normal, light));
        var color = baseColor * (Ambient + Diffuse * lambert);
        var half = light + toCamera;
        if (specular > 0f && lambert > 0f && half.LengthSquared() > 1e-8f)
        {
            var highlight = MathF.Pow(MathF.Max(0f, Vector3.Dot(normal, Vector3.Normalize(half))), Shininess) * specular;
            color += Vector3.Lerp(Vector3.One, baseColor, HighlightTint) * highlight;
        }
        color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * Math.Clamp(brightness, PluginConfig.MinLeashBrightness, 1f);
        return new Vector4(color, Math.Clamp(opacity, PluginConfig.MinLeashOpacity, 1f));
    }
}
