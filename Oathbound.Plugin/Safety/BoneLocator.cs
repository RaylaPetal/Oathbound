using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace Oathbound.Plugin.Safety;

/// World-space bone positions for a drawn character (skeleton transform x Havok model-space pose). Only the body
/// skeleton is read. Every pointer walk is null-checked, so a moved layout means no leash, never a guessed point.
public static unsafe class BoneLocator
{
    public const string Neck = "j_kubi";
    public const string RightHand = "j_te_r";
    public const string Head = "j_kao";
    public const string UpperChest = "j_sebo_c";
    public const string Waist = "j_kosi";
    public const string LowerSpine = "j_sebo_a";
    /// IVCS and the skeletons built on it; absent on vanilla skeletons.
    public const string Anus = "iv_koumon";
    public const string LeftBreast = "j_mune_l";
    public const string RightBreast = "j_mune_r";
    /// IVCS's breast physics bones: further into the breast than j_mune and moving with it; absent on vanilla skeletons.
    public const string LeftBreastPhysics = "iv_c_mune_l";
    public const string RightBreastPhysics = "iv_c_mune_r";

    public readonly record struct LegBones(string Hip, string Knee, string Ankle);
    public static readonly LegBones LeftLeg = new("j_asi_a_l", "j_asi_c_l", "j_asi_d_l");
    public static readonly LegBones RightLeg = new("j_asi_a_r", "j_asi_c_r", "j_asi_d_r");

    /// The hand bone's origin sits at the wrist joint.
    public readonly record struct ArmBones(string Forearm, string Hand);
    public static readonly ArmBones LeftArm = new("j_ude_b_l", "j_te_l");
    public static readonly ArmBones RightArm = new("j_ude_b_r", RightHand);

    public const string LeftUpperArm = "j_ude_a_l";
    /// From the waist up to the neck.
    public static readonly string[] Spine = [LowerSpine, "j_sebo_b", UpperChest, Neck];

    /// A finger's two joints: the knuckle, then the joint past it.
    public readonly record struct FingerBones(string Knuckle, string Middle);
    /// Thumb first, then index to little.
    public static readonly FingerBones[] RightFingers =
    [
        new("j_oya_a_r", "j_oya_b_r"), new("j_hito_a_r", "j_hito_b_r"), new("j_naka_a_r", "j_naka_b_r"),
        new("j_kusu_a_r", "j_kusu_b_r"), new("j_ko_a_r", "j_ko_b_r"),
    ];

    /// Keyed by pointer; a reused address could map to another skeleton, so every hit is re-checked by name.
    private static readonly Dictionary<(nint Skeleton, string Bone), int> IndexCache = new();
    private static readonly Dictionary<(nint Skeleton, string Pattern), string?> NameCache = new();

    /// Every bone name in each of the character's partial skeletons, for finding a body mod's extra bones.
    public static List<string> AllBoneNames(ICharacter character)
    {
        var names = new List<string>();
        var native = (Character*)character.Address;
        if (native == null || native->DrawObject == null || native->DrawObject->GetObjectType() != ObjectType.CharacterBase)
            return names;
        var skeleton = ((CharacterBase*)native->DrawObject)->Skeleton;
        if (skeleton == null) return names;
        for (var p = 0; p < skeleton->PartialSkeletonCount; p++)
        {
            var havokPose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if (havokPose == null || havokPose->Skeleton == null) continue;
            var bones = havokPose->Skeleton->Bones;
            for (var i = 0; i < bones.Length; i++)
                names.Add($"{p}:{bones[i].Name.String}");
        }
        return names;
    }

    public static bool TryGetWorld(ICharacter character, string boneName, out Vector3 world)
    {
        world = default;
        return TryGetPose(character, out var pose) && pose.TryGetWorld(boneName, out world);
    }

    /// One walk to the character's pose, so several bones can be read from it. Only valid for the current frame.
    public static bool TryGetPose(ICharacter character, out Pose pose) => TryGetPose((Character*)character.Address, out pose);

    internal static bool TryGetPose(Character* native, out Pose pose)
    {
        pose = default;
        if (native == null || native->DrawObject == null) return false;
        if (native->DrawObject->GetObjectType() != ObjectType.CharacterBase) return false;
        var characterBase = (CharacterBase*)native->DrawObject;
        if (characterBase->GetModelType() != CharacterBase.ModelType.Human) return false;

        var skeleton = characterBase->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount < 1) return false;

        var havokPose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (havokPose == null || havokPose->Skeleton == null) return false;

        pose = new Pose(skeleton, havokPose);
        return true;
    }

    public readonly struct Pose
    {
        private readonly Skeleton* skeleton;
        private readonly hkaPose* pose;

        internal Pose(Skeleton* skeleton, hkaPose* pose)
        {
            this.skeleton = skeleton;
            this.pose = pose;
        }

        internal hkaPose* Havok => pose;
        internal Skeleton* Root => skeleton;

        /// The character's overall size: model-space lengths times this are world lengths.
        public float Scale => skeleton == null ? 1f : skeleton->Transform.Scale.Y;

        /// The first body bone whose name contains `part` and ends with `suffix`: body mods name extra bones differently.
        public string? FindBone(string part, string suffix)
        {
            if (pose == null) return null;
            var key = ((nint)pose->Skeleton, part + "*" + suffix);
            if (NameCache.TryGetValue(key, out var cached)) return cached;
            string? found = null;
            var bones = pose->Skeleton->Bones;
            for (var i = 0; i < bones.Length; i++)
            {
                var name = bones[i].Name.String;
                if (name is not null && name.Contains(part, StringComparison.OrdinalIgnoreCase) && name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    found = name;
                    break;
                }
            }
            NameCache[key] = found;
            return found;
        }

        public bool TryGetWorld(string boneName, out Vector3 world) => TryGetTransform(boneName, out world, out _, out _);

        /// `rotation` is in world space; `scale` is the bone's own model-space scale (body sliders), without the
        /// character's overall size.
        public bool TryGetTransform(string boneName, out Vector3 world, out Quaternion rotation, out Vector3 scale)
        {
            world = default;
            rotation = Quaternion.Identity;
            scale = Vector3.One;
            if (pose == null) return false;
            var bones = pose->Skeleton->Bones;
            var key = ((nint)pose->Skeleton, boneName);
            if (!IndexCache.TryGetValue(key, out var index) || index >= bones.Length || bones[index].Name.String != boneName)
            {
                index = -1;
                for (var i = 0; i < bones.Length; i++)
                {
                    if (bones[i].Name.String == boneName)
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0) return false;
                IndexCache[key] = index;
            }

            var modelSpace = pose->AccessBoneModelSpace(index, hkaPose.PropagateOrNot.DontPropagate);
            if (modelSpace == null) return false;

            // Mixing vector types makes operators ambiguous.
            var transform = skeleton->Transform;
            var position = new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z);
            var skeletonRotation = new Quaternion(transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W);
            var skeletonScale = new Vector3(transform.Scale.X, transform.Scale.Y, transform.Scale.Z);
            var local = new Vector3(modelSpace->Translation.X, modelSpace->Translation.Y, modelSpace->Translation.Z);
            world = position + Vector3.Transform(local * skeletonScale, skeletonRotation);
            var boneRotation = new Quaternion(modelSpace->Rotation.X, modelSpace->Rotation.Y, modelSpace->Rotation.Z, modelSpace->Rotation.W);
            rotation = Quaternion.Normalize(skeletonRotation * boneRotation);
            scale = new Vector3(modelSpace->Scale.X, modelSpace->Scale.Y, modelSpace->Scale.Z);
            return true;
        }
    }

    /// Cleared on territory change so it can't grow across a long session.
    public static void ClearCache()
    {
        IndexCache.Clear();
        NameCache.Clear();
    }
}
