using System;
using System.Numerics;

namespace Oathbound.Plugin.UI;

/// The 3D leash's geometry in "rope space": the rope runs along +Z from the Sub's end (z = 0) to `MaxLength`, and each
/// vertex is skinned to the two rope bones around its z. The handle loop hangs along -Y from the origin, on its own bone.
public static class LeashMeshBuilder
{
    // Link and handle sizes match the drawn leash.
    public const float LinkLength = 0.075f;
    public const float LinkWidth = 0.042f;
    public const float LinkPitch = 0.056f;
    public const float WireRadius = 0.009f;
    public const float HandleHeight = 0.17f;
    public const float HandleWidth = 0.09f;
    public const float HandleStrap = 0.012f;
    public const float RopeRadius = 0.015f;
    private const int LinkSteps = 12;
    private const int LinkSides = 6;
    private const int HandleSteps = 16;
    private const int RopeSides = 6;
    private const float RopeRingSpacing = 0.05f;

    public static MdlMesh Chain()
    {
        var mesh = new MdlMesh { Material = 0 };
        var count = (int)(LeashModelRig.MaxLength / LinkPitch);
        var centre = new Vector3[LinkSteps];
        for (var i = 0; i < count; i++)
        {
            var z = LinkPitch * (i + 0.5f);
            // A quarter turn between neighbours is what makes them interlock.
            var side = i % 2 == 0 ? Vector3.UnitX : Vector3.UnitY;
            for (var k = 0; k < LinkSteps; k++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * k / LinkSteps);
                var along = MathF.CopySign(MathF.Pow(MathF.Abs(cos), 0.7f), cos) * (LinkLength / 2f - WireRadius);
                var across = MathF.CopySign(MathF.Pow(MathF.Abs(sin), 0.7f), sin) * (LinkWidth / 2f - WireRadius);
                centre[k] = new Vector3(0f, 0f, z) + Vector3.UnitZ * along + side * across;
            }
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

    public static MdlMesh Handle()
    {
        var mesh = new MdlMesh { Material = 1 };
        var centre = new Vector3[HandleSteps];
        for (var k = 0; k < HandleSteps; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / HandleSteps);
            centre[k] = new Vector3(sin * (HandleWidth / 2f - HandleStrap), -HandleHeight / 2f - cos * (HandleHeight / 2f - HandleStrap), 0f);
        }
        var handle = (byte)LeashModelRig.HandleIndex;
        ClosedTube(mesh, centre, Vector3.UnitZ, HandleStrap, LinkSides, _ => (handle, handle, 1f));
        return mesh;
    }

    private static (byte Bone0, byte Bone1, float Weight0) RopeSkin(Vector3 at)
    {
        var (bone, weight) = LeashModelRig.Skin(at.Z);
        return ((byte)bone, (byte)(bone + 1), weight);
    }

    private static void ClosedTube(MdlMesh mesh, Vector3[] centre, Vector3 planeNormal, float radius, int sides,
        Func<Vector3, (byte Bone0, byte Bone1, float Weight0)> skin)
    {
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
                var normal = outward * cos + planeNormal * sin;
                mesh.Vertices.Add(new MdlVertex(centre[k] + normal * radius, normal, new Vector4(tangent, 1f),
                    new Vector2(0.5f, 0.5f), bone0, bone1, weight0));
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
