using System;
using System.Numerics;

namespace Oathbound.Plugin.UI;

/// A bone transform as the game stores it: `world = Translation + Rotation · (Scale · point)`.
public readonly record struct BonePose(Vector3 Translation, Quaternion Rotation, float Scale)
{
    public static readonly BonePose Identity = new(Vector3.Zero, Quaternion.Identity, 1f);

    public Vector3 Apply(Vector3 point) => Translation + Vector3.Transform(point * Scale, Rotation);

    /// `this` after `inner`: `(a · b).Apply(p) == a.Apply(b.Apply(p))`.
    public BonePose Then(BonePose inner) => new(Apply(inner.Translation),
        Quaternion.Normalize(Rotation * inner.Rotation), Scale * inner.Scale);

    public BonePose Inverse()
    {
        var rotation = Quaternion.Inverse(Rotation);
        var scale = 1f / Scale;
        return new BonePose(Vector3.Transform(-Translation, rotation) * scale, rotation, scale);
    }
}

/// Where each of the model's bones goes so its rope-space mesh lies along the simulated rope.
public static class LeashModelPose
{
    /// Small enough to vanish, large enough that the game never divides by it.
    public const float CollapsedScale = 0.001f;

    /// `points` run from the leading end (rope-space z = 0) to the grip. Fills one world transform per rope bone
    /// (mapping rope space to world) and, last, the handle's (mapping its loop to run from `handleTop` to the grip).
    /// The mesh past the rope's length is gathered into the hand.
    public static void Desired(ReadOnlySpan<Vector3> points, Vector3 handleTop, Span<BonePose> bones)
    {
        var count = points.Length;
        if (count < 2) throw new ArgumentException("A rope needs two points.", nameof(points));
        var ropeBones = LeashModelRig.RopeBones.Length;
        if (bones.Length < ropeBones + 1) throw new ArgumentException("Too few bones.", nameof(bones));

        Span<float> along = stackalloc float[count];
        Span<Quaternion> frames = stackalloc Quaternion[count];
        along[0] = 0f;
        for (var i = 1; i < count; i++) along[i] = along[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        Frames(points, frames);
        var length = along[count - 1];
        var grip = points[count - 1];

        var segment = 0;
        var gathered = false;
        for (var j = 0; j < ropeBones; j++)
        {
            var z = LeashModelRig.BoneZ[j];
            if (z <= length)
            {
                while (segment < count - 2 && along[segment + 1] < z) segment++;
                var span = along[segment + 1] - along[segment];
                var t = span > 1e-6f ? Math.Clamp((z - along[segment]) / span, 0f, 1f) : 0f;
                var position = Vector3.Lerp(points[segment], points[segment + 1], t);
                var rotation = Quaternion.Slerp(frames[segment], frames[segment + 1], t);
                bones[j] = new BonePose(position - Vector3.Transform(new Vector3(0f, 0f, z), rotation), rotation, 1f);
                continue;
            }

            // The first bone past the end keeps its size, so the last links before the hand aren't squeezed.
            var end = frames[count - 1];
            var scale = gathered ? CollapsedScale : 1f;
            var anchorZ = gathered ? z : length;
            bones[j] = new BonePose(grip - Vector3.Transform(new Vector3(0f, 0f, anchorZ * scale), end), end, scale);
            gathered = true;
        }

        bones[ropeBones] = Handle(handleTop, grip, points[count - 1] - points[count - 2]);
    }

    /// The handle loop runs along its -Y from its origin; that goes to `top` (in the fist when the hand is closed, at
    /// the hand when it hangs), -Y toward the grip, and the loop's plane along the pull. A rope held straight in the
    /// hand (the Line style) has no handle.
    public static BonePose Handle(Vector3 top, Vector3 grip, Vector3 pull)
    {
        var hand = top;
        var down = grip - hand;
        if (down.LengthSquared() < 1e-6f) return new BonePose(hand, Quaternion.Identity, CollapsedScale);
        var up = -Vector3.Normalize(down);
        var forward = pull - up * Vector3.Dot(pull, up);
        if (forward.LengthSquared() < 1e-8f) forward = Perpendicular(up);
        return new BonePose(hand, Basis(Vector3.Normalize(forward), up), 1f);
    }

    /// Each point's frame, its +Z along the rope, carried from point to point without twisting.
    public static void Frames(ReadOnlySpan<Vector3> points, Span<Quaternion> frames)
    {
        var count = points.Length;
        var previous = Tangent(points, 0);
        var side = Vector3.Cross(Vector3.UnitY, previous);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Perpendicular(previous);
        for (var i = 0; i < count; i++)
        {
            var tangent = Tangent(points, i);
            side = Vector3.Transform(side, FromTo(previous, tangent));
            side = Vector3.Normalize(side - tangent * Vector3.Dot(side, tangent));
            frames[i] = Basis(tangent, Vector3.Cross(tangent, side));
            previous = tangent;
        }
    }

    /// The rotation taking +Z to `z` and +Y to `y` (`y` is made perpendicular to `z`).
    private static Quaternion Basis(Vector3 z, Vector3 y)
    {
        y = Vector3.Normalize(y - z * Vector3.Dot(y, z));
        var x = Vector3.Cross(y, z);
        var m = new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    private static Vector3 Tangent(ReadOnlySpan<Vector3> points, int i)
    {
        var a = points[Math.Max(i - 1, 0)];
        var b = points[Math.Min(i + 1, points.Length - 1)];
        var d = b - a;
        return d.LengthSquared() > 1e-10f ? Vector3.Normalize(d) : Vector3.UnitZ;
    }

    private static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        var dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        if (dot > 0.99999f) return Quaternion.Identity;
        var axis = Vector3.Cross(a, b);
        if (axis.LengthSquared() < 1e-10f) axis = Perpendicular(a);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    private static Vector3 Perpendicular(Vector3 v) =>
        Vector3.Normalize(Vector3.Cross(v, MathF.Abs(v.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
}
