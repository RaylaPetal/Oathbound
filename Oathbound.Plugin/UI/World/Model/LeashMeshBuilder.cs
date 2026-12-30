using System;
using System.Numerics;

namespace Oathbound.Plugin.UI;

/// The 3D leash's geometry in "rope space": the rope runs along +Z from the Sub's end (z = 0) to `MaxLength`, and each
/// vertex is skinned to the two rope bones around its z. The handle loop hangs along -Y from the origin, on its own bone.
public static class LeashMeshBuilder
{
    // Link and handle sizes match the drawn leash.
    public const float LinkLength = 0.05f;
    public const float LinkWidth = 0.028f;
    public const float LinkPitch = 0.037f;
    public const float WireRadius = 0.006f;
    public const float HandleHeight = 0.17f;
    public const float HandleWidth = 0.09f;
    public const float HandleStrap = 0.012f;
    public const float RopeRadius = 0.015f;
    /// The strap is a flat band; the ring at its bottom takes up the rest of the handle's height.
    public const float StrapHalfWidth = 0.011f;
    public const float StrapHalfThickness = 0.003f;
    public const float RingRadius = 0.014f;
    public const float RingWire = 0.0035f;
    public const float StrapHeight = HandleHeight - RingRadius * 2f + RingWire;
    /// The clip takes this much of the Sub's end of the rope; the links start after it.
    public const float ClipLength = 0.058f;
    private const int LinkSteps = 14;
    private const int LinkSides = 8;
    private const int HandleSteps = 24;
    private const int RingSteps = 16;
    private const int RopeSides = 8;
    private const float StrapUvRepeats = 4f;
    private const float RopeRingSpacing = 0.05f;

    public static MdlMesh Chain()
    {
        var mesh = new MdlMesh { Material = 0 };
        Clip(mesh);
        Ring(mesh);
        var count = (int)((LeashModelRig.MaxLength - ClipLength) / LinkPitch);
        var centre = new Vector3[LinkSteps];
        for (var i = 0; i < count; i++)
        {
            var z = ClipLength + LinkPitch * (i + 0.5f);
            // A quarter turn between neighbours is what makes them interlock.
            var side = i % 2 == 0 ? Vector3.UnitX : Vector3.UnitY;
            Oval(centre, new Vector3(0f, 0f, z), Vector3.UnitZ, side, LinkLength / 2f - WireRadius, LinkWidth / 2f - WireRadius);
            ClosedTube(mesh, centre, Vector3.Cross(Vector3.UnitZ, side), WireRadius, LinkSides, RopeSkin);
        }
        return mesh;
    }

    /// The Line style's round rope.
    public static MdlMesh Rope()
    {
        var mesh = new MdlMesh { Material = 0 };
        var rings = (int)(LeashModelRig.MaxLength / RopeRingSpacing) + 1;
        for (var r = 0; r < rings; r++)
        {
            var z = MathF.Min(r * RopeRingSpacing, LeashModelRig.MaxLength);
            var skin = RopeSkin(new Vector3(0f, 0f, z));
            for (var j = 0; j < RopeSides; j++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * j / RopeSides);
                var normal = new Vector3(cos, sin, 0f);
                mesh.Vertices.Add(new MdlVertex(new Vector3(0f, 0f, z) + normal * RopeRadius, normal,
                    new Vector4(-sin, cos, 0f, 1f), new Vector2(0.5f, 0.5f), skin.Bone0, skin.Bone1, skin.Weight0));
            }
            if (r == 0) continue;
            var a = (r - 1) * RopeSides;
            var b = r * RopeSides;
            for (var j = 0; j < RopeSides; j++)
                Quad(mesh, a + j, b + j, b + (j + 1) % RopeSides, a + (j + 1) % RopeSides);
        }
        return mesh;
    }

    /// The strap the hand closes on: a flat leather band in a loop, hanging along -Y from the origin, on the handle bone.
    public static MdlMesh Handle()
    {
        var mesh = new MdlMesh { Material = 1 };
        var centre = new Vector3[HandleSteps];
        for (var k = 0; k < HandleSteps; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / HandleSteps);
            centre[k] = new Vector3(sin * (HandleWidth / 2f - StrapHalfThickness),
                -StrapHeight / 2f - cos * (StrapHeight / 2f - StrapHalfThickness), 0f);
        }
        ClosedTube(mesh, centre, Vector3.UnitZ, StrapHalfThickness, LinkSides, OnHandle, StrapHalfWidth, StrapUvRepeats);
        return mesh;
    }

    /// The metal ring the strap runs through, its bottom where the chain starts. Turned across the strap's loop.
    private static void Ring(MdlMesh mesh)
    {
        var centre = new Vector3[RingSteps];
        var middle = new Vector3(0f, -(HandleHeight - RingRadius - RingWire), 0f);
        for (var k = 0; k < RingSteps; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / RingSteps);
            centre[k] = middle + (Vector3.UnitY * cos + Vector3.UnitZ * sin) * RingRadius;
        }
        ClosedTube(mesh, centre, Vector3.UnitX, RingWire, LinkSides, OnHandle);
    }

    /// A snap clip at the Sub's end: a hook loop, a barrel and the eye the first link runs through. It doesn't bend,
    /// so all of it is on the first rope bone.
    private static void Clip(MdlMesh mesh)
    {
        const float HookWire = 0.0032f, HookLength = 0.034f, HookWidth = 0.02f;
        const float BarrelFrom = 0.032f, BarrelTo = 0.047f, BarrelRadius = 0.0055f;
        const float EyeRadius = 0.0075f, EyeWire = 0.003f;

        var hook = new Vector3[LinkSteps];
        Oval(hook, new Vector3(0f, 0f, HookLength / 2f + HookWire), Vector3.UnitZ, Vector3.UnitX,
            HookLength / 2f - HookWire, HookWidth / 2f - HookWire);
        ClosedTube(mesh, hook, Vector3.UnitY, HookWire, LinkSides, OnFirst);

        Cylinder(mesh, BarrelFrom, BarrelTo, BarrelRadius, LinkSides, OnFirst);

        // Across the first link, so the two read as linked.
        var eye = new Vector3[RingSteps];
        var middle = new Vector3(0f, 0f, ClipLength - EyeRadius + EyeWire);
        for (var k = 0; k < RingSteps; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / RingSteps);
            eye[k] = middle + (Vector3.UnitZ * cos + Vector3.UnitY * sin) * EyeRadius;
        }
        ClosedTube(mesh, eye, Vector3.UnitX, EyeWire, LinkSides, OnFirst);
    }

    private static (byte Bone0, byte Bone1, float Weight0) OnHandle(Vector3 at) =>
        ((byte)LeashModelRig.HandleIndex, (byte)LeashModelRig.HandleIndex, 1f);

    private static (byte Bone0, byte Bone1, float Weight0) OnFirst(Vector3 at) => (0, 0, 1f);

    /// A rounded oval's centre line, as a chain link's.
    private static void Oval(Vector3[] centre, Vector3 middle, Vector3 along, Vector3 side, float halfLength, float halfWidth)
    {
        for (var k = 0; k < centre.Length; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / centre.Length);
            centre[k] = middle + along * (MathF.CopySign(MathF.Pow(MathF.Abs(cos), 0.7f), cos) * halfLength) +
                side * (MathF.CopySign(MathF.Pow(MathF.Abs(sin), 0.7f), sin) * halfWidth);
        }
    }

    /// A capped cylinder along +Z.
    private static void Cylinder(MdlMesh mesh, float from, float to, float radius, int sides,
        Func<Vector3, (byte Bone0, byte Bone1, float Weight0)> skin)
    {
        var first = mesh.Vertices.Count;
        foreach (var z in new[] { from, to })
            for (var j = 0; j < sides; j++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * j / sides);
                var normal = new Vector3(cos, sin, 0f);
                var at = new Vector3(0f, 0f, z) + normal * radius;
                var (bone0, bone1, weight0) = skin(at);
                mesh.Vertices.Add(new MdlVertex(at, normal, new Vector4(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), bone0, bone1, weight0));
            }
        for (var j = 0; j < sides; j++)
            Quad(mesh, first + j, first + sides + j, first + sides + (j + 1) % sides, first + (j + 1) % sides);

        // Caps get their own vertices, so their flat faces don't round the barrel's edge.
        foreach (var (z, facing) in new[] { (from, -1f), (to, 1f) })
        {
            var cap = mesh.Vertices.Count;
            var normal = new Vector3(0f, 0f, facing);
            for (var j = 0; j <= sides; j++)
            {
                var at = new Vector3(0f, 0f, z);
                if (j < sides)
                {
                    var (sin, cos) = MathF.SinCos(MathF.Tau * j / sides);
                    at += new Vector3(cos, sin, 0f) * radius;
                }
                var (bone0, bone1, weight0) = skin(at);
                mesh.Vertices.Add(new MdlVertex(at, normal, new Vector4(1f, 0f, 0f, 1f), new Vector2(0.5f, 0.5f), bone0, bone1, weight0));
            }
            for (var j = 0; j < sides; j++)
            {
                // Wound the way the tubes' quads are, seen from outside.
                var (a, b) = facing > 0f ? (cap + (j + 1) % sides, cap + j) : (cap + j, cap + (j + 1) % sides);
                mesh.Indices.Add((ushort)(cap + sides)); mesh.Indices.Add((ushort)a); mesh.Indices.Add((ushort)b);
            }
        }
    }

    private static (byte Bone0, byte Bone1, float Weight0) RopeSkin(Vector3 at)
    {
        var (bone, weight) = LeashModelRig.Skin(at.Z);
        return ((byte)bone, (byte)(bone + 1), weight);
    }

    /// A tube round a closed centre line lying in the plane across `planeNormal`. `width` makes it a flat band that
    /// wide along `planeNormal` instead of round; `uvRepeats` runs the texture that many times along it.
    private static void ClosedTube(MdlMesh mesh, Vector3[] centre, Vector3 planeNormal, float radius, int sides,
        Func<Vector3, (byte Bone0, byte Bone1, float Weight0)> skin, float width = 0f, float uvRepeats = 0f)
    {
        var across = width > 0f ? width : radius;
        var first = mesh.Vertices.Count;
        var n = centre.Length;
        for (var k = 0; k < n; k++)
        {
            var tangent = Vector3.Normalize(centre[(k + 1) % n] - centre[(k + n - 1) % n]);
            var outward = Vector3.Normalize(Vector3.Cross(tangent, planeNormal));
            var (bone0, bone1, weight0) = skin(centre[k]);
            for (var j = 0; j < sides; j++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * j / sides);
                // An ellipse's normal leans toward its flat side.
                var normal = Vector3.Normalize(outward * (cos * across) + planeNormal * (sin * radius));
                var uv = uvRepeats > 0f ? new Vector2(uvRepeats * k / n, (float)j / sides) : new Vector2(0.5f, 0.5f);
                mesh.Vertices.Add(new MdlVertex(centre[k] + outward * (cos * radius) + planeNormal * (sin * across), normal,
                    new Vector4(tangent, 1f), uv, bone0, bone1, weight0));
            }
        }
        for (var k = 0; k < n; k++)
        {
            var a = first + k * sides;
            var b = first + (k + 1) % n * sides;
            for (var j = 0; j < sides; j++)
                Quad(mesh, a + j, b + j, b + (j + 1) % sides, a + (j + 1) % sides);
        }
    }

    private static void Quad(MdlMesh mesh, int a, int b, int c, int d)
    {
        mesh.Indices.Add((ushort)a); mesh.Indices.Add((ushort)b); mesh.Indices.Add((ushort)c);
        mesh.Indices.Add((ushort)a); mesh.Indices.Add((ushort)c); mesh.Indices.Add((ushort)d);
    }
}
