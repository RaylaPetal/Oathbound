using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace Oathbound.Plugin.UI;

/// A skinned vertex: two bones (indices into the model's bone list) and the first one's weight.
public readonly record struct MdlVertex(Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 Uv, byte Bone0, byte Bone1, float Weight0);

public sealed class MdlMesh
{
    public readonly List<MdlVertex> Vertices = new();
    public readonly List<ushort> Indices = new();
    public ushort Material;
}

/// Writes a game `.mdl` (version 5 layout): one level of detail, one submesh per mesh, every mesh sharing one bone table
/// of the model's whole bone list, a fixed vertex format, and one big bounding box so the game never culls it by size.
public static class MdlWriter
{
    public const uint Version = 0x01000005;
    private const int HeaderSize = 0x44;
    private const int ElementsPerDeclaration = 17;
    private const int DeclarationSize = ElementsPerDeclaration * 8;
    private const int BoneTableSlots = 64;

    // Vertex element types and usages, as the game names them.
    private const byte Single3 = 2, Single4 = 3, UByte4 = 5, NByte4 = 8;
    private const byte Position = 0, BlendWeights = 1, BlendIndices = 2, Normal = 3, Uv = 4, Tangent1 = 6, Color = 7;
    private const int Stride0 = 20, Stride1 = 36;

    public static byte[] Write(IReadOnlyList<string> bones, IReadOnlyList<string> materials, IReadOnlyList<MdlMesh> meshes,
        float extent)
    {
        if (bones.Count > BoneTableSlots) throw new ArgumentException("At most 64 bones.", nameof(bones));
        foreach (var mesh in meshes)
            if (mesh.Vertices.Count > ushort.MaxValue) throw new ArgumentException("Too many vertices in a mesh.", nameof(meshes));

        // Strings: bones, then materials.
        var strings = new MemoryStream();
        var boneOffsets = new uint[bones.Count];
        var materialOffsets = new uint[materials.Count];
        for (var i = 0; i < bones.Count; i++) boneOffsets[i] = AddString(strings, bones[i]);
        for (var i = 0; i < materials.Count; i++) materialOffsets[i] = AddString(strings, materials[i]);
        while (strings.Length % 4 != 0) strings.WriteByte(0);

        // Vertex and index buffers, each mesh's indices padded to a multiple of 8.
        var vertexData = new MemoryStream();
        var indexData = new MemoryStream();
        var vertexOffsets = new (uint Stream0, uint Stream1)[meshes.Count];
        var startIndices = new uint[meshes.Count];
        var vw = new BinaryWriter(vertexData);
        var iw = new BinaryWriter(indexData);
        for (var m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            vertexOffsets[m].Stream0 = (uint)vertexData.Length;
            foreach (var v in mesh.Vertices)
            {
                vw.Write(v.Position.X); vw.Write(v.Position.Y); vw.Write(v.Position.Z);
                var w0 = (byte)Math.Clamp(MathF.Round(v.Weight0 * 255f), 0f, 255f);
                vw.Write(w0); vw.Write((byte)(255 - w0)); vw.Write((byte)0); vw.Write((byte)0);
                vw.Write(v.Bone0); vw.Write(v.Bone1); vw.Write((byte)0); vw.Write((byte)0);
            }
            vertexOffsets[m].Stream1 = (uint)vertexData.Length;
            foreach (var v in mesh.Vertices)
            {
                vw.Write(v.Normal.X); vw.Write(v.Normal.Y); vw.Write(v.Normal.Z);
                vw.Write(Unorm(v.Tangent.X)); vw.Write(Unorm(v.Tangent.Y)); vw.Write(Unorm(v.Tangent.Z)); vw.Write(Unorm(v.Tangent.W));
                vw.Write(uint.MaxValue);
                vw.Write(v.Uv.X); vw.Write(v.Uv.Y); vw.Write(0f); vw.Write(0f);
            }
            startIndices[m] = (uint)(indexData.Length / 2);
            foreach (var index in mesh.Indices) iw.Write(index);
            while (indexData.Length % 16 != 0) iw.Write((ushort)0);
        }
        while (vertexData.Length % 16 != 0) vertexData.WriteByte(0);

        var runtime = new MemoryStream();
        var w = new BinaryWriter(runtime);
        w.Write((ushort)(bones.Count + materials.Count));
        w.Write((ushort)0);
        w.Write((uint)strings.Length);
        w.Write(strings.ToArray());

        // Model header (56 bytes).
        w.Write(extent * MathF.Sqrt(3f));
        w.Write((ushort)meshes.Count);
        w.Write((ushort)0); // attributes
        w.Write((ushort)meshes.Count); // one submesh each
        w.Write((ushort)materials.Count);
        w.Write((ushort)bones.Count);
        w.Write((ushort)1); // bone tables
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); // shapes, shape meshes, shape values
        w.Write((byte)1); // levels of detail
        w.Write((byte)0); // flags 1
        w.Write((ushort)0); // element ids
        w.Write((byte)0); // terrain shadow meshes
        w.Write((byte)0); // flags 2: no extra levels of detail
        w.Write(0f); w.Write(0f); // clip-out distances
        w.Write((ushort)0); // culling grids
        w.Write((ushort)0); // terrain shadow submeshes
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        w.Write(new byte[6]);

        // The three levels of detail; only the first has meshes. Buffer offsets are patched in once they're known.
        var lodPosition = runtime.Position;
        for (var lod = 0; lod < 3; lod++)
        {
            var count = lod == 0 ? meshes.Count : 0;
            var first = lod == 0 ? 0 : meshes.Count;
            w.Write((ushort)first); w.Write((ushort)count);
            w.Write(0f); w.Write(0f);
            for (var k = 0; k < 4; k++) { w.Write((ushort)(first + count)); w.Write((ushort)0); }
            for (var k = 0; k < 8; k++) w.Write(0u);
        }

        for (var m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            w.Write((ushort)mesh.Vertices.Count);
            w.Write((ushort)0);
            w.Write((uint)mesh.Indices.Count);
            w.Write(mesh.Material);
            w.Write((ushort)m); // its submesh
            w.Write((ushort)1);
            w.Write((ushort)0); // bone table
            w.Write(startIndices[m]);
            w.Write(vertexOffsets[m].Stream0); w.Write(vertexOffsets[m].Stream1); w.Write(0u);
            w.Write((byte)Stride0); w.Write((byte)Stride1); w.Write((byte)0);
            w.Write((byte)2); // streams
        }

        for (var m = 0; m < meshes.Count; m++)
        {
            w.Write(startIndices[m]);
            w.Write((uint)meshes[m].Indices.Count);
            w.Write(0u); // attributes
            w.Write((ushort)0); // into the submesh bone map
            w.Write((ushort)bones.Count);
        }

        foreach (var offset in materialOffsets) w.Write(offset);
        foreach (var offset in boneOffsets) w.Write(offset);

        for (var slot = 0; slot < BoneTableSlots; slot++) w.Write((ushort)(slot < bones.Count ? slot : 0));
        w.Write((byte)bones.Count);
        w.Write(new byte[3]);

        w.Write((uint)(bones.Count * 2));
        for (var i = 0; i < bones.Count; i++) w.Write((ushort)i);

        // Padding so the vertex data that follows starts 8-aligned.
        var beforeBoxes = HeaderSize + DeclarationSize * meshes.Count + runtime.Position + 1;
        var boxesSize = 32 * (4 + bones.Count);
        var padding = (byte)((8 - (beforeBoxes + boxesSize) % 8) % 8);
        w.Write(padding);
        w.Write(new byte[padding]);

        for (var box = 0; box < 4 + bones.Count; box++)
        {
            w.Write(-extent); w.Write(-extent); w.Write(-extent); w.Write(1f);
            w.Write(extent); w.Write(extent); w.Write(extent); w.Write(1f);
        }

        var stackSize = (uint)(DeclarationSize * meshes.Count);
        var runtimeSize = (uint)runtime.Length;
        var vertexStart = (uint)(HeaderSize + stackSize + runtimeSize);
        var indexStart = vertexStart + (uint)vertexData.Length;

        // Patch the first level of detail's buffer fields.
        runtime.Position = lodPosition + 28;
        w.Write(0u); // edge geometry size
        w.Write(indexStart); // edge geometry offset
        w.Write(0u); w.Write(0u); // polygon count, unknown
        w.Write((uint)vertexData.Length);
        w.Write((uint)indexData.Length);
        w.Write(vertexStart);
        w.Write(indexStart);

        var file = new MemoryStream();
        var f = new BinaryWriter(file);
        f.Write(Version);
        f.Write(stackSize);
        f.Write(runtimeSize);
        f.Write((ushort)meshes.Count); // one vertex declaration per mesh
        f.Write((ushort)materials.Count);
        f.Write(vertexStart); f.Write(vertexStart); f.Write(vertexStart);
        f.Write(indexStart); f.Write(indexStart); f.Write(indexStart);
        f.Write((uint)vertexData.Length); f.Write(0u); f.Write(0u);
        f.Write((uint)indexData.Length); f.Write(0u); f.Write(0u);
        f.Write((byte)1); // levels of detail
        f.Write(false); f.Write(false); f.Write((byte)0);

        for (var m = 0; m < meshes.Count; m++)
        {
            Element(f, 0, 0, Single3, Position);
            Element(f, 0, 12, NByte4, BlendWeights);
            Element(f, 0, 16, UByte4, BlendIndices);
            Element(f, 1, 0, Single3, Normal);
            Element(f, 1, 12, NByte4, Tangent1);
            Element(f, 1, 16, NByte4, Color);
            Element(f, 1, 20, Single4, Uv);
            Element(f, 0xFF, 0, 0, 0);
            f.Write(new byte[DeclarationSize - 8 * 8]);
        }

        f.Write(runtime.ToArray());
        f.Write(vertexData.ToArray());
        f.Write(indexData.ToArray());
        return file.ToArray();
    }

    private static void Element(BinaryWriter w, byte stream, byte offset, byte type, byte usage)
    {
        w.Write(stream); w.Write(offset); w.Write(type); w.Write(usage);
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
    }

    private static byte Unorm(float signed) => (byte)Math.Clamp(MathF.Round((signed * 0.5f + 0.5f) * 255f), 0f, 255f);

    private static uint AddString(MemoryStream strings, string text)
    {
        var offset = (uint)strings.Length;
        strings.Write(Encoding.ASCII.GetBytes(text));
        strings.WriteByte(0);
        return offset;
    }
}
