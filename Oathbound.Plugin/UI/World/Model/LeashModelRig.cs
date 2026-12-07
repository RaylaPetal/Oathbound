using System;

namespace Oathbound.Plugin.UI;

/// The minion whose skeleton carries the 3D leash, and how the leash's bones are laid along the rope.
public static class LeashModelRig
{
    /// Zazel: its skeleton has 36 bones, the most of any minion.
    public const int ModelCharaId = 2989;
    public const string ModelPath = "chara/monster/m8353/obj/body/b0001/model/m8353b0001.mdl";
    public const string MetalMaterialName = "/mt_m8353b0001_a.mtrl";
    public const string HandleMaterialName = "/mt_m8353b0001_b.mtrl";
    public const string MetalMaterialPath = "chara/monster/m8353/obj/body/b0001/material/v0001/mt_m8353b0001_a.mtrl";
    public const string HandleMaterialPath = "chara/monster/m8353/obj/body/b0001/material/v0001/mt_m8353b0001_b.mtrl";
    public const string NormalTexturePath = "chara/monster/m8353/obj/body/b0001/texture/oathbound_leash_n.tex";
    public const string MaskTexturePath = "chara/monster/m8353/obj/body/b0001/texture/oathbound_leash_m.tex";
    public const string IndexTexturePath = "chara/monster/m8353/obj/body/b0001/texture/oathbound_leash_id.tex";

    /// In skeleton order. n_root and n_hara are left alone.
    public static readonly string[] RopeBones =
    [
        "j_asi_a_l", "j_asi_a_r", "j_bskt_a", "j_fskt_a_l", "j_fskt_a_r", "j_sebo_a", "j_skt_a", "j_asi_b_l",
        "j_asi_b_r", "j_bskt_c", "j_fskt_c_l", "j_fskt_c_r", "j_sebo", "j_asi_c_l", "j_asi_c_r", "j_kubi",
        "j_sako_l", "j_sako_r", "j_head", "j_ude_a_l", "j_ude_a_r", "j_bhir_b", "j_fhir_c_r", "j_fhir_d_l",
        "j_ude_b_l", "j_ude_b_r", "j_bhir_d", "j_slv_a_l", "j_slv_a_r", "j_te_l", "j_te_r", "j_buki",
    ];

    public const string HandleBone = "j_yubi_l";
    public static int HandleIndex => RopeBones.Length;

    /// The model's bone list: the rope bones, then the handle.
    public static readonly string[] AllBones = [.. RopeBones, HandleBone];

    /// The longest leash the model covers.
    public const float MaxLength = 15f;

    /// Half the size of the model's bounding box, so the game never culls it by size.
    public const float Extent = 25f;

    private const float FirstSpacing = 0.15f;
    private const float Growth = 1.07f;

    /// Where each rope bone sits along the rope from the Sub's end, in yalms: close together near the neck, where short
    /// leashes hang, further apart toward the far end, scaled so the last is at `MaxLength`.
    public static readonly float[] BoneZ = BuildBoneZ();

    private static float[] BuildBoneZ()
    {
        var z = new float[RopeBones.Length];
        for (var j = 0; j < z.Length; j++)
            z[j] = FirstSpacing * (MathF.Pow(Growth, j) - 1f) / (Growth - 1f);
        var scale = MaxLength / z[^1];
        for (var j = 0; j < z.Length; j++) z[j] *= scale;
        return z;
    }

    /// The two rope bones around `z` and the first one's weight.
    public static (int Bone, float Weight) Skin(float z)
    {
        if (z <= 0f) return (0, 1f);
        for (var j = 0; j + 1 < BoneZ.Length; j++)
        {
            if (z > BoneZ[j + 1]) continue;
            var t = (z - BoneZ[j]) / (BoneZ[j + 1] - BoneZ[j]);
            return (j, 1f - t);
        }
        return (BoneZ.Length - 2, 0f);
    }
}
