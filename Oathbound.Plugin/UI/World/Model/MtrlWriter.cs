using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace Oathbound.Plugin.UI;

/// Writes a `character.shpk` material with a Dawntrail colour table (32 rows of 32 halves) whose every row is the same
/// surface, so the index texture doesn't matter.
public static class MtrlWriter
{
    public const uint Version = 0x01030000;
    public const int Rows = 32;
    public const int RowHalves = 32;
    private const string ShaderPackage = "character.shpk";

    // Colour table row fields.
    private const int Diffuse = 0, Specular = 4, Emissive = 8, Roughness = 16, Metalness = 18;

    // Sampler ids (CRC of the shader's sampler names) and the usual wrap/filter flags.
    private const uint SamplerNormal = 0x0C5EC1F1, SamplerMask = 0x8A4E82B6, SamplerIndex = 0x565F8FD8;
    private const uint SamplerFlags = 0x000F8340;

    /// Colour table present, 8 × vec4 per row (2^3), 32 rows (2^5), no dye table.
    private static readonly byte[] TableFlags = [0x34, 0x05, 0x00, 0x00];

    /// `color` is the surface's sRGB colour.
    public static byte[] Write(Vector3 color, float roughness, float metalness, string normal, string mask, string index)
    {
        var strings = new MemoryStream();
        var textureOffsets = new List<ushort>();
        foreach (var path in new[] { normal, mask, index }) textureOffsets.Add(Add(strings, path));
        var uvSet = Add(strings, "map1");
        var colorSet = Add(strings, "colorSet1");
        var shader = Add(strings, ShaderPackage);
        while (strings.Length % 4 != 0) strings.WriteByte(0);

        var table = new MemoryStream();
        var tw = new BinaryWriter(table);
        var row = Row(Linear(color), Math.Clamp(roughness, 0.02f, 1f), Math.Clamp(metalness, 0f, 1f));
        for (var r = 0; r < Rows; r++)
            foreach (var value in row) tw.Write((Half)value);

        var body = new MemoryStream();
        var b = new BinaryWriter(body);
        foreach (var offset in textureOffsets) { b.Write(offset); b.Write((ushort)0); }
        b.Write(uvSet); b.Write((ushort)0);
        b.Write(colorSet); b.Write((ushort)0);
        b.Write(strings.ToArray());
        b.Write(TableFlags);
        b.Write(table.ToArray());
        b.Write((ushort)0); // shader values size
        b.Write((ushort)0); // shader keys
        b.Write((ushort)0); // constants
        b.Write((ushort)3); // samplers
        b.Write((ushort)0); b.Write((ushort)0); // material flags
        foreach (var (id, texture) in new[] { (SamplerNormal, (byte)0), (SamplerMask, (byte)1), (SamplerIndex, (byte)2) })
        {
            b.Write(id); b.Write(SamplerFlags); b.Write(texture); b.Write(new byte[3]);
        }

        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write(Version);
        w.Write((ushort)(16 + body.Length));
        w.Write((ushort)table.Length);
        w.Write((ushort)strings.Length);
        w.Write(shader);
        w.Write((byte)textureOffsets.Count);
        w.Write((byte)1); // uv sets
        w.Write((byte)1); // colour sets
        w.Write((byte)TableFlags.Length);
        w.Write(body.ToArray());
        return file.ToArray();
    }

    /// One colour table row: the shader's defaults with our colour, roughness and metalness.
    public static float[] Row(Vector3 linearColor, float roughness, float metalness)
    {
        float[] row = [1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 1, 0.1f, 0.2f, 5, 0, 0.5f, 0, 0, 0, 0, 0, 0, 0, 0, 0.008f, 1, 0, 16, 0, 0, 16];
        row[Diffuse] = linearColor.X; row[Diffuse + 1] = linearColor.Y; row[Diffuse + 2] = linearColor.Z;
        row[Specular] = row[Specular + 1] = row[Specular + 2] = 1f;
        row[Emissive] = row[Emissive + 1] = row[Emissive + 2] = 0f;
        row[Roughness] = roughness;
        row[Metalness] = metalness;
        return row;
    }

    private static Vector3 Linear(Vector3 srgb) =>
        new(MathF.Pow(Math.Clamp(srgb.X, 0f, 1f), 2.2f), MathF.Pow(Math.Clamp(srgb.Y, 0f, 1f), 2.2f), MathF.Pow(Math.Clamp(srgb.Z, 0f, 1f), 2.2f));

    private static ushort Add(MemoryStream strings, string text)
    {
        var offset = (ushort)strings.Length;
        strings.Write(Encoding.ASCII.GetBytes(text));
        strings.WriteByte(0);
        return offset;
    }
}

/// Writes an uncompressed B8G8R8A8 `.tex` of one flat colour.
public static class TexWriter
{
    private const uint Texture2D = 0x00800000;
    private const uint B8G8R8A8 = 0x1450;
    private const int HeaderSize = 80;

    public static byte[] Flat(int size, byte r, byte g, byte b, byte a)
    {
        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write(Texture2D);
        w.Write(B8G8R8A8);
        w.Write((ushort)size); w.Write((ushort)size); w.Write((ushort)1);
        w.Write((byte)1); // mip levels
        w.Write((byte)1); // array size
        w.Write(0u); w.Write(0u); w.Write(0u); // level of detail offsets
        w.Write((uint)HeaderSize);
        for (var i = 1; i < 13; i++) w.Write(0u);
        for (var i = 0; i < size * size; i++) { w.Write(b); w.Write(g); w.Write(r); w.Write(a); }
        return file.ToArray();
    }
}
