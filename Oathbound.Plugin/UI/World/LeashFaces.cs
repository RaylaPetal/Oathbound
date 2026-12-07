using System;
using System.Collections.Generic;
using System.Numerics;

namespace Oathbound.Plugin.UI;

/// Shaded tube faces for the drawn leash, sorted far to near before submission. The draw list fades against the
/// world's depth but doesn't sort our own faces, so back faces are skipped and the rest painted back to front.
public sealed class LeashFaces
{
    private struct Face
    {
        public Vector3 A, B, C, D;
        public uint Color;
        public float Depth;
    }

    private sealed class FarFirst : IComparer<Face>
    {
        public int Compare(Face x, Face y) => y.Depth.CompareTo(x.Depth);
    }

    private static readonly FarFirst Order = new();

    private Face[] faces = new Face[4096];
    private int count;
    private Vector3 eye;
    private Vector3 light;
    private float brightness;
    private float opacity;
    private readonly Vector3[] ringA = new Vector3[8];
    private readonly Vector3[] ringB = new Vector3[8];
    private readonly Vector3[] tangents = new Vector3[LeashRope.MaxPoints];
    private readonly Vector3[] normals = new Vector3[LeashRope.MaxPoints];

    public void Begin(Vector3 camera, Vector3 lookAt, float brightness, float opacity)
    {
        count = 0;
        eye = camera;
        light = LeashShading.KeyLight(lookAt - camera);
        this.brightness = brightness;
        this.opacity = opacity;
    }

    /// Faces submitted by the last flush.
    public int LastFlushed { get; private set; }

    public void Flush(WorldStrokeRenderer.Batch batch)
    {
        LastFlushed = count;
        Array.Sort(faces, 0, count, Order);
        for (var i = 0; i < count; i++)
        {
            ref var face = ref faces[i];
            batch.Quad(face.A, face.B, face.C, face.D, face.Color);
        }
        count = 0;
    }

    /// A closed ring of tube round `centreline` (a loop lying in the plane with normal `planeNormal`): a chain link or
    /// the handle loop.
    public void ClosedTube(ReadOnlySpan<Vector3> centreline, Vector3 planeNormal, float radius, int sides, Vector3 baseColor,
        float specular)
    {
        var n = centreline.Length;
        if (n < 3) return;
        sides = Math.Clamp(sides, 3, ringA.Length);
        Ring(centreline, n - 1, 0, 1, planeNormal, radius, sides, ringA);
        for (var k = 0; k < n; k++)
        {
            Ring(centreline, k, (k + 1) % n, (k + 2) % n, planeNormal, radius, sides, ringB);
            Band(ringA, ringB, centreline[k], centreline[(k + 1) % n], sides, baseColor, specular);
            Array.Copy(ringB, ringA, sides);
        }
    }

    /// An open tube along `points`, framed by parallel transport so it doesn't twist: the Line-style rope.
    public void OpenTube(ReadOnlySpan<Vector3> points, float radius, int sides, Vector3 baseColor, float specular)
    {
        var n = Math.Min(points.Length, tangents.Length);
        if (n < 2) return;
        sides = Math.Clamp(sides, 3, ringA.Length);
        for (var i = 0; i < n; i++)
        {
            var t = points[Math.Min(i + 1, n - 1)] - points[Math.Max(i - 1, 0)];
            tangents[i] = t.LengthSquared() > 1e-10f ? Vector3.Normalize(t) : Vector3.UnitX;
        }
        normals[0] = Perpendicular(tangents[0], Vector3.UnitY, eye - points[0]);
        for (var i = 1; i < n; i++)
            normals[i] = Vector3.Normalize(Vector3.Transform(normals[i - 1], FromTo(tangents[i - 1], tangents[i])));
        OpenRing(points[0], tangents[0], normals[0], radius, sides, ringA);
        for (var i = 1; i < n; i++)
        {
            OpenRing(points[i], tangents[i], normals[i], radius, sides, ringB);
            Band(ringA, ringB, points[i - 1], points[i], sides, baseColor, specular);
            Array.Copy(ringB, ringA, sides);
        }
    }

    /// The ring of vertices round centreline point `k`, using its neighbours for the local direction.
    private static void Ring(ReadOnlySpan<Vector3> line, int before, int k, int after, Vector3 planeNormal, float radius, int sides,
        Vector3[] ring)
    {
        var tangent = line[after] - line[before];
        var outward = Vector3.Cross(tangent, planeNormal);
        outward = outward.LengthSquared() > 1e-12f ? Vector3.Normalize(outward) : Vector3.UnitY;
        for (var j = 0; j < sides; j++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * (j + 0.5f) / sides);
            ring[j] = line[k] + (outward * cos + planeNormal * sin) * radius;
        }
    }

    private static void OpenRing(Vector3 at, Vector3 tangent, Vector3 normal, float radius, int sides, Vector3[] ring)
    {
        var binormal = Vector3.Cross(tangent, normal);
        for (var j = 0; j < sides; j++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * (j + 0.5f) / sides);
            ring[j] = at + (normal * cos + binormal * sin) * radius;
        }
    }

    private void Band(Vector3[] a, Vector3[] b, Vector3 centreA, Vector3 centreB, int sides, Vector3 baseColor, float specular)
    {
        var axis = (centreA + centreB) / 2f;
        for (var j = 0; j < sides; j++)
        {
            var next = (j + 1) % sides;
            var middle = (a[j] + a[next] + b[j] + b[next]) / 4f;
            var normal = middle - axis;
            if (normal.LengthSquared() < 1e-14f) continue;
            normal = Vector3.Normalize(normal);
            var toCamera = eye - middle;
            var depth = toCamera.LengthSquared();
            if (Vector3.Dot(normal, toCamera) <= 0f) continue;
            toCamera /= MathF.Sqrt(depth);
            var color = LeashShading.Pack(LeashShading.Shade(baseColor, normal, toCamera, light, specular, brightness, opacity));
            if (count == faces.Length) Array.Resize(ref faces, faces.Length * 2);
            faces[count++] = new Face { A = a[j], B = b[j], C = b[next], D = a[next], Color = color, Depth = depth };
        }
    }

    /// A unit vector perpendicular to `axis`, as close to `preferred` as possible (else to `fallback`).
    public static Vector3 Perpendicular(Vector3 axis, Vector3 preferred, Vector3 fallback)
    {
        var p = preferred - axis * Vector3.Dot(preferred, axis);
        if (p.LengthSquared() < 1e-6f) p = fallback - axis * Vector3.Dot(fallback, axis);
        if (p.LengthSquared() < 1e-6f) p = Vector3.Cross(axis, MathF.Abs(axis.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ);
        return Vector3.Normalize(p);
    }

    /// The shortest rotation taking unit vector `from` to unit vector `to`.
    public static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        if (dot > 0.99999f) return Quaternion.Identity;
        if (dot < -0.99999f)
        {
            var axis = Vector3.Cross(Vector3.UnitX, from);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(Vector3.UnitY, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1f + dot));
    }
}
