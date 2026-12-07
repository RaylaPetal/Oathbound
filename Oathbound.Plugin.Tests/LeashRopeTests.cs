using System;
using System.Numerics;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirements "Slack and taut behavior", "Leash moves like a physical rope" and "Leash appears already at rest".
public class LeashRopeTests
{
    private static readonly Func<Vector3, float> FlatGround = _ => 0f;

    private static readonly Vector3 Neck = new(0f, 1.5f, 0f);
    private static readonly Vector3 Hand = new(1.2f, 1.2f, 0f);

    private static float MaxSpeed(LeashRope rope, Vector3[] before, float dt)
    {
        var points = rope.Points;
        var max = 0f;
        for (var i = 0; i < points.Length; i++)
            max = MathF.Max(max, Vector3.Distance(points[i], before[i]) / dt);
        return max;
    }

    private static float MaxStretch(LeashRope rope)
    {
        var points = rope.Points;
        var link = rope.RestLength / (points.Length - 1);
        var max = 0f;
        for (var i = 1; i < points.Length; i++)
            max = MathF.Max(max, Vector3.Distance(points[i], points[i - 1]) / link - 1f);
        return max;
    }

    [Fact]
    public void Slack_rope_between_fixed_ends_comes_to_rest()
    {
        // The hand swings a yalm sideways over a quarter second, like an Owner turning, then holds still.
        Vector3 HandAt(float t) => Hand + new Vector3(0f, 0f, MathF.Min(t / 0.25f, 1f));
        var rope = new LeashRope();
        const float dt = 1f / 60f;
        rope.Step(Neck, HandAt(0f), 3f, dt, FlatGround, default);
        var before = rope.Points.ToArray();
        for (var t = dt; t <= 3.25f; t += dt)
        {
            before = rope.Points.ToArray();
            rope.Step(Neck, HandAt(t), 3f, dt, FlatGround, default);
        }
        Assert.True(MaxSpeed(rope, before, dt) < 0.01f, $"still moving at {MaxSpeed(rope, before, dt)} yalm/s");
    }

    [Theory]
    [InlineData(1f / 20f)]
    [InlineData(1f / 240f)]
    public void Links_never_stretch_beyond_two_percent(float dt)
    {
        var rope = new LeashRope();
        var hand = Hand;
        for (var t = 0f; t < 4f; t += dt)
        {
            // The hand sweeps round in a circle, to keep the rope moving.
            hand = Neck + new Vector3(MathF.Cos(t * 3f) * 1.5f, -0.3f, MathF.Sin(t * 3f) * 1.5f);
            rope.Step(Neck, hand, 3f, dt, FlatGround, default);
            if (Vector3.Distance(Neck, hand) < rope.RestLength * LeashRope.TautRatio)
                Assert.True(MaxStretch(rope) <= 0.02f, $"stretched {MaxStretch(rope):P1} at t={t}");
        }
    }

    [Fact]
    public void Taut_ends_give_a_straight_line()
    {
        var rope = new LeashRope();
        var far = Neck + new Vector3(5f, 0f, 0f);
        rope.Step(Neck, far, 3f, 1f / 60f, FlatGround, default);
        rope.Step(Neck, far, 3f, 1f / 60f, FlatGround, default);
        foreach (var point in rope.Points)
            Assert.Equal(Neck.Y, point.Y, 3);
    }

    [Fact]
    public void Same_motion_at_different_frame_rates_gives_the_same_path()
    {
        Vector3 HandAt(float t) => Hand + new Vector3(MathF.Min(t, 0.5f) * 2f, 0f, 0f);

        Vector3[] MidpointPath(float dt)
        {
            var rope = new LeashRope();
            var path = new Vector3[30];
            var t = 0f;
            rope.Step(Neck, HandAt(0f), 4f, dt, FlatGround, default);
            for (var sample = 0; sample < path.Length; sample++)
            {
                var until = (sample + 1) * 0.1f;
                while (t + dt <= until + 1e-5f)
                {
                    t += dt;
                    rope.Step(Neck, HandAt(t), 4f, dt, FlatGround, default);
                }
                var points = rope.Points;
                path[sample] = points[points.Length / 2];
            }
            return path;
        }

        var slow = MidpointPath(1f / 30f);
        var fast = MidpointPath(1f / 144f);
        for (var i = 0; i < slow.Length; i++)
            Assert.True(Vector3.Distance(slow[i], fast[i]) <= 0.05f, $"{Vector3.Distance(slow[i], fast[i])} apart at {i * 0.1f + 0.1f}s");
    }

    [Fact]
    public void A_jump_relays_the_rope_at_rest()
    {
        var rope = new LeashRope();
        rope.Step(Neck, Hand, 3f, 1f / 60f, FlatGround, default);
        var offset = new Vector3(5f, 0f, 0f);
        rope.Step(Neck + offset, Hand + offset, 3f, 1f / 60f, FlatGround, default);
        var before = rope.Points.ToArray();
        rope.Step(Neck + offset, Hand + offset, 3f, 1f / 60f, FlatGround, default);
        Assert.True(MaxSpeed(rope, before, 1f / 60f) < 0.05f, $"moving at {MaxSpeed(rope, before, 1f / 60f)} yalm/s after a jump");
    }

    [Fact]
    public void Reel_takes_up_extra_length_and_eases()
    {
        Assert.Equal(2.0f, LeashRope.ReelTarget(15f, 1f), 3);
        var rope = new LeashRope();
        var near = Neck + new Vector3(1f, 0f, 0f);
        var far = Neck + new Vector3(4f, 0f, 0f);
        rope.Step(Neck, near, 15f, 1f / 60f, FlatGround, default);
        Assert.Equal(2.0f, rope.RestLength, 3);
        // Walk back in from far: the rest length eases down, never faster than the reel speed.
        rope.Reset();
        rope.Step(Neck, far, 15f, 1f / 60f, FlatGround, default);
        var previous = rope.RestLength;
        for (var i = 0; i < 120; i++)
        {
            rope.Step(Neck, near, 15f, 1f / 60f, FlatGround, default);
            Assert.True(previous - rope.RestLength <= LeashRope.ReelSpeed / 60f + 1e-4f);
            previous = rope.RestLength;
        }
        Assert.Equal(2.0f, rope.RestLength, 2);
    }

    [Fact]
    public void Points_never_go_below_the_ground()
    {
        Func<Vector3, float> stairs = p => MathF.Floor(MathF.Max(p.X, 0f) * 4f) * 0.25f * 0.5f;
        var rope = new LeashRope();
        var low = new Vector3(0f, 1.4f, 0f);
        var high = new Vector3(2f, 2.4f, 0f);
        for (var i = 0; i < 240; i++)
        {
            rope.Step(low, high, 6f, 1f / 60f, stairs, default);
            foreach (var point in rope.Points[1..^1])
                Assert.True(point.Y >= stairs(point) - 1e-4f, $"point {point} under the ground {stairs(point)}");
        }
    }
}
