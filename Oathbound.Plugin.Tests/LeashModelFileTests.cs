using System;
using System.Linq;
using System.Numerics;
using System.Text;
using Lumina.Data.Files;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "3D leash follows the rope and the look": the generated files load as game files.
public class LeashModelFileTests
{
    private const float Extent = LeashModelRig.Extent;

    private static byte[] Model(MdlMesh body) => MdlWriter.Write(LeashModelRig.AllBones,
        [LeashModelRig.MetalMaterialName, LeashModelRig.HandleMaterialName], [body, LeashMeshBuilder.Handle()], LeashModelRig.Extent);

    private static string Name(MdlFile mdl, uint offset)
    {
        var end = Array.IndexOf(mdl.Strings, (byte)0, (int)offset);
        return Encoding.ASCII.GetString(mdl.Strings, (int)offset, end - (int)offset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Model_loads_with_the_rig_bones_and_materials(bool chain)
    {
        var mdl = LuminaParse.Load<MdlFile>(Model(chain ? LeashMeshBuilder.Chain() : LeashMeshBuilder.Rope()));

        Assert.Equal(MdlWriter.Version, mdl.FileHeader.Version);
        Assert.Equal(LeashModelRig.AllBones, mdl.BoneNameOffsets.Select(o => Name(mdl, o)));
        Assert.Equal([LeashModelRig.MetalMaterialName, LeashModelRig.HandleMaterialName],
            mdl.MaterialNameOffsets.Select(o => Name(mdl, o)));
        Assert.Equal(2, mdl.Meshes.Length);
        Assert.Single(mdl.BoneTables);
        Assert.Equal(LeashModelRig.AllBones.Length, mdl.BoneTables[0].BoneCount);
        Assert.Equal(LeashModelRig.AllBones.Length, mdl.BoneBoundingBoxes.Length);
        Assert.Equal(Extent, mdl.BoundingBoxes.Max[0]);
        Assert.Equal(-Extent, mdl.BoundingBoxes.Min[1]);
    }

    [Fact]
    public void Every_vertex_is_fully_weighted_to_known_bones()
    {
        var bytes = Model(LeashMeshBuilder.Chain());
        var mdl = LuminaParse.Load<MdlFile>(bytes);
        var vertexStart = (int)mdl.FileHeader.VertexOffset[0];
        foreach (var mesh in mdl.Meshes)
        {
            var stream0 = vertexStart + (int)mesh.VertexBufferOffset[0];
            for (var v = 0; v < mesh.VertexCount; v++)
            {
                var at = stream0 + v * mesh.VertexBufferStride[0];
                var position = new Vector3(BitConverter.ToSingle(bytes, at), BitConverter.ToSingle(bytes, at + 4),
                    BitConverter.ToSingle(bytes, at + 8));
                Assert.True(MathF.Abs(position.X) < Extent && MathF.Abs(position.Y) < Extent && MathF.Abs(position.Z) < Extent);
                Assert.Equal(255, bytes[at + 12] + bytes[at + 13] + bytes[at + 14] + bytes[at + 15]);
                Assert.True(bytes[at + 16] < LeashModelRig.AllBones.Length);
                Assert.True(bytes[at + 17] < LeashModelRig.AllBones.Length);
            }
        }
    }

    [Fact]
    public void Indices_stay_inside_each_mesh()
    {
        var bytes = Model(LeashMeshBuilder.Chain());
        var mdl = LuminaParse.Load<MdlFile>(bytes);
        var indexStart = (int)mdl.FileHeader.IndexOffset[0];
        foreach (var mesh in mdl.Meshes)
        {
            Assert.Equal(0u, mesh.IndexCount % 3);
            for (var i = 0; i < mesh.IndexCount; i++)
                Assert.True(BitConverter.ToUInt16(bytes, indexStart + (int)(mesh.StartIndex + i) * 2) < mesh.VertexCount);
        }
    }

    [Fact]
    public void Material_loads_with_its_textures_and_colour_rows()
    {
        var bytes = MtrlWriter.Write(new Vector3(0.5f, 0.4f, 0.3f), 0.3f, 1f, LeashModelRig.NormalTexturePath,
            LeashModelRig.MaskTexturePath, LeashModelRig.IndexTexturePath);
        var mtrl = LuminaParse.Load<MtrlFile>(bytes);

        Assert.Equal(MtrlWriter.Version, mtrl.FileHeader.Version);
        Assert.Equal(3, mtrl.TextureOffsets.Length);
        var shader = Encoding.ASCII.GetString(mtrl.Strings, mtrl.FileHeader.ShaderPackageNameOffset, "character.shpk".Length);
        Assert.Equal("character.shpk", shader);
        Assert.Equal(MtrlWriter.Rows * MtrlWriter.RowHalves * 2, mtrl.FileHeader.DataSetSize);

        var row = MtrlWriter.Row(new Vector3(MathF.Pow(0.5f, 2.2f), MathF.Pow(0.4f, 2.2f), MathF.Pow(0.3f, 2.2f)), 0.3f, 1f);
        var table = ColorTable(bytes);
        for (var r = 0; r < MtrlWriter.Rows; r++)
            for (var k = 0; k < MtrlWriter.RowHalves; k++)
                Assert.Equal(row[k], (float)table[r * MtrlWriter.RowHalves + k], 2);

        // This Lumina reads only a 512-byte table, so what follows a 32-row table is read by hand.
        var after = TableStart(bytes) + mtrl.FileHeader.DataSetSize;
        Assert.Equal(bytes.Length, after + 12 + 3 * 12);
        Assert.Equal(3, BitConverter.ToUInt16(bytes, after + 6));
        for (var s = 0; s < 3; s++) Assert.Equal(s, bytes[after + 12 + s * 12 + 8]);
    }

    [Fact]
    public void Texture_loads_as_a_flat_colour()
    {
        var tex = LuminaParse.Load<TexFile>(TexWriter.Flat(4, 10, 20, 30, 255));
        Assert.Equal(4, tex.Header.Width);
        Assert.Equal(4, tex.Header.Height);
        Assert.Equal(64, tex.ImageData.Length);
        Assert.Equal(new byte[] { 30, 20, 10, 255 }, tex.ImageData[..4]);
    }

    private static Half[] ColorTable(byte[] mtrl)
    {
        var dataSetSize = BitConverter.ToUInt16(mtrl, 6);
        var start = TableStart(mtrl);
        var halves = new Half[dataSetSize / 2];
        for (var i = 0; i < halves.Length; i++) halves[i] = BitConverter.ToHalf(mtrl, start + i * 2);
        return halves;
    }

    private static int TableStart(byte[] mtrl) => 16 + 4 * mtrl[12] + 4 * mtrl[13] + 4 * mtrl[14] + BitConverter.ToUInt16(mtrl, 8) + mtrl[15];
}
