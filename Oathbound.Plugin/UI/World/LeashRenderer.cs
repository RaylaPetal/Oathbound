using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.UI;

/// The neck-to-hand leash line, drawn through WorldStrokeRenderer. Never touches the leash itself.
/// Draws out from the hand when a leash starts and withdraws into it when one ends; only real on/off animates.
public sealed class LeashRenderer : IDisposable
{
    /// Keeps a close pair's slack from dipping into the ground.
    private const float MinClearance = 0.5f;
    private const int Segments = 16;
    private const float AnimationMs = 1750f;
    /// A longer pause between draws (cutscene, hidden UI, loading) finishes in-flight animations instead of replaying them.
    private const long GapSnapMs = 500;
    private const float MinVisibleExtent = 0.01f;

    // Body volumes as fractions of torso length (neck to waist), so they fit every race and height.
    private const float NeckRadius = 0.11f;
    private const float ChestRadius = 0.32f;
    private const float WaistRadius = 0.34f;
    private const float HeadRadius = 0.24f;
    private const float HipRadius = 0.20f;
    private const float KneeRadius = 0.14f;
    private const float AnkleRadius = 0.10f;
    /// Clear of the skin rather than touching it, since the line has width on screen.
    private const float BodyMargin = 0.02f;
    private const int ClearancePasses = 3;
    /// Keeps a bent-around point from ending up under the floor.
    private const float MinPointClearance = 0.05f;

    // Chain style, in yalms. Neighbouring links overlap like real ones.
    private const float LinkLength = 0.075f;
    private const float LinkWidth = 0.042f;
    private const float LinkPitch = 0.056f;
    private const int MaxLinks = 96;
    private const int LinkPoints = 10;
    private const float HandleHeight = 0.17f;
    private const float HandleWidth = 0.09f;
    private const int HandlePoints = 14;
    /// Below this many pixels per link the chain is drawn as a line; it comes back above the higher mark.
    private const float FarLinkPixels = 5f;
    private const float NearLinkPixels = 7f;

    // Fittings, as fractions of torso length.
    private const float NipplePush = 0.06f;
    private const float ClampSize = 0.035f;
    private const float NippleRingDrop = 0.14f;
    private const float NippleRingRadius = 0.04f;
    private const float PlugDrop = 0.30f;
    private const float PlugBaseWidth = 0.09f;
    private const float PlugBaseHeight = 0.065f;
    private const float PlugRingRadius = 0.035f;
    private const int FittingPoints = 10;
    private const int ShortChainSegments = 8;
    /// Curve points next to a body fitting are left inside its volume so the leash can leave it.
    private const int FittingFreePoints = 3;

    /// A tapered capsule: radius goes from RadiusA at A to RadiusB at B. A sphere when A == B.
    private readonly record struct Capsule(Vector3 A, Vector3 B, float RadiusA, float RadiusB);

    /// A Sub tied to a hitching post: their rope runs to the post instead of the Owner's hand.
    public readonly record struct PostLine(Guid PairingId, ICharacter? Sub, Vector3 Top, float Radius);

    /// Set by the plugin; read every frame.
    public Func<IEnumerable<PostLine>>? Posts { get; set; }

    private readonly List<PostLine> posts = new();
    private readonly HashSet<Guid> tiedPairings = new();

    private sealed class Entry
    {
        /// Linear 0..1; eased when drawn.
        public float Progress;
        public bool Active;
        public ulong SubId;
        public ulong OwnerId;
        public float Length;
        public ICharacter? Sub;
        public ICharacter? Owner;
        /// Level of detail, per leash so two leashes don't share it.
        public bool Far;
        /// Changing it never touches Progress, so a new type doesn't replay the draw-out.
        public LeashLook Look = LeashLook.Default;
    }

    /// Where the leash leaves the Sub, and how much of the curve near it skips body clearance.
    private readonly record struct Anchor(Vector3 Point, int FreePoints);

    private readonly record struct Link(Vector3 Center, Vector3 Tangent, Vector3 Side);
    private readonly List<Link> links = new();
    private readonly Vector3[] linkPoints = new Vector3[LinkPoints];
    private readonly Vector3[] handlePoints = new Vector3[HandlePoints];
    private readonly Vector3[] fittingPoints = new Vector3[FittingPoints];
    private readonly Vector3[] ringPoints = new Vector3[RestraintRenderer.RingPoints];
    private readonly Vector3[] shortChain = new Vector3[ShortChainSegments + 1];
    private readonly Vector3[] wristChain = new Vector3[RestraintRenderer.ChainSegments + 1];
    private readonly HashSet<(ulong, LeashType)> warnedFittings = new();
    private readonly HashSet<ulong> cuffedSubs = new();
    private uint rimColor;
    private uint coreColor;
    private uint handleRim;
    private uint handleCore;

#if DEBUG
    /// Debug builds only: leashes this object to the local player for drawing alone. Nothing moves, nothing is sent.
    public ulong? DebugTarget { get; set; }
    public LeashLook DebugLook { get; set; } = LeashLook.Default;
    private static readonly Guid DebugPairingId = new("0b5e55ed-0000-4000-8000-00000000d1a6");
#endif

    private readonly PluginConfig config;
    private uint lineColor;
    private readonly StatusIndicatorState state;
    private readonly FollowCommand follow;
    private readonly WorldStrokeRenderer strokes;
    private readonly HashSet<(ulong, ulong)> warnedPairs = new();
    private readonly Vector3[] samples = new Vector3[Segments + 1];
    private readonly Vector3[] visible = new Vector3[Segments + 1];
    private readonly Vector3[] smoothed = new Vector3[Segments + 1];
    /// Head, neck-to-chest, chest-to-waist and a thigh and shin per leg, for each of the two characters.
    private readonly Capsule[] capsules = new Capsule[14];
    private int capsuleCount;
    private readonly Dictionary<Guid, Entry> entries = new();
    private readonly HashSet<Guid> seen = new();
    private readonly HashSet<Guid> instantEnds = new();
    private readonly List<Guid> finished = new();
    private long lastUpdateAt;

    public LeashRenderer(PluginConfig config, StatusIndicatorState state, FollowCommand follow, WorldStrokeRenderer strokes)
    {
        this.config = config;
        this.state = state;
        this.follow = follow;
        this.strokes = strokes;
        follow.LeashEnded += OnLeashEnded;
    }

    /// Panic is the safeword: its line goes at once rather than withdrawing.
    private void OnLeashEnded(Guid pairingId, LeashEnd reason)
    {
        if (reason == LeashEnd.Panic)
            instantEnds.Add(pairingId);
    }

    public void Draw()
    {
        try
        {
            // No local player while loading, so no leash would read as on; treat it as a gap instead.
            if (Plugin.ObjectTable.LocalPlayer is null) return;
            Update();
            posts.Clear();
            tiedPairings.Clear();
            if (Posts?.Invoke() is { } tied)
                foreach (var line in tied)
                {
                    posts.Add(line);
                    tiedPairings.Add(line.PairingId);
                }
            if (!config.ShowLeashLine || (entries.Count == 0 && posts.Count == 0)) return;
            cuffedSubs.Clear();
            if (config.ShowDrawnRestraints)
                foreach (var (cuffed, cuffs) in state.ActiveCuffs())
                    if (cuffs.HasFlag(CuffSet.Wrists))
                        cuffedSubs.Add(cuffed.GameObjectId);
            foreach (var (id, entry) in entries)
            {
                // Tracked as usual while tied, so untying shows the line again without a draw-out.
                if (entry.Sub is not null && entry.Owner is not null && !tiedPairings.Contains(id))
                {
                    SetColors(entry.Look);
                    DrawPair(entry, entry.Sub, entry.Owner, entry.Length, Ease(entry.Progress));
                }
            }
            SetColors(LeashLook.Default);
            foreach (var line in posts)
                if (line.Sub is not null)
                    DrawToPost(line.Sub, line.Top, line.Radius);
        }
        catch (Exception ex)
        {
            // A game-structure surprise must never take down the draw loop.
            Plugin.Log.Warning(ex, "Leash line drawing failed this frame.");
        }
    }

    /// Metal for links, rings and clamps, the handle colour for the grip; brightness and opacity are the viewer's own.
    private void SetColors(LeashLook look)
    {
        var metal = look.MetalColor;
        var grip = look.HandleColor;
        lineColor = WorldStrokeRenderer.Color(metal, config.LeashBrightness, config.LeashOpacity);
        rimColor = WorldStrokeRenderer.Color(metal * 0.45f, config.LeashBrightness, config.LeashOpacity);
        coreColor = WorldStrokeRenderer.Color(Vector3.Lerp(metal, Vector3.One, 0.35f), config.LeashBrightness, config.LeashOpacity);
        handleRim = WorldStrokeRenderer.Color(grip * 0.45f, config.LeashBrightness, config.LeashOpacity);
        handleCore = WorldStrokeRenderer.Color(Vector3.Lerp(grip, Vector3.One, 0.2f), config.LeashBrightness, config.LeashOpacity);
    }

    /// Tracked even while the line is turned off, so turning it back on doesn't replay a draw-out.
    private void Update()
    {
        var now = Environment.TickCount64;
        var elapsed = lastUpdateAt == 0 ? 0 : now - lastUpdateAt;
        lastUpdateAt = now;
        var step = elapsed / AnimationMs;
        if (elapsed > GapSnapMs)
        {
            step = 0f;
            finished.Clear();
            foreach (var (id, entry) in entries)
            {
                if (entry.Active) entry.Progress = 1f;
                else finished.Add(id);
            }
            foreach (var id in finished) entries.Remove(id);
        }

        seen.Clear();
        foreach (var (id, sub, owner, length, look) in state.ActiveLeashes())
        {
            seen.Add(id);
            if (!entries.TryGetValue(id, out var entry))
                entries[id] = entry = new Entry();
            entry.Active = true;
            entry.Length = length;
            entry.Look = look;
            entry.Sub = sub;
            entry.Owner = owner;
            if (sub is null || owner is null)
            {
                // Hidden but still leashed: comes back fully drawn, and ends without a withdraw if it ends now.
                entry.Progress = 1f;
                entry.SubId = entry.OwnerId = 0;
                continue;
            }
            entry.SubId = sub.GameObjectId;
            entry.OwnerId = owner.GameObjectId;
        }
#if DEBUG
        if (DebugTarget is { } debugId && Plugin.ObjectTable.SearchById(debugId) is ICharacter debugSub && Plugin.ObjectTable.LocalPlayer is { } me)
        {
            seen.Add(DebugPairingId);
            if (!entries.TryGetValue(DebugPairingId, out var debugEntry))
                entries[DebugPairingId] = debugEntry = new Entry();
            debugEntry.Active = true;
            debugEntry.Length = LengthOption.DefaultYalms;
            debugEntry.Look = DebugLook;
            debugEntry.Sub = debugSub;
            debugEntry.Owner = me;
            debugEntry.SubId = debugSub.GameObjectId;
            debugEntry.OwnerId = me.GameObjectId;
        }
#endif

        finished.Clear();
        foreach (var (id, entry) in entries)
        {
            if (!seen.Contains(id))
            {
                if (instantEnds.Contains(id) || entry.SubId == 0 || entry.OwnerId == 0)
                {
                    finished.Add(id);
                    continue;
                }
                entry.Active = false;
                entry.Sub = Plugin.ObjectTable.SearchById(entry.SubId) as ICharacter;
                entry.Owner = Plugin.ObjectTable.SearchById(entry.OwnerId) as ICharacter;
                if (entry.Sub is null || entry.Owner is null)
                {
                    finished.Add(id);
                    continue;
                }
            }
            entry.Progress = Math.Clamp(entry.Progress + (entry.Active ? step : -step), 0f, 1f);
            if (!entry.Active && entry.Progress <= 0f)
                finished.Add(id);
        }
        foreach (var id in finished) entries.Remove(id);
        instantEnds.Clear();
    }

    /// Ease-out cubic: the line slows as it reaches the collar.
    private static float Ease(float p) => 1f - MathF.Pow(1f - p, 3f);

    private void DrawPair(Entry entry, ICharacter sub, ICharacter owner, float length, float extent)
    {
        if (extent < MinVisibleExtent) return;
        if (!BoneLocator.TryGetPose(sub, out var subPose) || !subPose.TryGetWorld(BoneLocator.Neck, out var neck) ||
            !BoneLocator.TryGetPose(owner, out var ownerPose) || !ownerPose.TryGetWorld(BoneLocator.RightHand, out var hand))
        {
            if (warnedPairs.Add((sub.GameObjectId, owner.GameObjectId)))
                Plugin.Log.Warning($"Leash line: couldn't find the neck/hand bone for this pair - not drawing it.");
            return;
        }

        capsuleCount = 0;
        var subTorso = AddBody(subPose);
        var subCapsules = capsuleCount;
        AddBody(ownerPose);

        // The neck bone sits inside the neck; start from its surface on the Owner's side.
        var toHand = new Vector3(hand.X - neck.X, 0f, hand.Z - neck.Z);
        if (subTorso > 0f && toHand.LengthSquared() > 1e-6f)
            neck += Vector3.Normalize(toHand) * (subTorso * NeckRadius);

        var camera = WorldStrokeRenderer.CameraPosition();
        var chain = config.LeashStyle == LeashStyle.Chain && camera is not null && !UpdateFar(entry, neck, hand, camera.Value);
        // The chain hangs from the bottom of the handle loop the Owner holds.
        var grip = chain ? hand - Vector3.UnitY * HandleHeight : hand;

        var groundY = MathF.Min(sub.Position.Y, owner.Position.Y);
        var type = entry.Look.Type;
        var torso = subTorso > 0f ? subTorso : RestraintRenderer.TorsoOf(subPose);
        var forward = Forward(sub);
        var anchor = type switch
        {
            LeashType.Nipples => NippleAnchor(subPose, torso, forward, subCapsules),
            LeashType.Plug => PlugAnchor(subPose, torso, forward, subCapsules),
            LeashType.Cuffs => CuffAnchor(sub, subPose, torso),
            _ => null,
        };
        if (anchor is null && type != LeashType.Chain && warnedFittings.Add((sub.GameObjectId, type)))
            Plugin.Log.Warning($"Leash line: couldn't find the bones for the {LeashPalette.TypeWord(type)} leash - drawing it from the neck.");
        var start = anchor?.Point ?? neck;

        WorldStrokeRenderer.SagCurve(samples, start, grip, length, groundY, MinClearance);
        KeepClearOfBodies(grip - start, groundY, anchor?.FreePoints ?? 1);
        var count = VisibleFromHand(extent);

        // Null in cutscenes or while the screen is faded.
        if (strokes.Begin() is not { } batch) return;
        using (batch)
        {
            // The fitting is put on once the leash has reached it, and taken off as it withdraws.
            if (anchor is not null && extent >= 0.98f)
                DrawFitting(batch, type, sub, subPose, torso, forward, subCapsules);
            if (!chain)
            {
                batch.Stroke(visible.AsSpan(0, count), lineColor, WorldStrokeRenderer.Thickness((start + hand) / 2f, 24f, 1.5f, 6f));
                return;
            }
            DrawChain(batch, count, hand, camera!.Value);
        }
    }

    /// The way the character faces, flat.
    private static Vector3 Forward(ICharacter character)
    {
        var (sin, cos) = MathF.SinCos(character.Rotation);
        return new Vector3(sin, 0f, cos);
    }

    /// Breast bones sit inside the chest; the nipples are on its surface, facing forward.
    private bool TryNipples(BoneLocator.Pose pose, float torso, Vector3 forward, int subCapsules, out Vector3 left, out Vector3 right)
    {
        right = default;
        if (!pose.TryGetWorld(BoneLocator.LeftBreast, out left) || !pose.TryGetWorld(BoneLocator.RightBreast, out right))
            return false;
        left = OnSurface(left + forward * (torso * NipplePush), forward, subCapsules);
        right = OnSurface(right + forward * (torso * NipplePush), forward, subCapsules);
        return true;
    }

    private Vector3 NippleRing(Vector3 left, Vector3 right, float torso, Vector3 forward, int subCapsules) =>
        OnSurface((left + right) / 2f - Vector3.UnitY * (torso * NippleRingDrop), forward, subCapsules) + forward * (torso * NippleRingRadius);

    private Anchor? NippleAnchor(BoneLocator.Pose pose, float torso, Vector3 forward, int subCapsules)
    {
        if (!TryNipples(pose, torso, forward, subCapsules, out var left, out var right)) return null;
        var ring = NippleRing(left, right, torso, forward, subCapsules);
        return new Anchor(ring - Vector3.UnitY * (torso * NippleRingRadius), FittingFreePoints);
    }

    /// The plug's base sits between the buttocks, below and behind the waist bone.
    private bool TryPlugBase(BoneLocator.Pose pose, float torso, Vector3 forward, int subCapsules, out Vector3 center)
    {
        if (!pose.TryGetWorld(BoneLocator.Waist, out var waist))
        {
            center = default;
            return false;
        }
        center = OnSurface(waist - forward * (torso * WaistRadius) - Vector3.UnitY * (torso * PlugDrop), -forward, subCapsules);
        return true;
    }

    private Anchor? PlugAnchor(BoneLocator.Pose pose, float torso, Vector3 forward, int subCapsules) =>
        TryPlugBase(pose, torso, forward, subCapsules, out var center)
            ? new Anchor(center - Vector3.UnitY * (torso * (PlugBaseHeight / 2f + PlugRingRadius * 2f)), FittingFreePoints)
            : null;

    /// From the middle of the wrist chain, the same one RestraintRenderer draws when the Sub also wears cuffs.
    private Anchor? CuffAnchor(ICharacter sub, BoneLocator.Pose pose, float torso)
    {
        if (!RestraintRenderer.TryWrists(pose, torso, out var left, out var right)) return null;
        RestraintRenderer.WristChain(left, right, wristChain, sub.Position.Y);
        return new Anchor(wristChain[RestraintRenderer.ChainSegments / 2], 1);
    }

    /// Pushes a point out of the Sub's own body volumes, then a little further along `outward`.
    private Vector3 OnSurface(Vector3 point, Vector3 outward, int subCapsules)
    {
        for (var c = 0; c < subCapsules; c++)
            point = PushOut(point, capsules[c], outward);
        return point + outward * BodyMargin;
    }

    /// `subCapsules`: the Sub's body volumes are still the first ones in `capsules`.
    private void DrawFitting(WorldStrokeRenderer.Batch batch, LeashType type, ICharacter sub, BoneLocator.Pose pose, float torso,
        Vector3 forward, int subCapsules)
    {
        var groundY = sub.Position.Y;
        var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        switch (type)
        {
            case LeashType.Nipples when TryNipples(pose, torso, forward, subCapsules, out var left, out var right):
            {
                var ring = NippleRing(left, right, torso, forward, subCapsules);
                var thickness = RestraintRenderer.ChainThickness(ring);
                var ringRadius = torso * NippleRingRadius;
                Clamp(left);
                Clamp(right);
                Ellipse(ringPoints, ring, side, Vector3.UnitY, ringRadius, ringRadius);
                StrokeMetal(batch, ringPoints, thickness, closed: true);
                break;

                void Clamp(Vector3 nipple)
                {
                    Ellipse(fittingPoints, nipple, side, Vector3.UnitY, torso * ClampSize, torso * ClampSize * 0.6f);
                    StrokeMetal(batch, fittingPoints, thickness, closed: true);
                    var top = ring + Vector3.Normalize(nipple - ring) * ringRadius;
                    WorldStrokeRenderer.SagCurve(shortChain, nipple, top, Vector3.Distance(nipple, top) * 1.15f, groundY, 0f);
                    StrokeMetal(batch, shortChain, thickness * 0.8f, closed: false);
                }
            }
            case LeashType.Plug when TryPlugBase(pose, torso, forward, subCapsules, out var center):
            {
                var thickness = RestraintRenderer.ChainThickness(center);
                Ellipse(fittingPoints, center, side, Vector3.UnitY, torso * PlugBaseWidth / 2f, torso * PlugBaseHeight / 2f);
                StrokeMetal(batch, fittingPoints, thickness * 1.3f, closed: true);
                // A jewel in the handle colour.
                Ellipse(ringPoints, center, side, Vector3.UnitY, torso * PlugBaseWidth / 5f, torso * PlugBaseHeight / 4f);
                batch.Stroke(ringPoints, handleCore, thickness * 1.6f, closed: true);
                var ringRadius = torso * PlugRingRadius;
                var ringCenter = center - Vector3.UnitY * (torso * PlugBaseHeight / 2f + ringRadius);
                Ellipse(ringPoints, ringCenter, side, Vector3.UnitY, ringRadius, ringRadius);
                StrokeMetal(batch, ringPoints, thickness, closed: true);
                break;
            }
            case LeashType.Cuffs when !cuffedSubs.Contains(sub.GameObjectId) && RestraintRenderer.TryWrists(pose, torso, out var left, out var right):
            {
                var thickness = RestraintRenderer.ChainThickness(left.Center);
                RestraintRenderer.DrawRing(batch, left, rimColor, ringPoints);
                RestraintRenderer.DrawRing(batch, right, rimColor, ringPoints);
                RestraintRenderer.WristChain(left, right, wristChain, groundY);
                batch.Stroke(wristChain, lineColor, thickness);
                break;
            }
        }
    }

    private void StrokeMetal(WorldStrokeRenderer.Batch batch, Vector3[] points, float thickness, bool closed)
    {
        batch.Stroke(points, rimColor, thickness * 1.6f, closed);
        batch.Stroke(points, coreColor, MathF.Max(thickness * 0.7f, 1f), closed);
    }

    private static void Ellipse(Vector3[] output, Vector3 center, Vector3 a, Vector3 b, float radiusA, float radiusB)
    {
        for (var k = 0; k < output.Length; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / output.Length);
            output[k] = center + a * (cos * radiusA) + b * (sin * radiusB);
        }
    }

    /// Sized by how big a link looks right now, with a gap between the two marks so it doesn't flicker.
    private static bool UpdateFar(Entry entry, Vector3 neck, Vector3 hand, Vector3 camera)
    {
        var mid = (neck + hand) / 2f;
        var pixels = WorldStrokeRenderer.ProjectedPixels(mid, AcrossView(mid, camera) * LinkLength);
        if (pixels <= 0f) return entry.Far;
        entry.Far = entry.Far ? pixels < NearLinkPixels : pixels < FarLinkPixels;
        return entry.Far;
    }

    /// Links are laid from the hand end, so ones already drawn stay put while the draw-out grows toward the neck.
    /// Every rim goes down before any core, so a neighbour's dark rim never covers a bright core.
    private void DrawChain(WorldStrokeRenderer.Batch batch, int count, Vector3 hand, Vector3 camera)
    {
        links.Clear();
        var total = 0f;
        for (var i = count - 1; i > 0; i--)
            total += Vector3.Distance(visible[i], visible[i - 1]);
        if (total < 1e-4f) return;
        var pitch = MathF.Max(LinkPitch, total / MaxLinks);

        var segment = count - 1;
        var segmentStart = 0f;
        var parity = 0;
        for (var s = pitch / 2f; s <= total; s += pitch)
        {
            while (segment > 0)
            {
                var length = Vector3.Distance(visible[segment], visible[segment - 1]);
                if (s <= segmentStart + length || segment == 1)
                    break;
                segmentStart += length;
                segment--;
            }
            var a = visible[segment];
            var b = visible[segment - 1];
            var segLength = Vector3.Distance(a, b);
            if (segLength < 1e-5f) continue;
            var tangent = (b - a) / segLength;
            var center = Vector3.Lerp(a, b, Math.Clamp((s - segmentStart) / segLength, 0f, 1f));
            var toCamera = Vector3.Normalize(camera - center);
            var face = Vector3.Cross(tangent, toCamera);
            if (face.LengthSquared() < 1e-6f) face = Vector3.Cross(tangent, Vector3.UnitY);
            if (face.LengthSquared() < 1e-6f) face = Vector3.UnitX;
            face = Vector3.Normalize(face);
            // Alternating face-on and edge-on is what makes the links read as interlocked.
            var side = parity++ % 2 == 0 ? face : Vector3.Normalize(Vector3.Cross(face, tangent));
            links.Add(new Link(center, tangent, side));
        }

        var pixels = WorldStrokeRenderer.ProjectedPixels(hand, AcrossView(hand, camera) * LinkLength);
        var rim = Math.Clamp(pixels * 0.16f, 1.2f, 7f);
        var core = MathF.Max(rim * 0.45f, 1f);

        BuildHandle(hand, camera);
        batch.Stroke(handlePoints, handleRim, rim * 1.3f, closed: true);
        foreach (var link in links)
        {
            BuildLink(link);
            batch.Stroke(linkPoints, rimColor, rim, closed: true);
        }
        batch.Stroke(handlePoints, handleCore, core * 1.3f, closed: true);
        foreach (var link in links)
        {
            BuildLink(link);
            batch.Stroke(linkPoints, coreColor, core, closed: true);
        }
    }

    /// A horizontal direction across the camera's view at `at`.
    private static Vector3 AcrossView(Vector3 at, Vector3 camera)
    {
        var across = Vector3.Cross(at - camera, Vector3.UnitY);
        return across.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(across);
    }

    /// A rounded-rectangle oval: flatter sides than an ellipse, like a forged link.
    private void BuildLink(Link link)
    {
        for (var k = 0; k < LinkPoints; k++)
        {
            var angle = MathF.Tau * k / LinkPoints;
            var (sin, cos) = MathF.SinCos(angle);
            var along = MathF.CopySign(MathF.Pow(MathF.Abs(cos), 0.7f), cos) * (LinkLength / 2f);
            var across = MathF.CopySign(MathF.Pow(MathF.Abs(sin), 0.7f), sin) * (LinkWidth / 2f);
            linkPoints[k] = link.Center + link.Tangent * along + link.Side * across;
        }
    }

    /// Hangs straight down from the hand, facing the camera.
    private void BuildHandle(Vector3 hand, Vector3 camera)
    {
        var center = hand - Vector3.UnitY * (HandleHeight / 2f);
        var side = Vector3.Cross(Vector3.UnitY, camera - center);
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        for (var k = 0; k < HandlePoints; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / HandlePoints);
            handlePoints[k] = center + Vector3.UnitY * (cos * HandleHeight / 2f) + side * (sin * HandleWidth / 2f);
        }
    }

    private void DrawToPost(ICharacter sub, Vector3 top, float length)
    {
        if (!BoneLocator.TryGetPose(sub, out var subPose) || !subPose.TryGetWorld(BoneLocator.Neck, out var neck))
        {
            if (warnedPairs.Add((sub.GameObjectId, 0)))
                Plugin.Log.Warning("Leash line: couldn't find the neck bone for a tied Sub - not drawing the rope.");
            return;
        }

        capsuleCount = 0;
        var subTorso = AddBody(subPose);
        var toPost = new Vector3(top.X - neck.X, 0f, top.Z - neck.Z);
        if (subTorso > 0f && toPost.LengthSquared() > 1e-6f)
            neck += Vector3.Normalize(toPost) * (subTorso * NeckRadius);

        var groundY = MathF.Min(sub.Position.Y, top.Y - CageLimits.PostTieHeight);
        WorldStrokeRenderer.SagCurve(samples, neck, top, length, groundY, MinClearance);
        KeepClearOfBodies(top - neck, groundY);
        var count = VisibleFromHand(1f);

        if (strokes.Begin() is not { } batch) return;
        using (batch)
            batch.Stroke(visible.AsSpan(0, count), lineColor, WorldStrokeRenderer.Thickness((neck + top) / 2f, 24f, 1.5f, 6f));
    }

    /// Adds the character's body volumes and returns its torso length, or 0 when the torso can't be measured, in which
    /// case its body is skipped and the line is simply drawn without clearance there.
    private float AddBody(BoneLocator.Pose pose)
    {
        if (!pose.TryGetWorld(BoneLocator.Neck, out var neck) || !pose.TryGetWorld(BoneLocator.Waist, out var waist))
            return 0f;
        var torso = Vector3.Distance(neck, waist);
        if (torso < 0.05f) return 0f;

        if (pose.TryGetWorld(BoneLocator.UpperChest, out var chest))
        {
            capsules[capsuleCount++] = new Capsule(neck, chest, torso * NeckRadius, torso * ChestRadius);
            capsules[capsuleCount++] = new Capsule(chest, waist, torso * ChestRadius, torso * WaistRadius);
        }
        else
        {
            capsules[capsuleCount++] = new Capsule(neck, waist, torso * NeckRadius, torso * WaistRadius);
        }
        if (pose.TryGetWorld(BoneLocator.Head, out var head))
            capsules[capsuleCount++] = new Capsule(head, head, torso * HeadRadius, torso * HeadRadius);
        AddLeg(pose, BoneLocator.LeftLeg, torso);
        AddLeg(pose, BoneLocator.RightLeg, torso);
        return torso;
    }

    private void AddLeg(BoneLocator.Pose pose, BoneLocator.LegBones leg, float torso)
    {
        if (!pose.TryGetWorld(leg.Hip, out var hip) || !pose.TryGetWorld(leg.Knee, out var knee))
            return;
        capsules[capsuleCount++] = new Capsule(hip, knee, torso * HipRadius, torso * KneeRadius);
        if (pose.TryGetWorld(leg.Ankle, out var ankle))
            capsules[capsuleCount++] = new Capsule(knee, ankle, torso * KneeRadius, torso * AnkleRadius);
    }

    /// Pushes the curve's inner points out of every body volume, smoothing between passes so it drapes around a body
    /// instead of kinking. The two ends stay where they are.
    /// `free` leading points (counted from the Sub's end, at least the end itself) aren't pushed.
    private void KeepClearOfBodies(Vector3 span, float groundY, int free = 1)
    {
        if (capsuleCount == 0) return;
        // For a point right on a bone axis, where there's no outward direction to push along.
        var fallback = new Vector3(span.X, 0f, span.Z);
        fallback = fallback.LengthSquared() > 1e-6f ? Vector3.Normalize(fallback) : Vector3.UnitX;

        for (var pass = 0; pass < ClearancePasses; pass++)
        {
            for (var i = free; i < Segments; i++)
                for (var c = 0; c < capsuleCount; c++)
                    samples[i] = PushOut(samples[i], capsules[c], fallback);

            smoothed[0] = samples[0];
            smoothed[Segments] = samples[Segments];
            for (var i = 1; i < Segments; i++)
                smoothed[i] = 0.25f * samples[i - 1] + 0.5f * samples[i] + 0.25f * samples[i + 1];
            Array.Copy(smoothed, samples, Segments + 1);
        }

        // Last, so smoothing can't pull a point back inside.
        for (var i = 1; i < Segments; i++)
        {
            if (i >= free)
                for (var c = 0; c < capsuleCount; c++)
                    samples[i] = PushOut(samples[i], capsules[c], fallback);
            samples[i].Y = MathF.Max(samples[i].Y, groundY + MinPointClearance);
        }
    }

    private static Vector3 PushOut(Vector3 point, Capsule capsule, Vector3 fallback)
    {
        var axis = capsule.B - capsule.A;
        var lengthSquared = axis.LengthSquared();
        var t = lengthSquared > 1e-8f ? Math.Clamp(Vector3.Dot(point - capsule.A, axis) / lengthSquared, 0f, 1f) : 0f;
        var closest = capsule.A + axis * t;
        var radius = float.Lerp(capsule.RadiusA, capsule.RadiusB, t) + BodyMargin;
        var offset = point - closest;
        var distanceSquared = offset.LengthSquared();
        if (distanceSquared >= radius * radius) return point;
        var direction = distanceSquared > 1e-8f ? offset / MathF.Sqrt(distanceSquared) : fallback;
        return closest + direction * radius;
    }

    /// The hand-side part of the curve covering `extent` of it, with the leading end interpolated within its
    /// segment so it moves smoothly. Returns the number of points written to `visible`.
    private int VisibleFromHand(float extent)
    {
        var start = (1f - Math.Clamp(extent, 0f, 1f)) * Segments;
        var first = Math.Min((int)start, Segments - 1);
        visible[0] = Vector3.Lerp(samples[first], samples[first + 1], start - first);
        var count = 1;
        for (var i = first + 1; i <= Segments; i++)
            visible[count++] = samples[i];
        return count;
    }

    public void Dispose()
    {
        follow.LeashEnded -= OnLeashEnded;
    }
}
