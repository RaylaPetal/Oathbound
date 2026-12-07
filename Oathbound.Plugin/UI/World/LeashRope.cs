using System;
using System.Numerics;

namespace Oathbound.Plugin.UI;

/// A Verlet rope between two pinned ends: gravity, the ground, body capsules and its own length. Points run from the
/// start (the Sub's end) to the end (the Owner's end or a post).
public sealed class LeashRope
{
    /// A tapered capsule: radius goes from RadiusA at A to RadiusB at B. A sphere when A == B.
    public readonly record struct Capsule(Vector3 A, Vector3 B, float RadiusA, float RadiusB);

    public const float PointSpacing = 0.15f;
    public const int MinPoints = 16;
    public const int MaxPoints = 48;
    public const float MaxFrameDt = 1f / 20f;
    public const float MaxSubstepDt = 1f / 60f;
    /// Velocity kept per 1/60 s.
    public const float Damping = 0.95f;
    public const float Gravity = 9.8f;
    public const int Rounds = 16;
    /// The last rounds skip bodies, so the length wins and the rope never parts from an end.
    public const int RoundsWithoutBodies = 4;
    public const float JumpDistance = 3f;
    public const float ReelSpeed = 3f;
    public const float ReelSlack = 1.2f;
    public const float ReelExtra = 0.8f;
    public const float TautRatio = 0.999f;
    private const int SettleSubsteps = 120;
    private const float SettleDamping = 0.8f;

    private Vector3[] at = new Vector3[MaxPoints];
    private Vector3[] was = new Vector3[MaxPoints];
    private Vector3[] scratchAt = new Vector3[MaxPoints];
    private Vector3[] scratchWas = new Vector3[MaxPoints];
    private readonly float[] arc = new float[MaxPoints];
    private int count;
    private float lastSubstepDt = MaxSubstepDt;
    private Vector3 lastStart, lastEnd;

    /// Kept above the ground by this much, the rope's own thickness.
    public float Radius { get; set; } = 0.02f;
    /// Extra room kept from body capsules.
    public float BodyMargin { get; set; } = 0.02f;
    /// Points from the start (the start itself included) that bodies don't push, so the rope can leave a fitting.
    public int FreePoints { get; set; } = 1;

    public bool Started { get; private set; }
    public float RestLength { get; private set; }
    public ReadOnlySpan<Vector3> Points => at.AsSpan(0, count);

    /// The next step lays the rope out at rest instead of simulating it.
    public void Reset() => Started = false;

    /// How much rope hangs: the rest is taken up in the Owner's hand.
    public static float ReelTarget(float maxLength, float span) =>
        MathF.Min(maxLength, span * ReelSlack + ReelExtra);

    public static int PointCountFor(float rest) =>
        Math.Clamp((int)MathF.Round(rest / PointSpacing), MinPoints, MaxPoints);

    public void Step(Vector3 start, Vector3 end, float maxLength, float dt, Func<Vector3, float> ground,
        ReadOnlySpan<Capsule> capsules)
    {
        maxLength = MathF.Max(maxLength, 0.05f);
        dt = Math.Clamp(dt, 0f, MaxFrameDt);
        var span = Vector3.Distance(start, end);
        var jumped = Started && (Vector3.Distance(start, lastStart) > JumpDistance || Vector3.Distance(end, lastEnd) > JumpDistance);
        lastStart = start;
        lastEnd = end;

        var target = ReelTarget(maxLength, span);
        if (!Started || jumped)
        {
            RestLength = target;
            Resize(PointCountFor(RestLength), resample: false);
            Settle(start, end, ground, capsules);
            Started = true;
            return;
        }

        RestLength += Math.Clamp(target - RestLength, -ReelSpeed * dt, ReelSpeed * dt);
        // Paying out never lags behind the distance: the rope would have to stretch.
        RestLength = MathF.Max(RestLength, MathF.Min(span, maxLength));
        var wanted = PointCountFor(RestLength);
        // A step of one point at a time would resample every frame while reeling.
        if (wanted != count && (Math.Abs(wanted - count) >= 2 || wanted is MinPoints or MaxPoints))
            Resize(wanted, resample: true);

        if (span >= RestLength * TautRatio)
        {
            Straight(start, end);
            return;
        }
        if (dt <= 0f)
        {
            Pin(start, end);
            return;
        }

        var substeps = Math.Max(1, (int)MathF.Ceiling(dt / MaxSubstepDt - 1e-4f));
        var h = dt / substeps;
        var keep = MathF.Pow(Damping, h * 60f);
        for (var s = 0; s < substeps; s++)
        {
            Integrate(h, keep);
            Pin(start, end);
            Constrain(ground, capsules);
        }
    }

    private void Integrate(float h, float keep)
    {
        // Time-corrected: the remembered motion was over the previous step's length.
        var scale = keep * (h / lastSubstepDt);
        lastSubstepDt = h;
        var fall = new Vector3(0f, -Gravity * h * h, 0f);
        for (var i = 1; i < count - 1; i++)
        {
            var moved = (at[i] - was[i]) * scale;
            was[i] = at[i];
            at[i] += moved + fall;
        }
    }

    private void Pin(Vector3 start, Vector3 end)
    {
        at[0] = was[0] = start;
        at[count - 1] = was[count - 1] = end;
    }

    private void Constrain(Func<Vector3, float> ground, ReadOnlySpan<Capsule> capsules)
    {
        var link = RestLength / (count - 1);
        var last = count - 1;
        var fallback = at[last] - at[0];
        fallback.Y = 0f;
        fallback = fallback.LengthSquared() > 1e-6f ? Vector3.Normalize(fallback) : Vector3.UnitX;
        for (var round = 0; round < Rounds; round++)
        {
            for (var i = 0; i < last; i++)
            {
                var d = at[i + 1] - at[i];
                var length = d.Length();
                if (length < 1e-6f) continue;
                var fix = d * ((length - link) / length);
                var pinnedA = i == 0;
                var pinnedB = i + 1 == last;
                if (pinnedA && pinnedB) continue;
                if (pinnedA) at[i + 1] -= fix;
                else if (pinnedB) at[i] += fix;
                else
                {
                    at[i] += fix * 0.5f;
                    at[i + 1] -= fix * 0.5f;
                }
            }
            var bodies = round < Rounds - RoundsWithoutBodies;
            for (var i = 1; i < last; i++)
            {
                if (bodies && i >= FreePoints)
                    foreach (var capsule in capsules)
                        at[i] = PushOut(at[i], capsule, BodyMargin, fallback);
                var floor = ground(at[i]) + Radius;
                if (at[i].Y < floor) at[i].Y = floor;
            }
        }
    }

    private void Straight(Vector3 start, Vector3 end)
    {
        var last = count - 1;
        for (var i = 0; i <= last; i++)
            at[i] = was[i] = Vector3.Lerp(start, end, i / (float)last);
    }

    /// Hung as a parabola, then simulated with heavy damping until still, so it appears at rest.
    private void Settle(Vector3 start, Vector3 end, Func<Vector3, float> ground, ReadOnlySpan<Capsule> capsules)
    {
        var span = Vector3.Distance(start, end);
        if (span >= RestLength * TautRatio)
        {
            Straight(start, end);
            return;
        }
        var sag = 0.5f * MathF.Sqrt(MathF.Max(RestLength * RestLength - span * span, 0f));
        var last = count - 1;
        for (var i = 0; i <= last; i++)
        {
            var t = i / (float)last;
            var p = Vector3.Lerp(start, end, t) - Vector3.UnitY * (sag * 4f * t * (1f - t));
            p.Y = MathF.Max(p.Y, ground(p) + Radius);
            at[i] = was[i] = p;
        }
        lastSubstepDt = MaxSubstepDt;
        for (var s = 0; s < SettleSubsteps; s++)
        {
            Integrate(MaxSubstepDt, SettleDamping);
            Pin(start, end);
            Constrain(ground, capsules);
        }
        Array.Copy(at, was, count);
    }

    private void Resize(int points, bool resample)
    {
        if (!resample || count < 2)
        {
            count = points;
            return;
        }
        arc[0] = 0f;
        for (var i = 1; i < count; i++)
            arc[i] = arc[i - 1] + Vector3.Distance(at[i], at[i - 1]);
        var total = arc[count - 1];
        var k = 0;
        for (var j = 0; j < points; j++)
        {
            var s = total * j / (points - 1);
            while (k < count - 2 && arc[k + 1] < s) k++;
            var length = arc[k + 1] - arc[k];
            var f = length > 1e-6f ? Math.Clamp((s - arc[k]) / length, 0f, 1f) : 0f;
            scratchAt[j] = Vector3.Lerp(at[k], at[k + 1], f);
            scratchWas[j] = Vector3.Lerp(was[k], was[k + 1], f);
        }
        (at, scratchAt) = (scratchAt, at);
        (was, scratchWas) = (scratchWas, was);
        count = points;
    }

    public static Vector3 PushOut(Vector3 point, Capsule capsule, float margin, Vector3 fallback)
    {
        var axis = capsule.B - capsule.A;
        var lengthSquared = axis.LengthSquared();
        var t = lengthSquared > 1e-8f ? Math.Clamp(Vector3.Dot(point - capsule.A, axis) / lengthSquared, 0f, 1f) : 0f;
        var closest = capsule.A + axis * t;
        var radius = float.Lerp(capsule.RadiusA, capsule.RadiusB, t) + margin;
        var offset = point - closest;
        var distanceSquared = offset.LengthSquared();
        if (distanceSquared >= radius * radius) return point;
        var direction = distanceSquared > 1e-8f ? offset / MathF.Sqrt(distanceSquared) : fallback;
        return closest + direction * radius;
    }
}
