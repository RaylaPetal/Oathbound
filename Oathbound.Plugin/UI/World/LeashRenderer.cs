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
    private const float LinkLength = 0.05f;
    private const float LinkWidth = 0.028f;
    private const float LinkPitch = 0.037f;
    private const int MaxLinks = 144;
    private const int LinkPoints = 10;
    private const float HandleHeight = 0.17f;
    private const float HandleWidth = 0.09f;
    private const int HandlePoints = 14;
    private const int LinkPointsReduced = 6;
    private const int HandlePointsReduced = 8;
    /// The wire a link is forged from.
    private const float WireRadius = 0.006f;
    private const int TubeSides = 4;
    private const int TubeSidesReduced = 3;
    /// The handle loop's strap.
    private const float HandleStrap = 0.012f;
    /// How much of the loop's top is inside a closed hand.
    private const float HandleInFist = 0.03f;
    /// The hand is closed by the time this much of the leash has drawn out.
    private const float FistExtent = 0.35f;
    /// A reach is only tried this early in a draw-out, and only this close, in arm lengths from the left shoulder.
    private const float ReachStartProgress = 0.25f;
    private const float ReachRange = 1.25f;
    /// Shares of the draw-out: the hand going out with the leash's end, then clipping it on; the rest is its way back.
    private const float ReachOut = 0.5f;
    private const float ReachClip = 0.15f;
    /// Share of the withdraw the empty hand takes to get to the anchor; the rest is its way back with the end.
    private const float ReachOffOut = 0.4f;
    /// The Sub starts leaning when this far along the leash's length, fully at its end.
    private const float LeanFrom = 0.92f;
    private const float LeanEaseSeconds = 0.5f;
    /// The Line style's round rope, and the hitching-post rope.
    private const float RopeRadius = 0.015f;
    private const int RopeSides = 6;
    private const int RopeSidesReduced = 4;

    private const float ShadowAlpha = 0.35f;
    /// No shadow once the leash is this high above the ground.
    private const float ShadowFadeHeight = 1.5f;
    /// Just above the ground, so the shadow isn't lost in it.
    private const float ShadowLift = 0.01f;

    // Fittings, as fractions of torso length.
    private const float ClampSize = 0.035f;
    private const float NippleRingRadius = 0.04f;
    /// One step of the viewer's clamp adjustments, as a share of torso length.
    public const float ClampStep = 0.003f;
    /// A nipple is at least this share of its reach ahead of the breast's root, along the chest's forward.
    private const float MinNippleAhead = 0.5f;
    private const float PlugBaseWidth = 0.09f;
    private const float PlugBaseHeight = 0.065f;
    private const float PlugRingRadius = 0.035f;
    private const int FittingPoints = 10;
    private const int ShortChainSegments = 8;
    /// Curve points next to a body fitting are left inside its volume so the leash can leave it.
    private const int FittingFreePoints = 3;

    /// Where the intimate fittings sit. Debug builds can change these live to tune them in-game.
    public sealed class FittingTuning
    {
        /// Breast root to nipple, as a share of torso length, before the breast's own scale.
        public float NippleReach = 0.18f;
        /// The same from IVCS's breast physics bone, which already sits further into the breast.
        public float NippleReachPhysics = 0.10f;
        /// The ring below the nipples, as a share of torso length.
        public float NippleRingDrop = 0.14f;
        /// Behind the hip joints, as a share of the distance between them.
        public float PlugDepth = 0.65f;
        /// Below the hip joints, as a share of torso length.
        public float PlugDrop = 0.06f;
    }

    public FittingTuning Tuning { get; } = new();

    /// A body part's own axes, so fittings tilt with it. Side points to the character's left.
    private readonly record struct Frame(Vector3 Forward, Vector3 Up, Vector3 Side);

    private readonly record struct NipplePoints(Vector3 Left, Vector3 Right, Vector3 Ring, Frame Chest);

    private readonly record struct PlugPoints(Vector3 Base, Frame Pelvis);

    /// A Sub tied to a hitching post: their rope runs to the post instead of the Owner's hand.
    public readonly record struct PostLine(Guid PairingId, ICharacter? Sub, Vector3 Top, float Radius);

    /// Set by the plugin; read every frame.
    public Func<IEnumerable<PostLine>>? Posts { get; set; }

    private readonly List<PostLine> posts = new();
    private readonly HashSet<Guid> tiedPairings = new();

    /// One simulated rope and the ground under it.
    private sealed class RopeState
    {
        public readonly LeashRope Rope = new();
        public readonly LeashGround Ground = new();
        public long SteppedAt;
        /// The physics threw once; this rope is drawn the simple way for the rest of the session.
        public bool Failed;
        /// Per rope, so two leashes don't share it.
        public LeashDetail Detail = LeashDetail.Full;
    }

    private readonly LeashFaces faces = new();

    private readonly Dictionary<Guid, RopeState> postRopes = new();
    private readonly List<Guid> stalePosts = new();

    private sealed class Entry
    {
        public readonly RopeState Rope = new();
        public readonly HandleSwing Handle = new();
        /// Linear 0..1; eased when drawn.
        public float Progress;
        public bool Active;
        public ulong SubId;
        public ulong OwnerId;
        public float Length;
        public ICharacter? Sub;
        public ICharacter? Owner;
        /// Changing it never touches Progress, so a new type doesn't replay the draw-out.
        public LeashLook Look = LeashLook.Default;
        /// The Owner's reach to clip the leash on: decided once per entry, so only a leash really turning on has one.
        public bool OnDecided;
        public bool OffDecided;
        public bool Reaching;
        /// Linear 0..1; eased when used.
        public float Lean;
    }

    /// Where the leash leaves the Sub, and how much of the curve near it skips body clearance.
    private readonly record struct Anchor(Vector3 Point, int FreePoints);

    private readonly record struct Link(Vector3 Center, Vector3 Tangent, Vector3 Side);
    private readonly List<Link> links = new();
    private readonly List<(uint Rim, uint Core)> linkColors = new();
    private readonly Vector3[] shadowSegment = new Vector3[2];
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
    /// Who holds the debug leash; null is the local player.
    public ulong? DebugOwner { get; set; }
    public LeashLook DebugLook { get; set; } = LeashLook.Default;
    public int DebugLength { get; set; } = LengthOption.DefaultYalms;
    /// Draws the bones the fittings are placed from, and the points they get.
    public bool DebugShowBones { get; set; }
    /// What the last frame did with the leashes, for the debug panel.
    public string DebugStatus { get; private set; } = "not drawn yet";
    private static readonly Guid DebugPairingId = new("0b5e55ed-0000-4000-8000-00000000d1a6");
#endif

    /// The experimental 3D leash, which takes over drawing the rope of the leashes it shows.
    public LeashModel? Model { get; set; }

    /// Closes the hand of each Owner whose leash is drawn.
    public LeashPoser? Hands { get; set; }

    private readonly PluginConfig config;
    private uint lineColor;
    private readonly StatusIndicatorState state;
    private readonly FollowCommand follow;
    private readonly WorldStrokeRenderer strokes;
    private readonly HashSet<(ulong, ulong)> warnedPairs = new();
    private readonly Vector3[] samples = new Vector3[LeashRope.MaxPoints];
    private readonly Vector3[] visible = new Vector3[LeashRope.MaxPoints];
    private readonly Vector3[] smoothed = new Vector3[Segments + 1];
    private int sampleCount;
    /// Seconds since the last frame, 0 after a gap.
    private float frameDt;
    /// Head, neck-to-chest, chest-to-waist and a thigh and shin per leg, for each of the two characters.
    private readonly LeashRope.Capsule[] capsules = new LeashRope.Capsule[14];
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
            Hands?.BeginFrame();
            if (Plugin.ObjectTable.LocalPlayer is null) return;
            Update();
            Model?.BeginFrame();
            posts.Clear();
            tiedPairings.Clear();
            if (Posts?.Invoke() is { } tied)
                foreach (var line in tied)
                {
                    posts.Add(line);
                    tiedPairings.Add(line.PairingId);
                }
            if (!config.ShowLeashLine || (entries.Count == 0 && posts.Count == 0))
            {
                Report(!config.ShowLeashLine ? "leash line is turned off" : "no leashes");
                return;
            }
            Report($"{entries.Count} leash(es), none drawn: an end isn't in view");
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
                    DrawPair(id, entry, entry.Sub, entry.Owner, entry.Length, Ease(entry.Progress));
                }
            }
            SetColors(LeashLook.Default);
            foreach (var line in posts)
                if (line.Sub is not null)
                    DrawToPost(line);
            stalePosts.Clear();
            foreach (var id in postRopes.Keys)
                if (!tiedPairings.Contains(id))
                    stalePosts.Add(id);
            foreach (var id in stalePosts) postRopes.Remove(id);
        }
        catch (Exception ex)
        {
            // A game-structure surprise must never take down the draw loop.
            Plugin.Log.Warning(ex, "Leash line drawing failed this frame.");
        }
        finally
        {
            Model?.EndFrame();
            Hands?.EndFrame();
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
        frameDt = elapsed / 1000f;
        if (elapsed > GapSnapMs)
        {
            step = 0f;
            frameDt = 0f;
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
            var debugOwner = DebugOwner is { } ownerId && Plugin.ObjectTable.SearchById(ownerId) is ICharacter holder ? holder : me;
            seen.Add(DebugPairingId);
            if (!entries.TryGetValue(DebugPairingId, out var debugEntry))
                entries[DebugPairingId] = debugEntry = new Entry();
            debugEntry.Active = true;
            debugEntry.Length = DebugLength;
            debugEntry.Look = DebugLook;
            debugEntry.Sub = debugSub;
            debugEntry.Owner = debugOwner;
            debugEntry.SubId = debugSub.GameObjectId;
            debugEntry.OwnerId = debugOwner.GameObjectId;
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

    [System.Diagnostics.Conditional("DEBUG")]
    private void Report(string status)
    {
#if DEBUG
        DebugStatus = status;
#endif
    }

    /// Ease-out cubic: the line slows as it reaches the collar.
    private static float Ease(float p) => 1f - MathF.Pow(1f - p, 3f);

    /// The Owner's left hand carries the leash's end: out to the anchor when a leash goes on, back from it when it
    /// comes off, if the anchor is within reach. Returns how far the arm is out; `carry` is how much of the way the
    /// leash's end is from the anchor to that hand. Null when no reach is playing and the line draws out by itself.
    private float? StepReach(Entry entry, BoneLocator.Pose ownerPose, Vector3 anchor, out float carry)
    {
        carry = 0f;
        var within = ownerPose.TryGetWorld(BoneLocator.LeftUpperArm, out var shoulder) &&
            ownerPose.TryGetWorld(BoneLocator.LeftArm.Forearm, out var elbow) && ownerPose.TryGetWorld(BoneLocator.LeftArm.Hand, out var wrist) &&
            Vector3.Distance(shoulder, anchor) <= (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)) * ReachRange;
        if (entry.Active)
        {
            entry.OffDecided = false;
            if (!entry.OnDecided && (within || entry.Progress >= ReachStartProgress))
            {
                entry.OnDecided = true;
                entry.Reaching = within && entry.Progress < ReachStartProgress;
            }
            else if (entry.Progress >= 1f) entry.Reaching = false;
        }
        else if (!entry.OffDecided)
        {
            entry.OffDecided = true;
            entry.Reaching = within;
        }
        if (!within) entry.Reaching = false;
        if (!entry.Reaching) return null;

        var p = entry.Progress;
        if (entry.Active)
        {
            // Out with the end in hand, a moment to clip it on, then back empty.
            if (p < ReachOut) { carry = 1f; return SmoothStep(p / ReachOut); }
            if (p < ReachOut + ReachClip) { carry = 1f - (p - ReachOut) / ReachClip; return 1f; }
            return SmoothStep((1f - p) / (1f - ReachOut - ReachClip));
        }
        // Coming off, progress runs down from 1: out empty, then back with the end in hand.
        if (p > 1f - ReachOffOut) return SmoothStep((1f - p) / ReachOffOut);
        carry = 1f;
        return SmoothStep(p / (1f - ReachOffOut));
    }

    /// `taut` is how far apart the two are, as a share of the leash's length.
    private float StepLean(Entry entry, float taut)
    {
        entry.Lean = Toward(entry.Lean, SmoothStep((taut - LeanFrom) / (1f - LeanFrom)), frameDt / LeanEaseSeconds);
        return SmoothStep(entry.Lean);
    }

    private static float Toward(float value, float target, float step) =>
        value < target ? MathF.Min(value + step, target) : MathF.Max(value - step, target);

    private static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static float SmoothStep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void DrawPair(Guid id, Entry entry, ICharacter sub, ICharacter owner, float length, float extent)
    {
        if (!BoneLocator.TryGetPose(sub, out var subPose) || !subPose.TryGetWorld(BoneLocator.Neck, out var neck) ||
            !BoneLocator.TryGetPose(owner, out var ownerPose) || !ownerPose.TryGetWorld(BoneLocator.RightHand, out var hand))
        {
            Report("couldn't find the neck or hand bone");
            if (warnedPairs.Add((sub.GameObjectId, owner.GameObjectId)))
                Plugin.Log.Warning($"Leash line: couldn't find the neck/hand bone for this pair - not drawing it.");
            return;
        }

        var neckBone = neck;
        capsuleCount = 0;
        var subTorso = AddBody(subPose);
        AddBody(ownerPose);

        // The neck bone sits inside the neck; start from its surface on the Owner's side.
        var toHand = new Vector3(hand.X - neck.X, 0f, hand.Z - neck.Z);
        if (subTorso > 0f && toHand.LengthSquared() > 1e-6f)
            neck += Vector3.Normalize(toHand) * (subTorso * NeckRadius);

        var groundY = MathF.Min(sub.Position.Y, owner.Position.Y);
        var type = entry.Look.Type;
        var torso = subTorso > 0f ? subTorso : RestraintRenderer.TorsoOf(subPose);
        var forward = Forward(sub);
        var anchor = type switch
        {
            LeashType.Nipples => NippleAnchor(subPose, torso),
            LeashType.Plug => PlugAnchor(subPose, torso, forward),
            LeashType.Cuffs => CuffAnchor(sub, subPose, torso),
            _ => null,
        };
        if (anchor is null && type != LeashType.Chain && warnedFittings.Add((sub.GameObjectId, type)))
            Plugin.Log.Warning($"Leash line: couldn't find the bones for the {LeashPalette.TypeWord(type)} leash - drawing it from the neck.");
        var start = anchor?.Point ?? neck;

        // With a reach, the whole leash is there from the start and its end travels in the Owner's left hand instead of
        // the line drawing out by itself. The hand is where the reach last put it, not where the animation has it.
        var poser = Plugin.ClientState.IsGPosing ? null : Hands;
        var carry = 0f;
        var reaching = poser is { ReachWanted: true } ? StepReach(entry, ownerPose, start, out carry) : null;
        if (poser is not { ReachWanted: true }) entry.Reaching = false;
        var reach = reaching ?? 0f;
        if (reaching is not null) extent = 1f;
        var ropeStart = start;
        if (carry > 0f && (poser!.TryGetReachedHand(owner, out var carrier) || ownerPose.TryGetWorld(BoneLocator.LeftArm.Hand, out carrier)))
            ropeStart = Vector3.Lerp(start, carrier, carry);
        // On the Sub: the fitting shows and the body gives to the pull only once the leash is clipped on.
        var attached = reaching is not null ? carry <= 0.01f : extent >= 0.98f;
        if (extent < MinVisibleExtent)
        {
            Report("drawing out");
            return;
        }

        var camera = WorldStrokeRenderer.CameraPosition();
        var detail = camera is { } eye ? UpdateDetail(entry.Rope, neck, hand, eye) : LeashDetail.Line;
        var model = Model is { Wanted: true } wanted ? wanted : null;
        var chain = config.LeashStyle == LeashStyle.Chain && detail != LeashDetail.Line;
        // Closed on the leash, the hand holds it in the palm; otherwise it hangs from the wrist as the hand is posed.
        var fist = 0f;
        var held = default(HandFrame);
        if (poser is { FistWanted: true } && HandRig.TryFrame(ownerPose, poser.Tuning, out held))
            fist = SmoothStep(extent / FistExtent);
        var holdAt = Vector3.Lerp(hand, held.Palm, fist);

        // The chain hangs from the bottom of the handle loop the Owner holds. The 3D chain keeps its handle at every
        // distance. The loop always hangs and swings under its own weight: a closed hand grips its top, so only where
        // it hangs from changes.
        var grip = holdAt;
        var handleTop = holdAt;
        if (chain || (model is not null && config.LeashStyle == LeashStyle.Chain))
        {
            var down = entry.Handle.Step(holdAt, HandleHeight, frameDt) - holdAt;
            down = down.LengthSquared() > 1e-8f ? Vector3.Normalize(down) : -Vector3.UnitY;
            grip = holdAt + down * (HandleHeight - HandleInFist * fist);
            handleTop = grip - down * HandleHeight;
        }

        // A pull at the neck or chest tips the body forward; one from behind or at the wrists doesn't.
        var leaning = poser is { LeanWanted: true } && type is LeashType.Chain or LeashType.Nipples && attached && entry.Active;
        var lean = poser is null ? entry.Lean = 0f : StepLean(entry, leaning ? Flat(sub.Position, owner.Position) / MathF.Max(length, 0.1f) : 0f);

        var free = anchor?.FreePoints ?? 1;
        if (!StepRope(entry.Rope, ropeStart, grip, length, groundY, free))
            SimpleCurve(ropeStart, grip, length, groundY, free);
        var count = VisibleFromHand(extent);

        // Null in cutscenes or while the screen is faded.
        if (strokes.Begin() is not { } batch)
        {
            Report("nothing may be drawn now (cutscene or faded screen)");
            return;
        }
        using (batch)
        {
            var asModel = false;
            if (model is not null && camera is { } eyeAt && count >= 2)
            {
                model.Publish(new LeashModelSnapshot(id, sub, owner, visible.AsSpan(0, count).ToArray(), neckBone, hand,
                    handleTop, config.LeashStyle, entry.Look, Vector3.Distance(eyeAt, (start + hand) / 2f), Environment.TickCount64));
                asModel = model.IsShown(id);
            }
            if (fist > 0f || reach > 0f) poser!.PublishOwner(owner, fist, reach, start);
            if (lean > 0f) poser!.PublishSub(sub, lean * poser.Body.MaxLean, grip - start);
            if (!asModel)
            {
                if (camera is not null && !entry.Rope.Failed && entry.Rope.Detail <= LeashDetail.Reduced)
                    DrawShadow(batch, entry.Rope.Ground, count, chain ? LinkWidth : RopeRadius * 2f);
                if (chain)
                    DrawChain(batch, count, handleTop, grip, start, camera!.Value, detail, entry.Look);
                else
                    DrawRope(batch, count, (start + hand) / 2f, camera, detail, entry.Look.MetalColor);
            }
            // The fitting is put on once the leash has reached it, and taken off as it withdraws.
            if (anchor is not null && attached)
                DrawFitting(batch, type, sub, subPose, torso, forward);
#if DEBUG
            var finite = true;
            for (var i = 0; i < count; i++)
                finite &= float.IsFinite(visible[i].X) && float.IsFinite(visible[i].Y) && float.IsFinite(visible[i].Z);
            Report($"drawn: {(asModel ? "as 3D model" : chain ? "chain" : "rope")}, detail {detail}, {count} points " +
                $"({(finite ? "all finite" : "NOT FINITE")}), {faces.LastFlushed} faces, physics {(entry.Rope.Failed ? "failed" : "on")}, " +
                $"from {start:F2} to {grip:F2}");
#endif
#if DEBUG
            if (DebugShowBones)
            {
                // The grip point in the palm, and the way the strap leaves the fist.
                if (fist > 0f)
                {
                    shadowSegment[0] = held.Palm;
                    shadowSegment[1] = held.Palm + held.Out * 0.06f;
                    batch.Stroke(shadowSegment, 0xFF00FFFF, 3f);
                }
                DrawBoneDebug(batch, subPose, torso, forward);
                DrawGroundDebug(batch, entry.Rope.Ground, start, grip);
            }
#endif
        }
    }

    /// A lit round rope at close range, a line further out.
    private void DrawRope(WorldStrokeRenderer.Batch batch, int count, Vector3 middle, Vector3? camera, LeashDetail detail,
        Vector3 color)
    {
        if (camera is not { } eye || detail >= LeashDetail.Strokes)
        {
            batch.Stroke(visible.AsSpan(0, count), lineColor, WorldStrokeRenderer.Thickness(middle, 24f, 1.5f, 6f));
            return;
        }
        faces.Begin(eye, middle, config.LeashBrightness, config.LeashOpacity);
        faces.OpenTube(visible.AsSpan(0, count), RopeRadius, detail == LeashDetail.Full ? RopeSides : RopeSidesReduced, color,
            LeashShading.MetalSpecular);
        faces.Flush(batch);
    }

    /// A soft dark strip on the ground under the leash, fainter and wider the higher it is. Only where the ground was
    /// really found, so it never floats in the air.
    private void DrawShadow(WorldStrokeRenderer.Batch batch, LeashGround ground, int count, float thickness)
    {
        var opacity = Math.Clamp(config.LeashOpacity, PluginConfig.MinLeashOpacity, 1f);
        for (var i = 0; i + 1 < count; i++)
        {
            var p = visible[i];
            var q = visible[i + 1];
            if (!ground.IsRealAt(p) || !ground.IsRealAt(q)) continue;
            var groundP = ground.HeightAt(p);
            var groundQ = ground.HeightAt(q);
            var height = MathF.Max(0f, (p.Y - groundP + q.Y - groundQ) / 2f);
            var alpha = ShadowAlpha * opacity * (1f - Math.Clamp(height / ShadowFadeHeight, 0f, 1f));
            if (alpha < 0.01f) continue;
            var along = new Vector3(q.X - p.X, 0f, q.Z - p.Z);
            if (along.LengthSquared() < 1e-8f) continue;
            var across = Vector3.Normalize(Vector3.Cross(along, Vector3.UnitY)) * (thickness * (1f + height));
            var a = new Vector3(p.X, groundP + ShadowLift, p.Z);
            var b = new Vector3(q.X, groundQ + ShadowLift, q.Z);
            var color = LeashShading.Pack(new Vector4(0f, 0f, 0f, alpha));
            if (SolidFaces)
            {
                batch.Quad(a + across, b + across, b - across, a - across, color);
                continue;
            }
            shadowSegment[0] = a;
            shadowSegment[1] = b;
            var width = WorldStrokeRenderer.ProjectedPixels((a + b) / 2f, across * 2f);
            if (width >= 0.5f) batch.Stroke(shadowSegment, color, width);
        }
    }

    /// The way the character faces, flat.
    private static Vector3 Forward(ICharacter character)
    {
        var (sin, cos) = MathF.SinCos(character.Rotation);
        return new Vector3(sin, 0f, cos);
    }

    /// `up` runs from `low` to `high`; forward is whichever way puts `front` ahead.
    private static Frame? MakeFrame(Vector3 low, Vector3 high, Vector3 left, Vector3 right, Vector3 front)
    {
        var up = high - low;
        if (up.LengthSquared() < 1e-8f) return null;
        up = Vector3.Normalize(up);
        var side = left - right;
        side -= up * Vector3.Dot(side, up);
        if (side.LengthSquared() < 1e-8f) return null;
        side = Vector3.Normalize(side);
        var forward = Vector3.Cross(side, up);
        return new Frame(Vector3.Dot(forward, front) < 0f ? -forward : forward, up, side);
    }

    /// The breasts sit in front of the spine on every body, which settles which way the chest faces in any pose.
    private static Frame? ChestFrame(BoneLocator.Pose pose, Vector3 leftRoot, Vector3 rightRoot)
    {
        if (!pose.TryGetWorld(BoneLocator.Neck, out var neck)) return null;
        if (!pose.TryGetWorld(BoneLocator.UpperChest, out var spine) && !pose.TryGetWorld(BoneLocator.Waist, out spine)) return null;
        return MakeFrame(spine, neck, leftRoot, rightRoot, (leftRoot + rightRoot) / 2f - spine);
    }

    /// The breast bone's root is on the chest wall; the nipple is out along whichever of its axes points most out of
    /// the chest, which doesn't depend on the skeleton's axis convention. Its scale is the bust size.
    private Vector3 NippleTip(Vector3 root, Quaternion rotation, Vector3 scale, Frame chest, float torso, float reachShare)
    {
        var axis = chest.Forward;
        var axisScale = 1f;
        var best = -1f;
        for (var i = 0; i < 3; i++)
        {
            var direction = Vector3.Transform(i == 0 ? Vector3.UnitX : i == 1 ? Vector3.UnitY : Vector3.UnitZ, rotation);
            var along = Vector3.Dot(direction, chest.Forward);
            if (MathF.Abs(along) <= best) continue;
            best = MathF.Abs(along);
            axis = along < 0f ? -direction : direction;
            axisScale = i == 0 ? scale.X : i == 1 ? scale.Y : scale.Z;
        }
        var reach = torso * reachShare * Math.Clamp(MathF.Abs(axisScale), 0.5f, 3f);
        var tip = root + axis * reach;
        var ahead = Vector3.Dot(tip - root, chest.Forward);
        if (ahead < reach * MinNippleAhead)
            tip += chest.Forward * (reach * MinNippleAhead - ahead);
        return tip + chest.Forward * BodyMargin;
    }

    private bool TryNipples(BoneLocator.Pose pose, float torso, out NipplePoints points)
    {
        points = default;
        if (!pose.TryGetTransform(BoneLocator.LeftBreast, out var leftRoot, out var leftRotation, out var leftScale) ||
            !pose.TryGetTransform(BoneLocator.RightBreast, out var rightRoot, out var rightRotation, out var rightScale) ||
            ChestFrame(pose, leftRoot, rightRoot) is not { } chest)
            return false;
        var reachShare = Tuning.NippleReach;
        if (pose.TryGetTransform(BoneLocator.LeftBreastPhysics, out var leftPhysics, out var leftPhysicsRotation, out var leftPhysicsScale) &&
            pose.TryGetTransform(BoneLocator.RightBreastPhysics, out var rightPhysics, out var rightPhysicsRotation, out var rightPhysicsScale))
        {
            (leftRoot, leftRotation, leftScale) = (leftPhysics, leftPhysicsRotation, leftPhysicsScale);
            (rightRoot, rightRotation, rightScale) = (rightPhysics, rightPhysicsRotation, rightPhysicsScale);
            reachShare = Tuning.NippleReachPhysics;
        }
        // A body mod's own nipple bones, when the skeleton has them, beat any estimate from the breast's root.
        var left = pose.FindBone("nipple", "_l") is { } leftName && pose.TryGetWorld(leftName, out var leftNipple)
            ? leftNipple + chest.Forward * BodyMargin
            : NippleTip(leftRoot, leftRotation, leftScale, chest, torso, reachShare);
        var right = pose.FindBone("nipple", "_r") is { } rightName && pose.TryGetWorld(rightName, out var rightNipple)
            ? rightNipple + chest.Forward * BodyMargin
            : NippleTip(rightRoot, rightRotation, rightScale, chest, torso, reachShare);
        var adjust = torso * ClampStep;
        var shift = chest.Forward * (Adjust(config.NippleClampOut) * adjust) + chest.Up * (Adjust(config.NippleClampHeight) * adjust);
        var spread = chest.Side * (Adjust(config.NippleClampSpread) * adjust);
        left += shift + spread;
        right += shift - spread;
        var ring = (left + right) / 2f - chest.Up * (torso * Tuning.NippleRingDrop);
        points = new NipplePoints(left, right, ring, chest);
        return true;
    }

    private static int Adjust(int steps) => Math.Clamp(steps, -PluginConfig.MaxClampAdjust, PluginConfig.MaxClampAdjust);

    private Anchor? NippleAnchor(BoneLocator.Pose pose, float torso) =>
        TryNipples(pose, torso, out var points)
            ? new Anchor(points.Ring - points.Chest.Up * (torso * NippleRingRadius), FittingFreePoints)
            : null;

    /// Between the buttocks: behind and a little below the hip joints, in the pelvis's own frame so it tilts with it.
    /// The chest says which way is front; without breast bones, the way the character faces.
    private bool TryPlug(BoneLocator.Pose pose, float torso, Vector3 forward, out PlugPoints points)
    {
        points = default;
        if (!pose.TryGetWorld(BoneLocator.LeftLeg.Hip, out var leftHip) || !pose.TryGetWorld(BoneLocator.RightLeg.Hip, out var rightHip))
            return false;
        if (!pose.TryGetWorld(BoneLocator.LowerSpine, out var spine) && !pose.TryGetWorld(BoneLocator.Waist, out spine))
            return false;
        var front = forward;
        if (pose.TryGetWorld(BoneLocator.LeftBreast, out var leftRoot) && pose.TryGetWorld(BoneLocator.RightBreast, out var rightRoot) &&
            ChestFrame(pose, leftRoot, rightRoot) is { } chest)
            front = chest.Forward;
        var hips = (leftHip + rightHip) / 2f;
        if (MakeFrame(hips, spine, leftHip, rightHip, front) is not { } pelvis) return false;
        var center = pose.TryGetWorld(BoneLocator.Anus, out var anus)
            ? anus - pelvis.Forward * BodyMargin
            : hips - pelvis.Forward * (Vector3.Distance(leftHip, rightHip) * Tuning.PlugDepth) - pelvis.Up * (torso * Tuning.PlugDrop);
        points = new PlugPoints(center, pelvis);
        return true;
    }

    private Anchor? PlugAnchor(BoneLocator.Pose pose, float torso, Vector3 forward) =>
        TryPlug(pose, torso, forward, out var points)
            ? new Anchor(points.Base - points.Pelvis.Up * (torso * (PlugBaseHeight / 2f + PlugRingRadius * 2f)), FittingFreePoints)
            : null;

    /// From the middle of the wrist chain, the same one RestraintRenderer draws when the Sub also wears cuffs.
    private Anchor? CuffAnchor(ICharacter sub, BoneLocator.Pose pose, float torso)
    {
        if (!RestraintRenderer.TryWrists(pose, torso, out var left, out var right)) return null;
        RestraintRenderer.WristChain(left, right, wristChain, sub.Position.Y);
        return new Anchor(wristChain[RestraintRenderer.ChainSegments / 2], 1);
    }

    private void DrawFitting(WorldStrokeRenderer.Batch batch, LeashType type, ICharacter sub, BoneLocator.Pose pose, float torso,
        Vector3 forward)
    {
        var groundY = sub.Position.Y;
        switch (type)
        {
            case LeashType.Nipples when TryNipples(pose, torso, out var nipples):
            {
                var ring = nipples.Ring;
                var chest = nipples.Chest;
                var camera = WorldStrokeRenderer.CameraPosition();
                var thickness = RestraintRenderer.ChainThickness(ring);
                var ringRadius = torso * NippleRingRadius;
                Clamp(nipples.Left);
                Clamp(nipples.Right);
                Ellipse(ringPoints, ring, chest.Side, chest.Up, ringRadius, ringRadius);
                StrokeMetal(batch, ringPoints, thickness, closed: true);
                break;

                void Clamp(Vector3 nipple)
                {
                    // Faces the camera, upright along the chest: a flat oval seen off-centre from close up looks
                    // skewed in perspective, and the two clamps skew opposite ways.
                    var across = chest.Side;
                    var along = chest.Up;
                    if (camera is { } eye && eye - nipple is var view && view.LengthSquared() > 1e-6f)
                    {
                        view = Vector3.Normalize(view);
                        var flat = Vector3.Cross(chest.Up, view);
                        if (flat.LengthSquared() > 1e-6f)
                        {
                            across = Vector3.Normalize(flat);
                            along = Vector3.Normalize(Vector3.Cross(view, across));
                        }
                    }
                    Ellipse(fittingPoints, nipple, across, along, torso * ClampSize, torso * ClampSize * 0.6f);
                    StrokeMetal(batch, fittingPoints, thickness, closed: true);
                    var top = ring + Vector3.Normalize(nipple - ring) * ringRadius;
                    WorldStrokeRenderer.SagCurve(shortChain, nipple, top, Vector3.Distance(nipple, top) * 1.15f, groundY, 0f);
                    StrokeMetal(batch, shortChain, thickness * 0.8f, closed: false);
                }
            }
            case LeashType.Plug when TryPlug(pose, torso, forward, out var plug):
            {
                var center = plug.Base;
                var side = plug.Pelvis.Side;
                var up = plug.Pelvis.Up;
                var thickness = RestraintRenderer.ChainThickness(center);
                Ellipse(fittingPoints, center, side, up, torso * PlugBaseWidth / 2f, torso * PlugBaseHeight / 2f);
                StrokeMetal(batch, fittingPoints, thickness * 1.3f, closed: true);
                // A jewel in the handle colour.
                Ellipse(ringPoints, center, side, up, torso * PlugBaseWidth / 5f, torso * PlugBaseHeight / 4f);
                batch.Stroke(ringPoints, handleCore, thickness * 1.6f, closed: true);
                var ringRadius = torso * PlugRingRadius;
                var ringCenter = center - up * (torso * PlugBaseHeight / 2f + ringRadius);
                Ellipse(ringPoints, ringCenter, side, up, ringRadius, ringRadius);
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

#if DEBUG
    private static readonly string[] DebugBones =
    [
        BoneLocator.LeftBreast, BoneLocator.RightBreast, BoneLocator.UpperChest, BoneLocator.LowerSpine, BoneLocator.Waist,
        BoneLocator.LeftLeg.Hip, BoneLocator.RightLeg.Hip, BoneLocator.LeftBreastPhysics, BoneLocator.RightBreastPhysics,
    ];

    private readonly Vector3[] debugLine = new Vector3[2];

    /// Each bone's local X/Y/Z in red/green/blue, the chest and pelvis frames' forward in cyan, and the fitting points.
    private void DrawBoneDebug(WorldStrokeRenderer.Batch batch, BoneLocator.Pose pose, float torso, Vector3 forward)
    {
        var red = WorldStrokeRenderer.Color(new Vector3(1f, 0.2f, 0.2f), 1f, 1f);
        var green = WorldStrokeRenderer.Color(new Vector3(0.2f, 1f, 0.2f), 1f, 1f);
        var blue = WorldStrokeRenderer.Color(new Vector3(0.3f, 0.4f, 1f), 1f, 1f);
        var cyan = WorldStrokeRenderer.Color(new Vector3(0.2f, 1f, 1f), 1f, 1f);
        var yellow = WorldStrokeRenderer.Color(new Vector3(1f, 1f, 0.2f), 1f, 1f);
        var axis = torso * 0.12f;
        foreach (var bone in (string?[])[.. DebugBones, pose.FindBone("nipple", "_l"), pose.FindBone("nipple", "_r"), BoneLocator.Anus])
        {
            if (bone is null) continue;
            if (!pose.TryGetTransform(bone, out var at, out var rotation, out _)) continue;
            Line(at, at + Vector3.Transform(Vector3.UnitX, rotation) * axis, red);
            Line(at, at + Vector3.Transform(Vector3.UnitY, rotation) * axis, green);
            Line(at, at + Vector3.Transform(Vector3.UnitZ, rotation) * axis, blue);
        }
        if (TryNipples(pose, torso, out var nipples))
        {
            var middle = (nipples.Left + nipples.Right) / 2f;
            Line(middle, middle + nipples.Chest.Forward * axis * 2f, cyan);
            Dot(nipples.Left);
            Dot(nipples.Right);
            Dot(nipples.Ring);
        }
        if (TryPlug(pose, torso, forward, out var plug))
        {
            Line(plug.Base, plug.Base + plug.Pelvis.Forward * axis * 2f, cyan);
            Dot(plug.Base);
        }

        void Line(Vector3 a, Vector3 b, uint color)
        {
            debugLine[0] = a;
            debugLine[1] = b;
            batch.Stroke(debugLine, color, 2f);
        }

        void Dot(Vector3 at)
        {
            var size = torso * 0.02f;
            Line(at - Vector3.UnitX * size, at + Vector3.UnitX * size, yellow);
            Line(at - Vector3.UnitY * size, at + Vector3.UnitY * size, yellow);
            Line(at - Vector3.UnitZ * size, at + Vector3.UnitZ * size, yellow);
        }
    }

    /// The ground found under the leash at each sample: green where a raycast hit, red where it was filled in.
    private void DrawGroundDebug(WorldStrokeRenderer.Batch batch, LeashGround ground, Vector3 start, Vector3 end)
    {
        var hit = WorldStrokeRenderer.Color(new Vector3(0.2f, 1f, 0.2f), 1f, 1f);
        var filled = WorldStrokeRenderer.Color(new Vector3(1f, 0.2f, 0.2f), 1f, 1f);
        for (var i = 0; i < LeashGround.Samples; i++)
        {
            var at = Vector3.Lerp(start, end, i / (float)(LeashGround.Samples - 1));
            at.Y = ground.HeightAt(at);
            var color = ground.IsRealAt(at) ? hit : filled;
            debugLine[0] = at - Vector3.UnitX * 0.05f;
            debugLine[1] = at + Vector3.UnitX * 0.05f;
            batch.Stroke(debugLine, color, 2f);
            debugLine[0] = at - Vector3.UnitZ * 0.05f;
            debugLine[1] = at + Vector3.UnitZ * 0.05f;
            batch.Stroke(debugLine, color, 2f);
        }
    }
#endif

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

    /// Sized by how big a link looks right now; LeashDetails keeps a gap between levels so it doesn't flicker.
    /// Pictomancy's filled triangles draw nothing in game (seen under Wine), while its strokes do; until that's
    /// fixed every distance is drawn with strokes. `rope.Detail` keeps the real level for the shadow.
    private static readonly bool SolidFaces = false;

    private static LeashDetail UpdateDetail(RopeState rope, Vector3 neck, Vector3 hand, Vector3 camera)
    {
        var mid = (neck + hand) / 2f;
        var pixels = WorldStrokeRenderer.ProjectedPixels(mid, AcrossView(mid, camera) * LinkLength);
        rope.Detail = LeashDetails.Next(rope.Detail, pixels);
        return SolidFaces || rope.Detail >= LeashDetail.Strokes ? rope.Detail : LeashDetail.Strokes;
    }

    /// Links are laid from the hand end, so ones already drawn stay put while the draw-out grows toward the neck.
    /// Each link's frame is carried on from the one before, a quarter turn apart, so they interlock without flipping.
    private void DrawChain(WorldStrokeRenderer.Batch batch, int count, Vector3 hand, Vector3 grip, Vector3 subEnd, Vector3 camera,
        LeashDetail detail, LeashLook look)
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
        var normal = Vector3.Zero;
        var previous = Vector3.Zero;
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
            normal = links.Count == 0
                ? LeashFaces.Perpendicular(tangent, Vector3.UnitY, camera - center)
                : LeashFaces.Perpendicular(tangent, Vector3.Transform(normal, LeashFaces.FromTo(previous, tangent)), camera - center);
            previous = tangent;
            var side = parity++ % 2 == 0 ? normal : Vector3.Cross(tangent, normal);
            links.Add(new Link(center, tangent, side));
        }

        var down = grip - hand;
        down = down.LengthSquared() > 1e-8f ? Vector3.Normalize(down) : -Vector3.UnitY;
        if (detail <= LeashDetail.Reduced)
        {
            var full = detail == LeashDetail.Full;
            faces.Begin(camera, (hand + subEnd) / 2f, config.LeashBrightness, config.LeashOpacity);
            var steps = full ? LinkPoints : LinkPointsReduced;
            var sides = full ? TubeSides : TubeSidesReduced;
            foreach (var link in links)
            {
                BuildLinkCentre(link, steps);
                faces.ClosedTube(linkPoints.AsSpan(0, steps), Vector3.Cross(link.Tangent, link.Side), WireRadius, sides,
                    look.MetalColor, LeashShading.MetalSpecular);
            }
            // The loop lies in the line of the pull, as a strap folded over the hand does.
            var along = LeashFaces.Perpendicular(down, subEnd - hand, camera - hand);
            var handleSteps = full ? HandlePoints : HandlePointsReduced;
            BuildHandle(hand, down, along, handleSteps, HandleStrap);
            faces.ClosedTube(handlePoints.AsSpan(0, handleSteps), Vector3.Cross(down, along), HandleStrap, sides,
                look.HandleColor, LeashShading.LeatherSpecular);
            faces.Flush(batch);
            return;
        }

        var pixels = WorldStrokeRenderer.ProjectedPixels(hand, AcrossView(hand, camera) * LinkLength);
        var rim = Math.Clamp(pixels * 0.16f, 1.2f, 7f);
        var core = MathF.Max(rim * 0.45f, 1f);

        // Each link lit by how its face turns to the light: the strokes can't shade across a link, but the chain
        // still reads as solid metal turning link by link.
        var light = LeashShading.KeyLight((hand + subEnd) / 2f - camera);
        linkColors.Clear();
        foreach (var link in links)
        {
            var face = Vector3.Cross(link.Tangent, link.Side);
            var toCamera = Vector3.Normalize(camera - link.Center);
            if (Vector3.Dot(face, toCamera) < 0f) face = -face;
            var lit = LeashShading.Shade(look.MetalColor, face, toCamera, light, LeashShading.MetalSpecular,
                config.LeashBrightness, config.LeashOpacity);
            var shaded = new Vector3(lit.X, lit.Y, lit.Z);
            linkColors.Add((LeashShading.Pack(new Vector4(shaded * 0.45f, lit.W)),
                LeashShading.Pack(new Vector4(Vector3.Lerp(shaded, Vector3.One, 0.2f), lit.W))));
        }

        // Flat strokes read best facing the camera.
        BuildHandle(hand, down, LeashFaces.Perpendicular(down, Vector3.Cross(down, camera - hand), Vector3.UnitX), HandlePoints, 0f);
        batch.Stroke(handlePoints, handleRim, rim * 1.3f, closed: true);
        for (var i = 0; i < links.Count; i++)
        {
            BuildLink(links[i]);
            batch.Stroke(linkPoints, linkColors[i].Rim, rim, closed: true);
        }
        batch.Stroke(handlePoints, handleCore, core * 1.3f, closed: true);
        for (var i = 0; i < links.Count; i++)
        {
            BuildLink(links[i]);
            batch.Stroke(linkPoints, linkColors[i].Core, core, closed: true);
        }
    }

    /// A horizontal direction across the camera's view at `at`.
    private static Vector3 AcrossView(Vector3 at, Vector3 camera)
    {
        var across = Vector3.Cross(at - camera, Vector3.UnitY);
        return across.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(across);
    }

    /// A rounded-rectangle oval: flatter sides than an ellipse, like a forged link.
    private void BuildLink(Link link) => BuildLinkOutline(link, LinkPoints, 0f);

    /// The link's wire centreline, inset by the wire's radius so the tube's outside matches the outline.
    private void BuildLinkCentre(Link link, int steps) => BuildLinkOutline(link, steps, WireRadius);

    private void BuildLinkOutline(Link link, int steps, float inset)
    {
        for (var k = 0; k < steps; k++)
        {
            var angle = MathF.Tau * k / steps;
            var (sin, cos) = MathF.SinCos(angle);
            var along = MathF.CopySign(MathF.Pow(MathF.Abs(cos), 0.7f), cos) * (LinkLength / 2f - inset);
            var across = MathF.CopySign(MathF.Pow(MathF.Abs(sin), 0.7f), sin) * (LinkWidth / 2f - inset);
            linkPoints[k] = link.Center + link.Tangent * along + link.Side * across;
        }
    }

    /// The loop hanging from the hand along `down`, spread along `side`.
    private void BuildHandle(Vector3 hand, Vector3 down, Vector3 side, int steps, float inset)
    {
        var center = hand + down * (HandleHeight / 2f);
        for (var k = 0; k < steps; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * k / steps);
            handlePoints[k] = center - down * (cos * (HandleHeight / 2f - inset)) + side * (sin * (HandleWidth / 2f - inset));
        }
    }

    /// The handle loop's swing: a damped pendulum hanging from the hand, so it lags and sways as the hand moves.
    private sealed class HandleSwing
    {
        private const float MaxAngle = 25f * MathF.PI / 180f;
        /// Velocity kept per 1/60 s.
        private const float Damping = 0.9f;

        private Vector3 bob, was;
        private long steppedAt;
        private bool started;

        /// The bottom of the loop.
        public Vector3 Step(Vector3 hand, float length, float dt)
        {
            var now = Environment.TickCount64;
            if (!started || now - steppedAt > GapSnapMs || Vector3.Distance(bob, hand) > LeashRope.JumpDistance)
            {
                bob = was = hand - Vector3.UnitY * length;
                started = true;
            }
            steppedAt = now;
            dt = Math.Clamp(dt, 0f, LeashRope.MaxFrameDt);
            if (dt > 0f)
            {
                var moved = (bob - was) * MathF.Pow(Damping, dt * 60f);
                was = bob;
                bob += moved - Vector3.UnitY * (LeashRope.Gravity * dt * dt);
            }
            var hang = bob - hand;
            hang = hang.LengthSquared() > 1e-8f ? Vector3.Normalize(hang) : -Vector3.UnitY;
            var angle = MathF.Acos(Math.Clamp(-hang.Y, -1f, 1f));
            if (angle > MaxAngle)
            {
                var sideways = new Vector3(hang.X, 0f, hang.Z);
                sideways = sideways.LengthSquared() > 1e-8f ? Vector3.Normalize(sideways) : Vector3.UnitX;
                hang = -Vector3.UnitY * MathF.Cos(MaxAngle) + sideways * MathF.Sin(MaxAngle);
            }
            bob = hand + hang * length;
            return bob;
        }
    }

    private void DrawToPost(PostLine line)
    {
        var sub = line.Sub!;
        var top = line.Top;
        var length = line.Radius;
        if (!BoneLocator.TryGetPose(sub, out var subPose) || !subPose.TryGetWorld(BoneLocator.Neck, out var neck))
        {
            if (warnedPairs.Add((sub.GameObjectId, 0)))
                Plugin.Log.Warning("Leash line: couldn't find the neck bone for a tied Sub - not drawing the rope.");
            return;
        }

        var neckBone = neck;
        capsuleCount = 0;
        var subTorso = AddBody(subPose);
        var toPost = new Vector3(top.X - neck.X, 0f, top.Z - neck.Z);
        if (subTorso > 0f && toPost.LengthSquared() > 1e-6f)
            neck += Vector3.Normalize(toPost) * (subTorso * NeckRadius);

        var groundY = MathF.Min(sub.Position.Y, top.Y - CageLimits.PostTieHeight);
        if (!postRopes.TryGetValue(line.PairingId, out var rope))
            postRopes[line.PairingId] = rope = new RopeState();
        if (!StepRope(rope, neck, top, length, groundY, 1))
            SimpleCurve(neck, top, length, groundY, 1);
        var count = VisibleFromHand(1f);
        var camera = WorldStrokeRenderer.CameraPosition();
        var detail = camera is { } eye ? UpdateDetail(rope, neck, top, eye) : LeashDetail.Line;

        if (strokes.Begin() is not { } batch) return;
        using (batch)
        {
            if (!rope.Failed && rope.Detail <= LeashDetail.Reduced)
                DrawShadow(batch, rope.Ground, count, RopeRadius * 2f);
            DrawRope(batch, count, (neck + top) / 2f, camera, detail, LeashLook.Default.MetalColor);
        }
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
            capsules[capsuleCount++] = new LeashRope.Capsule(neck, chest, torso * NeckRadius, torso * ChestRadius);
            capsules[capsuleCount++] = new LeashRope.Capsule(chest, waist, torso * ChestRadius, torso * WaistRadius);
        }
        else
        {
            capsules[capsuleCount++] = new LeashRope.Capsule(neck, waist, torso * NeckRadius, torso * WaistRadius);
        }
        if (pose.TryGetWorld(BoneLocator.Head, out var head))
            capsules[capsuleCount++] = new LeashRope.Capsule(head, head, torso * HeadRadius, torso * HeadRadius);
        AddLeg(pose, BoneLocator.LeftLeg, torso);
        AddLeg(pose, BoneLocator.RightLeg, torso);
        return torso;
    }

    private void AddLeg(BoneLocator.Pose pose, BoneLocator.LegBones leg, float torso)
    {
        if (!pose.TryGetWorld(leg.Hip, out var hip) || !pose.TryGetWorld(leg.Knee, out var knee))
            return;
        capsules[capsuleCount++] = new LeashRope.Capsule(hip, knee, torso * HipRadius, torso * KneeRadius);
        if (pose.TryGetWorld(leg.Ankle, out var ankle))
            capsules[capsuleCount++] = new LeashRope.Capsule(knee, ankle, torso * KneeRadius, torso * AnkleRadius);
    }

    /// Steps the rope and copies its points into `samples`. False once its physics has failed, so the caller draws the
    /// simple curve instead.
    private bool StepRope(RopeState state, Vector3 start, Vector3 end, float length, float groundY, int free)
    {
        if (state.Failed) return false;
        try
        {
            // Not drawn for a while (hidden, out of view, line turned off): shown again already at rest.
            var now = Environment.TickCount64;
            if (now - state.SteppedAt > GapSnapMs) state.Rope.Reset();
            state.SteppedAt = now;
            state.Ground.Update(start, end, groundY);
            state.Rope.FreePoints = free;
            state.Rope.BodyMargin = BodyMargin;
            state.Rope.Step(start, end, length, frameDt, state.Ground.HeightAt, capsules.AsSpan(0, capsuleCount));
            var points = state.Rope.Points;
            points.CopyTo(samples);
            sampleCount = points.Length;
            return true;
        }
        catch (Exception ex)
        {
            state.Failed = true;
            Plugin.Log.Warning(ex, "Leash: the leash's physics failed - drawing it without physics for this session.");
            return false;
        }
    }

    /// The pre-physics curve: a parabola kept off the ground and pushed clear of bodies.
    private void SimpleCurve(Vector3 start, Vector3 end, float length, float groundY, int free)
    {
        WorldStrokeRenderer.SagCurve(samples.AsSpan(0, Segments + 1), start, end, length, groundY, MinClearance);
        KeepClearOfBodies(end - start, groundY, free);
        sampleCount = Segments + 1;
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
                    samples[i] = LeashRope.PushOut(samples[i], capsules[c], BodyMargin, fallback);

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
                    samples[i] = LeashRope.PushOut(samples[i], capsules[c], BodyMargin, fallback);
            samples[i].Y = MathF.Max(samples[i].Y, groundY + MinPointClearance);
        }
    }

    /// The hand-side part of the curve covering `extent` of it, with the leading end interpolated within its
    /// segment so it moves smoothly. Returns the number of points written to `visible`.
    private int VisibleFromHand(float extent)
    {
        var segments = sampleCount - 1;
        var start = (1f - Math.Clamp(extent, 0f, 1f)) * segments;
        var first = Math.Min((int)start, segments - 1);
        visible[0] = Vector3.Lerp(samples[first], samples[first + 1], start - first);
        var count = 1;
        for (var i = first + 1; i <= segments; i++)
            visible[count++] = samples[i];
        return count;
    }

    public void Dispose()
    {
        follow.LeashEnded -= OnLeashEnded;
    }
}
