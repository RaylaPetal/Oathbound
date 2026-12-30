using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Oathbound.Plugin.Config;

namespace Oathbound.Plugin.UI;

/// The generated files for each look, written once to `<root>/<hash>/` and handed to Penumbra as game path → file.
public sealed class LeashModelFiles
{
    /// Bump whenever the generated files change, so old folders are never reused.
    public const int GeneratorVersion = 3;
    private const int TextureSize = 4;

    /// Metal accessories whose material uses the shader the generated ones do; the first one found is the base.
    private static readonly string[] BaseMaterials =
    [
        "chara/accessory/a0140/material/v0001/mt_c0101a0140_rir_a.mtrl",
        "chara/accessory/a0164/material/v0001/mt_c0101a0164_rir_a.mtrl",
        "chara/accessory/a0165/material/v0001/mt_c0101a0165_rir_a.mtrl",
    ];

    private readonly string root;
    private readonly Lazy<MtrlBase?> materialBase = new(ReadBase);
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> written = new();

    /// Clears every folder from earlier sessions: they're cheap to make again and this keeps the cache from growing.
    public LeashModelFiles(string root)
    {
        this.root = root;
        try
        {
            if (Directory.Exists(root))
                foreach (var folder in Directory.GetDirectories(root)) Directory.Delete(folder, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[leash-model] couldn't clear the old leash model files");
        }
    }

    public static string Hash(LeashStyle style, LeashLook look)
    {
        var text = FormattableString.Invariant(
            $"{GeneratorVersion}|{style}|{Color(look.MetalColor)}|{Color(look.HandleColor)}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    public string Folder(LeashStyle style, LeashLook look) => Path.Combine(root, Hash(style, look));

    /// Game path → file on disk. Throws if the files can't be written.
    public IReadOnlyDictionary<string, string> Ensure(LeashStyle style, LeashLook look)
    {
        var hash = Hash(style, look);
        if (written.TryGetValue(hash, out var known)) return known;

        var folder = Path.Combine(root, hash);
        Directory.CreateDirectory(folder);
        var files = new Dictionary<string, string>();
        void Put(string gamePath, string name, byte[] bytes)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes);
            files[gamePath] = path;
        }

        // A rope held straight in the hand has no handle, ring or clip.
        MdlMesh[] meshes = style == LeashStyle.Line ? [LeashMeshBuilder.Rope()] : [LeashMeshBuilder.Chain(), LeashMeshBuilder.Handle()];
        Put(LeashModelRig.ModelPath, "leash.mdl", MdlWriter.Write(LeashModelRig.AllBones,
            [LeashModelRig.MetalMaterialName, LeashModelRig.HandleMaterialName], meshes, LeashModelRig.Extent));

        var from = materialBase.Value;
        var (roughness, metalness) = style == LeashStyle.Line ? (0.8f, 0f) : (0.28f, 1f);
        Put(LeashModelRig.MetalMaterialPath, "metal.mtrl", MtrlWriter.Write(look.MetalColor, roughness, metalness,
            LeashModelRig.NormalTexturePath, LeashModelRig.MaskTexturePath, LeashModelRig.IndexTexturePath, from));
        Put(LeashModelRig.HandleMaterialPath, "handle.mtrl", MtrlWriter.Write(look.HandleColor, 0.62f, 0f,
            LeashModelRig.NormalTexturePath, LeashModelRig.MaskTexturePath, LeashModelRig.IndexTexturePath, from));

        // A flat normal, a plain mask, and row 0 of the colour table everywhere.
        Put(LeashModelRig.NormalTexturePath, "normal.tex", TexWriter.Flat(TextureSize, 128, 128, 255, 255));
        Put(LeashModelRig.MaskTexturePath, "mask.tex", TexWriter.Flat(TextureSize, 255, 255, 255, 255));
        Put(LeashModelRig.IndexTexturePath, "index.tex", TexWriter.Flat(TextureSize, 0, 0, 0, 255));

        written[hash] = files;
        return files;
    }

    /// Null when none of them can be read: the materials are then written without a base, as plain shader defaults.
    private static MtrlBase? ReadBase()
    {
        foreach (var path in BaseMaterials)
        {
            try
            {
                if (Plugin.DataManager.GetFile(path) is { } file && MtrlBase.TryRead(file.Data) is { } found) return found;
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"[leash-model] couldn't read {path}");
            }
        }
        Plugin.Log.Information("[leash-model] no base material found - the leash uses the shader's defaults.");
        return null;
    }

    private static string Color(Vector3 c) => FormattableString.Invariant($"{c.X:0.###},{c.Y:0.###},{c.Z:0.###}");
}
