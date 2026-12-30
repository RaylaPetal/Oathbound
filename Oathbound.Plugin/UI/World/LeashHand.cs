using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.UI;

/// Where a leash sits in a closed right hand, in world space. `Out` points out of the little-finger side of the fist,
/// the way a held strap leaves it.
public readonly record struct HandFrame(Vector3 Palm, Vector3 Out, Vector3 Fingers, Vector3 PalmNormal);

/// The fist's shape. Debug builds can change these live to tune them in-game.
public sealed class HandTuning
{
    // Degrees.
    public float KnuckleCurl = 80f;
    public float MiddleCurl = 100f;
    public float ThumbRoll = 40f;
    public float ThumbIn = 20f;
    public float ThumbBend = 45f;
    /// The grip point: how far from the wrist to the knuckles, and how far off the palm, as shares of that length.
    public float GripAlong = 0.8f;
    public float GripOut = 0.25f;
}

/// One skeleton's right hand: its finger joints and, from the skeleton's reference pose, which way the fingers, the
/// palm and the knuckle line point. Everything is worked out from where the bones are, not from how each bone's own
/// axes happen to lie, so it holds for every race and for skeletons a body mod has changed.
public sealed unsafe class HandRig
{
    private const int FingerCount = 5;
    private const long MissingRetryMs = 5000;

    private static readonly Dictionary<nint, (HandRig? Rig, long At)> Cache = new();

    private int boneCount;
    private int hand;
    private readonly int[] joints = new int[FingerCount * 2];
    private BonePose handRef;
    private readonly BonePose[] jointRef = new BonePose[FingerCount * 2];
    /// Reference model space, unit length.
    private Vector3 fingers, across, palm;
    private Vector3 knuckles;
    private float reach;
    /// Bones hanging off a finger joint (a body mod's extra finger bones), with the joint they follow.
    private (int Bone, int Joint)[] followers = [];

    /// Null when the skeleton has no right-hand finger bones we recognise.
    public static HandRig? For(hkaPose* pose)
    {
        if (pose == null || pose->Skeleton == null) return null;
        var skeleton = pose->Skeleton;
        var key = (nint)skeleton;
        var now = Environment.TickCount64;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached))
            {
                // A freed skeleton's address can be reused by another one.
                if (cached.Rig is { } known)
                {
                    if (known.boneCount == skeleton->Bones.Length && skeleton->Bones[known.hand].Name.String == BoneLocator.RightHand)
                        return known;
                }
                else if (now - cached.At < MissingRetryMs) return null;
            }
            var rig = Build(skeleton);
            Cache[key] = (rig, now);
            return rig;
        }
    }

    private static HandRig? Build(hkaSkeleton* skeleton)
    {
        var bones = skeleton->Bones;
        var count = bones.Length;
        if (skeleton->ReferencePose.Length < count || skeleton->ParentIndices.Length < count) return null;
        var rig = new HandRig { boneCount = count, hand = -1 };
        Array.Fill(rig.joints, -1);
        for (var i = 0; i < count; i++)
        {
            var name = bones[i].Name.String;
            if (name == BoneLocator.RightHand) rig.hand = i;
            for (var f = 0; f < FingerCount; f++)
            {
                if (name == BoneLocator.RightFingers[f].Knuckle) rig.joints[f * 2] = i;
                else if (name == BoneLocator.RightFingers[f].Middle) rig.joints[f * 2 + 1] = i;
            }
        }
        if (rig.hand < 0 || Array.IndexOf(rig.joints, -1) >= 0) return null;

        var model = new BonePose[count];
        for (var i = 0; i < count; i++)
        {
            var t = skeleton->ReferencePose[i];
            var local = new BonePose(new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
                new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), t.Scale.X);
            var parent = skeleton->ParentIndices[i];
            model[i] = parent >= 0 && parent < i ? model[parent].Then(local) : local;
        }
        rig.handRef = model[rig.hand];
        for (var j = 0; j < rig.joints.Length; j++) rig.jointRef[j] = model[rig.joints[j]];

        // Index to little: the four fingers that lie side by side.
        var along = Vector3.Zero;
        var centre = Vector3.Zero;
        for (var f = 1; f < FingerCount; f++)
        {
            along += rig.jointRef[f * 2 + 1].Translation - rig.jointRef[f * 2].Translation;
            centre += rig.jointRef[f * 2].Translation / (FingerCount - 1);
        }
        var side = rig.jointRef[1 * 2].Translation - rig.jointRef[4 * 2].Translation;
        if (along.LengthSquared() < 1e-10f) return null;
        along = Vector3.Normalize(along);
        side -= along * Vector3.Dot(side, along);
        if (side.LengthSquared() < 1e-10f) return null;
        rig.fingers = along;
        rig.across = Vector3.Normalize(side);
        // A right hand, fingers ahead and index to the left, has its palm down.
        rig.palm = Vector3.Cross(rig.across, rig.fingers);
        rig.knuckles = centre;
        rig.reach = Vector3.Distance(centre, rig.handRef.Translation);
        if (rig.reach < 1e-4f) return null;

        var follow = new List<(int, int)>();
        for (var i = 0; i < count; i++)
        {
            if (Array.IndexOf(rig.joints, i) >= 0) continue;
            for (int parent = skeleton->ParentIndices[i], depth = 0; parent >= 0 && depth < 8; parent = skeleton->ParentIndices[parent], depth++)
            {
                var joint = Array.IndexOf(rig.joints, parent);
                if (joint < 0) continue;
                follow.Add((i, joint));
                break;
            }
        }
        rig.followers = follow.ToArray();
        return rig;
    }

    /// The grip in world space, from the hand bone as it is posed now.
    public static bool TryFrame(BoneLocator.Pose pose, HandTuning tuning, out HandFrame frame)
    {
        frame = default;
        if (For(pose.Havok) is not { } rig) return false;
        if (!pose.TryGetTransform(BoneLocator.RightHand, out var wrist, out var rotation, out var scale)) return false;
        var toHand = Quaternion.Inverse(rig.handRef.Rotation);
        Vector3 World(Vector3 model) => Vector3.Transform(Vector3.Transform(model, toHand), rotation);
        var grip = Vector3.Lerp(rig.handRef.Translation, rig.knuckles, tuning.GripAlong) + rig.palm * (rig.reach * tuning.GripOut);
        var size = pose.Scale * (rig.handRef.Scale > 1e-4f ? scale.X / rig.handRef.Scale : 1f);
        frame = new HandFrame(wrist + World(grip - rig.handRef.Translation) * size, World(-rig.across), World(rig.fingers), World(rig.palm));
        return float.IsFinite(frame.Palm.X) && float.IsFinite(frame.Palm.Y) && float.IsFinite(frame.Palm.Z);
    }

    /// Moves the fingers toward the fist by `weight`. The fist is fixed relative to the hand bone, so it is the same
    /// in every animation. Call after animation, before drawing; nothing needs putting back, since the game poses the
    /// fingers again next frame.
    public void Apply(hkaPose* pose, float weight, HandTuning tuning)
    {
        if (pose->Skeleton->Bones.Length != boneCount) return;
        weight = Math.Clamp(weight, 0f, 1f);
        if (weight < 0.001f || !Read(pose, hand, out var wrist)) return;
        var fromRef = wrist.Then(handRef.Inverse());
        const float Rad = MathF.PI / 180f;

        Span<BonePose> moved = stackalloc BonePose[joints.Length];
        for (var f = 0; f < FingerCount; f++)
        {
            Quaternion atKnuckle, atMiddle;
            if (f == 0)
            {
                // The thumb swings in beside the index finger, rolls under the palm, then bends across the fingers.
                atKnuckle = Quaternion.CreateFromAxisAngle(fingers, -tuning.ThumbRoll * Rad) *
                    Quaternion.CreateFromAxisAngle(palm, tuning.ThumbIn * Rad);
                atMiddle = Quaternion.CreateFromAxisAngle(palm, tuning.ThumbBend * Rad);
            }
            else
            {
                atKnuckle = Quaternion.CreateFromAxisAngle(across, tuning.KnuckleCurl * Rad);
                atMiddle = Quaternion.CreateFromAxisAngle(across, tuning.MiddleCurl * Rad);
            }
            var knuckleRef = jointRef[f * 2];
            var middleRef = jointRef[f * 2 + 1];
            var curl = About(knuckleRef.Translation, atKnuckle);
            moved[f * 2] = Blend(pose, joints[f * 2], fromRef.Then(curl).Then(knuckleRef), weight);
            moved[f * 2 + 1] = Blend(pose, joints[f * 2 + 1],
                fromRef.Then(curl).Then(About(middleRef.Translation, atMiddle)).Then(middleRef), weight);
        }
        foreach (var (bone, joint) in followers)
            if (Read(pose, bone, out var was)) Write(pose, bone, moved[joint].Then(was));
    }

    /// Sets the bone part of the way to `target` and returns how it moved (new after old's inverse).
    private static BonePose Blend(hkaPose* pose, int bone, BonePose target, float weight)
    {
        if (!Read(pose, bone, out var was)) return BonePose.Identity;
        var now = new BonePose(Vector3.Lerp(was.Translation, target.Translation, weight),
            Quaternion.Normalize(Quaternion.Slerp(was.Rotation, target.Rotation, weight)), was.Scale);
        Write(pose, bone, now);
        return now.Then(was.Inverse());
    }

    /// A turn about a point.
    private static BonePose About(Vector3 point, Quaternion turn) => new(point - Vector3.Transform(point, turn), turn, 1f);

    internal static bool Read(hkaPose* pose, int bone, out BonePose value)
    {
        value = BonePose.Identity;
        var t = pose->AccessBoneModelSpace(bone, hkaPose.PropagateOrNot.DontPropagate);
        if (t == null) return false;
        value = new BonePose(new Vector3(t->Translation.X, t->Translation.Y, t->Translation.Z),
            new Quaternion(t->Rotation.X, t->Rotation.Y, t->Rotation.Z, t->Rotation.W), t->Scale.X);
        return float.IsFinite(value.Translation.X) && value.Scale > 1e-5f;
    }

    /// Translation and rotation only: the bone keeps whatever size it has.
    internal static void Write(hkaPose* pose, int bone, BonePose value)
    {
        var t = pose->AccessBoneModelSpace(bone, hkaPose.PropagateOrNot.DontPropagate);
        if (t == null || !float.IsFinite(value.Translation.X) || !float.IsFinite(value.Rotation.W)) return;
        t->Translation.X = value.Translation.X;
        t->Translation.Y = value.Translation.Y;
        t->Translation.Z = value.Translation.Z;
        t->Rotation.X = value.Rotation.X;
        t->Rotation.Y = value.Rotation.Y;
        t->Rotation.Z = value.Rotation.Z;
        t->Rotation.W = value.Rotation.W;
    }
}
