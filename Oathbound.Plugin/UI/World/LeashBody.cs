using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.UI;

/// How far a body gives to the leash. Debug builds can change these live to tune them in-game.
public sealed class BodyTuning
{
    /// Degrees, on a leash at its full length.
    public float MaxLean = 12f;
    /// How much of the lean the head turns back, so the Sub looks at the Owner and not the floor.
    public float HeadBack = 0.5f;
    /// How far short of the anchor the reaching hand stops, in model units.
    public float ReachStop = 0.06f;
}

/// One skeleton's left arm and spine, with everything that hangs off each bone, so a turned bone takes its fingers,
/// twist bones and physics bones along.
public sealed unsafe class BodyRig
{
    private const long MissingRetryMs = 5000;
    /// Of the lean, from the lowest spine bone up to the neck.
    private static readonly float[] LeanShares = [0.35f, 0.3f, 0.2f, 0.15f];

    private static readonly Dictionary<nint, (BodyRig? Rig, long At)> Cache = new();

    private int boneCount;
    private int checkBone;
    private string checkName = string.Empty;
    private int[]? upperArm, forearm;
    private int wrist = -1;
    private int[][]? spine;
    private int[]? head;

    public bool HasArm => upperArm is not null;
    public bool HasSpine => spine is not null;

    /// Null when the skeleton has neither a left arm nor a spine we recognise.
    public static BodyRig? For(hkaPose* pose)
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
                    if (known.boneCount == skeleton->Bones.Length && skeleton->Bones[known.checkBone].Name.String == known.checkName)
                        return known;
                }
                else if (now - cached.At < MissingRetryMs) return null;
            }
            var rig = Build(skeleton);
            Cache[key] = (rig, now);
            return rig;
        }
    }

    private static BodyRig? Build(hkaSkeleton* skeleton)
    {
        var bones = skeleton->Bones;
        var count = bones.Length;
        if (skeleton->ParentIndices.Length < count) return null;
        var names = new Dictionary<string, int>(count);
        for (var i = 0; i < count; i++)
            if (bones[i].Name.String is { } name) names.TryAdd(name, i);
        int[] Tree(int root)
        {
            var tree = new List<int> { root };
            for (var i = 0; i < count; i++)
            {
                if (i == root) continue;
                for (int parent = skeleton->ParentIndices[i], depth = 0; parent >= 0 && depth < 64; parent = skeleton->ParentIndices[parent], depth++)
                    if (parent == root) { tree.Add(i); break; }
            }
            return tree.ToArray();
        }

        var rig = new BodyRig { boneCount = count, checkBone = -1 };
        if (names.TryGetValue(BoneLocator.LeftUpperArm, out var upper) && names.TryGetValue(BoneLocator.LeftArm.Forearm, out var fore) &&
            names.TryGetValue(BoneLocator.LeftArm.Hand, out var hand))
        {
            rig.upperArm = Tree(upper);
            rig.forearm = Tree(fore);
            rig.wrist = hand;
            (rig.checkBone, rig.checkName) = (upper, BoneLocator.LeftUpperArm);
        }
        var spineBones = new int[BoneLocator.Spine.Length];
        var whole = names.TryGetValue(BoneLocator.Head, out var headBone);
        for (var k = 0; k < spineBones.Length; k++) whole &= names.TryGetValue(BoneLocator.Spine[k], out spineBones[k]);
        if (whole)
        {
            rig.spine = Array.ConvertAll(spineBones, Tree);
            rig.head = Tree(headBone);
            (rig.checkBone, rig.checkName) = (headBone, BoneLocator.Head);
        }
        return rig.checkBone < 0 ? null : rig;
    }

    /// Moves the left wrist `weight` of the way from where the animation has it to `targetWorld`, bending the elbow
    /// the way it is already bent. `root` maps the skeleton's model space to the world. Returns where the wrist ended
    /// up in the world, or null if the arm wasn't moved.
    public Vector3? Reach(hkaPose* pose, BonePose root, Vector3 targetWorld, float weight, BodyTuning tuning)
    {
        if (upperArm is null || forearm is null || pose->Skeleton->Bones.Length != boneCount) return null;
        weight = Math.Clamp(weight, 0f, 1f);
        if (weight < 0.001f) return null;
        if (!HandRig.Read(pose, upperArm[0], out var shoulderBone) || !HandRig.Read(pose, forearm[0], out var elbowBone) ||
            !HandRig.Read(pose, wrist, out var wristBone)) return null;
        Vector3 shoulder = shoulderBone.Translation, elbow = elbowBone.Translation, wristAt = wristBone.Translation;
        var upperLength = Vector3.Distance(shoulder, elbow);
        var foreLength = Vector3.Distance(elbow, wristAt);
        if (upperLength < 1e-4f || foreLength < 1e-4f) return null;

        var target = root.Inverse().Apply(targetWorld);
        var back = shoulder - target;
        if (back.LengthSquared() > 1e-8f) target += Vector3.Normalize(back) * tuning.ReachStop;
        var goal = Vector3.Lerp(wristAt, target, weight) - shoulder;
        if (!float.IsFinite(goal.X) || goal.LengthSquared() < 1e-8f) return null;
        var distance = Math.Clamp(goal.Length(), MathF.Abs(upperLength - foreLength) + 0.01f, (upperLength + foreLength) * 0.985f);
        var along = Vector3.Normalize(goal);

        var pole = elbow - shoulder;
        pole -= along * Vector3.Dot(pole, along);
        if (pole.LengthSquared() < 1e-8f) pole = -Vector3.UnitY - along * Vector3.Dot(-Vector3.UnitY, along);
        if (pole.LengthSquared() < 1e-8f) return null;
        pole = Vector3.Normalize(pole);

        var reach = (upperLength * upperLength - foreLength * foreLength + distance * distance) / (2f * distance);
        var rise = MathF.Sqrt(MathF.Max(upperLength * upperLength - reach * reach, 0f));
        var newElbow = shoulder + along * reach + pole * rise;
        var newWrist = shoulder + along * distance;

        var swing = FromTo(elbow - shoulder, newElbow - shoulder);
        Turn(pose, upperArm, shoulder, swing);
        var carried = shoulder + Vector3.Transform(wristAt - shoulder, swing);
        Turn(pose, forearm, newElbow, FromTo(carried - newElbow, newWrist - newElbow));
        return root.Apply(newWrist);
    }

    /// Leans the back and neck toward `towardWorld` by `degrees` in all, the head turned part of the way back up.
    public void Lean(hkaPose* pose, BonePose root, Vector3 towardWorld, float degrees, BodyTuning tuning)
    {
        if (spine is null || head is null || pose->Skeleton->Bones.Length != boneCount) return;
        if (!(degrees > 0.01f) || degrees > 45f) return;
        var toward = Vector3.Transform(towardWorld, Quaternion.Inverse(root.Rotation));
        toward.Y = 0f;
        if (!float.IsFinite(toward.X) || toward.LengthSquared() < 1e-8f) return;
        // Turning about this takes "up" toward the Owner.
        var axis = Vector3.Cross(Vector3.UnitY, Vector3.Normalize(toward));
        var radians = degrees * MathF.PI / 180f;
        for (var k = 0; k < spine.Length; k++)
            if (HandRig.Read(pose, spine[k][0], out var bone))
                Turn(pose, spine[k], bone.Translation, Quaternion.CreateFromAxisAngle(axis, radians * LeanShares[k]));
        if (HandRig.Read(pose, head[0], out var headBone))
            Turn(pose, head, headBone.Translation, Quaternion.CreateFromAxisAngle(axis, -radians * Math.Clamp(tuning.HeadBack, 0f, 1f)));
    }

    /// Turns a bone and everything hanging off it about a point.
    private static void Turn(hkaPose* pose, int[] tree, Vector3 pivot, Quaternion turn)
    {
        var move = new BonePose(pivot - Vector3.Transform(pivot, turn), turn, 1f);
        foreach (var bone in tree)
            if (HandRig.Read(pose, bone, out var was)) HandRig.Write(pose, bone, move.Then(was));
    }

    private static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.99999f) return Quaternion.Identity;
        var axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-10f)
            axis = Vector3.Cross(from, MathF.Abs(from.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }
}
