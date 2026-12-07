using System;
using System.Numerics;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "3D leash follows the rope and the look": the posed bones lay the mesh along the rope.
public class LeashModelPoseTests
{
    private static readonly int RopeBones = LeashModelRig.RopeBones.Length;

    private static Vector3[] Straight(Vector3 from, Vector3 direction, float length, int count)
    {
        var points = new Vector3[count];
        for (var i = 0; i < count; i++) points[i] = from + direction * (length * i / (count - 1));
        return points;
    }

    private static BonePose[] Pose(Vector3[] points, Vector3 hand)
    {
        var bones = new BonePose[RopeBones + 1];
        LeashModelPose.Desired(points, hand, bones);
        return bones;
    }

    [Fact]
    public void A_straight_rope_lays_the_mesh_along_it()
    {
        var start = new Vector3(1f, 2f, 3f);
        var points = Straight(start, Vector3.UnitX, 3f, 31);
        var bones = Pose(points, points[^1] + Vector3.UnitY * 0.17f);
        for (var j = 0; j < RopeBones && LeashModelRig.BoneZ[j] <= 3f; j++)
        {
            var z = LeashModelRig.BoneZ[j];
            Assert.True(Vector3.Distance(start + Vector3.UnitX * z, bones[j].Apply(new Vector3(0f, 0f, z))) < 1e-3f);
            // Off the centreline stays off it by the same amount.
            var off = bones[j].Apply(new Vector3(0.02f, 0f, z));
            Assert.Equal(0.02f, Vector3.Distance(off, start + Vector3.UnitX * z), 3);
        }
    }

    [Fact]
    public void A_bent_rope_keeps_each_bone_at_its_distance_along_it()
    {
        // A quarter circle of radius 2: arc length π.
        var points = new Vector3[60];
        for (var i = 0; i < points.Length; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.PI / 2f * i / (points.Length - 1));
            points[i] = new Vector3(2f * sin, 2f * (1f - cos), 0f);
        }
        var bones = Pose(points, points[^1]);
        for (var j = 0; j < RopeBones && LeashModelRig.BoneZ[j] <= MathF.PI - 0.01f; j++)
        {
            var z = LeashModelRig.BoneZ[j];
            var at = bones[j].Apply(new Vector3(0f, 0f, z));
            Assert.Equal(2f, Vector3.Distance(at, new Vector3(0f, 2f, 0f)), 2);
            var angle = MathF.Atan2(at.X, 2f - at.Y);
            Assert.Equal(z / 2f, angle, 2);
        }
    }

    [Fact]
    public void Mesh_past_the_rope_is_gathered_into_the_hand()
    {
        var points = Straight(Vector3.Zero, Vector3.UnitZ, 2f, 21);
        var grip = points[^1];
        var bones = Pose(points, grip + Vector3.UnitY * 0.17f);
        var past = Array.FindIndex(LeashModelRig.BoneZ, z => z > 2f);
        Assert.True(past > 0);
        Assert.Equal(1f, bones[past].Scale);
        Assert.True(Vector3.Distance(grip, bones[past].Apply(new Vector3(0f, 0f, 2f))) < 1e-3f);
        for (var j = past + 1; j < RopeBones; j++)
        {
            Assert.Equal(LeashModelPose.CollapsedScale, bones[j].Scale);
            Assert.True(Vector3.Distance(grip, bones[j].Apply(new Vector3(0f, 0f, LeashModelRig.BoneZ[j]))) < 1e-3f);
        }
    }

    [Fact]
    public void Handle_hangs_from_the_hand_to_the_grip()
    {
        var hand = new Vector3(0f, 1.5f, 0f);
        var grip = hand - new Vector3(0f, LeashMeshBuilder.HandleHeight, 0f);
        var handle = LeashModelPose.Handle(hand, grip, Vector3.UnitX);
        Assert.True(Vector3.Distance(hand, handle.Apply(Vector3.Zero)) < 1e-4f);
        Assert.True(Vector3.Distance(grip, handle.Apply(new Vector3(0f, -LeashMeshBuilder.HandleHeight, 0f))) < 1e-4f);
        // The loop's plane holds the pull.
        Assert.True(MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, handle.Rotation), Vector3.UnitX)) > 0.99f);
    }

    [Fact]
    public void A_rope_held_straight_in_the_hand_has_no_handle()
    {
        var hand = new Vector3(0f, 1.5f, 0f);
        Assert.Equal(LeashModelPose.CollapsedScale, LeashModelPose.Handle(hand, hand, Vector3.UnitX).Scale);
    }

    [Fact]
    public void Composing_and_inverting_poses_match_applying_them_in_turn()
    {
        var a = new BonePose(new Vector3(1f, 2f, 3f), Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f), 1.3f);
        var b = new BonePose(new Vector3(-2f, 0.5f, 1f), Quaternion.CreateFromYawPitchRoll(-1f, 0.4f, 2f), 0.7f);
        var p = new Vector3(0.4f, -0.3f, 2f);
        Assert.True(Vector3.Distance(a.Apply(b.Apply(p)), a.Then(b).Apply(p)) < 1e-4f);
        Assert.True(Vector3.Distance(p, a.Then(a.Inverse()).Apply(p)) < 1e-4f);
        Assert.True(Vector3.Distance(p, a.Inverse().Apply(a.Apply(p))) < 1e-4f);
    }

    [Fact]
    public void Frames_along_a_straight_rope_never_twist()
    {
        var points = Straight(Vector3.Zero, Vector3.Normalize(new Vector3(1f, -0.5f, 0.3f)), 4f, 20);
        var frames = new Quaternion[points.Length];
        LeashModelPose.Frames(points, frames);
        foreach (var frame in frames)
            Assert.True(MathF.Abs(Quaternion.Dot(frames[0], frame)) > 0.9999f);
    }
}
