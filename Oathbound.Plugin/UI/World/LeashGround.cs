using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace Oathbound.Plugin.UI;

/// The ground under a rope: heights sampled along the line between its ends, re-sampled once an end has moved.
/// Raycasts must run on the framework thread.
public sealed class LeashGround
{
    public const int Samples = 9;
    public const float ResampleDistance = 0.03f;
    /// Rays start this far above the higher end, so a step up between the ends is still found.
    private const float RayStart = 1.6f;
    private const float RayLength = 6f;
    /// A hit higher than this above the higher end is a ceiling or overhang, not the ground.
    private const float CeilingMargin = 0.05f;

    private readonly float?[] raw = new float?[Samples];
    private readonly float[] heights = new float[Samples];
    private readonly bool[] hits = new bool[Samples];
    private Vector3 sampledA, sampledB;
    private bool known;
    private bool failed;
    private float fallbackY;

    /// Logged once per session for every rope that loses its raycasts.
    private static bool warned;

    /// Cached so stepping a rope allocates nothing.
    public Func<Vector3, float> HeightAt { get; }

    public LeashGround() => HeightAt = Height;

    /// Re-samples when an end has moved, or when the flat fallback height changed while raycasts are off.
    public void Update(Vector3 a, Vector3 b, float fallback)
    {
        fallbackY = fallback;
        if (failed)
        {
            Flat(fallback);
            return;
        }
        if (known && Vector3.Distance(a, sampledA) < ResampleDistance && Vector3.Distance(b, sampledB) < ResampleDistance)
            return;
        try
        {
            var high = MathF.Max(a.Y, b.Y);
            for (var i = 0; i < Samples; i++)
                raw[i] = Cast(Vector3.Lerp(a, b, i / (float)(Samples - 1)), high);
            Fill(raw, fallback, heights, hits);
        }
        catch (Exception ex)
        {
            failed = true;
            if (!warned)
            {
                warned = true;
                Plugin.Log.Warning(ex, "Leash: couldn't read the ground under the leash - using a flat floor instead.");
            }
            Flat(fallback);
        }
        sampledA = a;
        sampledB = b;
        known = true;
    }

    /// Whether the ground under `p` was really found, rather than filled in.
    public bool IsRealAt(Vector3 p)
    {
        if (!known || failed) return false;
        var f = Along(sampledA, sampledB, p) * (Samples - 1);
        var i = Math.Min((int)f, Samples - 2);
        return hits[i] && hits[i + 1];
    }

    private float Height(Vector3 p) => known ? Interpolate(sampledA, sampledB, heights, p) : fallbackY;

    private void Flat(float y)
    {
        Array.Fill(heights, y);
        Array.Fill(hits, false);
        known = true;
    }

    private static float? Cast(Vector3 at, float highEnd)
    {
        var origin = new Vector3(at.X, highEnd + RayStart, at.Z);
        if (!BGCollisionModule.RaycastMaterialFilter(origin, -Vector3.UnitY, out var hit, RayLength)) return null;
        var y = hit.Point.Y;
        return float.IsFinite(y) && y <= highEnd + CeilingMargin ? y : null;
    }

    /// Misses take the nearest found neighbour's height (left first), else `fallback`.
    public static void Fill(ReadOnlySpan<float?> raw, float fallback, Span<float> heights, Span<bool> hits)
    {
        for (var i = 0; i < raw.Length; i++)
        {
            hits[i] = raw[i].HasValue;
            if (raw[i] is { } y)
            {
                heights[i] = y;
                continue;
            }
            float? left = null, right = null;
            for (var k = i - 1; k >= 0 && left is null; k--) left = raw[k];
            for (var k = i + 1; k < raw.Length && right is null; k++) right = raw[k];
            heights[i] = left ?? right ?? fallback;
        }
    }

    /// 0 at `a`, 1 at `b`: where `p` falls along the flat line between them, clamped to the ends.
    public static float Along(Vector3 a, Vector3 b, Vector3 p)
    {
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ap = new Vector2(p.X - a.X, p.Z - a.Z);
        var lengthSquared = ab.LengthSquared();
        return lengthSquared > 1e-6f ? Math.Clamp(Vector2.Dot(ap, ab) / lengthSquared, 0f, 1f) : 0f;
    }

    public static float Interpolate(Vector3 a, Vector3 b, ReadOnlySpan<float> heights, Vector3 p)
    {
        var f = Along(a, b, p) * (heights.Length - 1);
        var i = Math.Min((int)f, heights.Length - 2);
        return heights[i] + (heights[i + 1] - heights[i]) * (f - i);
    }
}
