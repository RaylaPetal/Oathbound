using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.UI;

/// Poses the characters of a drawn leash on this client: the Owner's right hand closed round it, their left arm
/// reaching to clip it on, the Sub leaning into it when it pulls. Local only: nothing is sent, nobody is moved or
/// turned, and the game poses everyone afresh next frame. Any failure turns all of it off for the session.
public sealed unsafe class LeashPoser
{
    /// Poses published longer ago than this belong to a frame that drew no leash (hidden UI, a cutscene).
    private const long FreshMs = 100;
    private const int MaxAttached = 16;

    private readonly record struct Request(ushort ObjectIndex, nint Address, nint DrawObject, float Fist, float Reach,
        Vector3 ReachTarget, float Lean, Vector3 LeanToward);

    private readonly PluginConfig config;
    private readonly RenderPoseHook hook;
    private readonly List<Request> building = new();
    private volatile Request[] published = [];
    private long publishedAt;
    /// Set from any thread.
    private volatile string? disabledReason;
    /// Where each reaching hand was last put, by object address, so the leash's end can be drawn in it.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, (Vector3 At, long Tick)> reached = new();

    public LeashPoser(PluginConfig config, RenderPoseHook hook)
    {
        this.config = config;
        this.hook = hook;
        hook.Subscribe(Pose, Disable);
    }

    public HandTuning Tuning { get; } = new();
    public BodyTuning Body { get; } = new();

    public bool FistWanted => config.ClosedLeashHand && disabledReason is null;
    public bool ReachWanted => config.LeashReach && disabledReason is null;
    public bool LeanWanted => config.LeashLean && disabledReason is null;

    public StatusMessage? Status => (config.ClosedLeashHand || config.LeashReach || config.LeashLean) && disabledReason is { } reason
        ? StatusMessage.Error($"Unavailable this session: {reason}. Characters are shown as the game poses them.")
        : null;

    /// How many characters the last drawn frame asked to pose.
    public int Count => published.Length;

    /// Draw thread, before the overlay lays out this frame's leashes.
    public void BeginFrame() => building.Clear();

    /// Where the hook last put this character's reaching hand. False until a reach has been posed, and once it is stale.
    public bool TryGetReachedHand(ICharacter owner, out Vector3 at)
    {
        at = default;
        if (!reached.TryGetValue(owner.Address, out var last) || Environment.TickCount64 - last.Tick > FreshMs) return false;
        at = last.At;
        return true;
    }

    /// The Owner as the overlay saw them this frame; the hook poses them only if the object is still that one.
    public void PublishOwner(ICharacter owner, float fist, float reach, Vector3 reachTarget) =>
        Add(owner, new Request(0, 0, 0, fist, reach, reachTarget, 0f, default));

    public void PublishSub(ICharacter sub, float leanDegrees, Vector3 toward) =>
        Add(sub, new Request(0, 0, 0, 0f, 0f, default, leanDegrees, toward));

    private void Add(ICharacter character, Request request)
    {
        var native = (GameObject*)character.Address;
        if (native == null || native->DrawObject == null) return;
        building.Add(request with { ObjectIndex = native->ObjectIndex, Address = character.Address, DrawObject = (nint)native->DrawObject });
    }

    public void EndFrame()
    {
        published = building.Count == 0 ? [] : building.ToArray();
        System.Threading.Volatile.Write(ref publishedAt, Environment.TickCount64);
    }

    public void Update(IFramework framework)
    {
        hook.NoteFrameworkThread();
        if (disabledReason is not null || published.Length == 0) return;
        if (!hook.Ensure(out var error)) Disable("this game version isn't supported yet", error);
    }

    /// From the render hook, after animation and before the frame is drawn.
    private void Pose()
    {
        if (disabledReason is not null) return;
        var requests = published;
        if (requests.Length == 0 || Environment.TickCount64 - System.Threading.Volatile.Read(ref publishedAt) > FreshMs) return;
        var objects = GameObjectManager.Instance();
        if (objects == null) return;
        foreach (var request in requests)
        {
            var native = objects->Objects.IndexSorted[request.ObjectIndex].Value;
            if (native == null || (nint)native != request.Address || (nint)native->DrawObject != request.DrawObject) continue;
            if (!BoneLocator.TryGetPose((Character*)native, out var pose) || pose.Havok->ModelInSync == 0) continue;
            Apply(pose, request);
        }
    }

    private void Apply(BoneLocator.Pose pose, Request request)
    {
        var havok = pose.Havok;
        var reach = config.LeashReach ? request.Reach : 0f;
        var lean = config.LeashLean ? request.Lean : 0f;
        if (reach > 0f || lean > 0f)
        {
            var skeleton = pose.Root;
            var transform = skeleton->Transform;
            var root = new BonePose(new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z),
                new Quaternion(transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W), transform.Scale.Y);

            // The face, hair and hat have skeletons of their own, each hanging on a body bone. They were placed before
            // this hook runs, so whatever moves that bone here has to move them too, or the head comes off the neck.
            var attached = Math.Min((int)skeleton->PartialSkeletonCount, MaxAttached);
            Span<BonePose> before = stackalloc BonePose[attached];
            Span<bool> known = stackalloc bool[attached];
            for (var p = 1; p < attached; p++)
            {
                var parent = skeleton->PartialSkeletons[p].ConnectedParentBoneIndex;
                known[p] = parent >= 0 && parent < havok->Skeleton->Bones.Length && HandRig.Read(havok, parent, out before[p]);
            }

            if (BodyRig.For(havok) is { } body)
            {
                if (reach > 0f && body.Reach(havok, root, request.ReachTarget, reach, Body) is { } hand)
                {
                    if (reached.Count > 64) reached.Clear();
                    reached[request.Address] = (hand, Environment.TickCount64);
                }
                if (lean > 0f) body.Lean(havok, root, request.LeanToward, lean, Body);
            }

            for (var p = 1; p < attached; p++)
            {
                if (!known[p] || !HandRig.Read(havok, skeleton->PartialSkeletons[p].ConnectedParentBoneIndex, out var after)) continue;
                var moved = after.Then(before[p].Inverse());
                if (Vector3.DistanceSquared(moved.Translation, Vector3.Zero) < 1e-12f && MathF.Abs(moved.Rotation.W) > 0.9999999f) continue;
                var own = skeleton->PartialSkeletons[p].GetHavokPose(0);
                if (own == null || own->Skeleton == null) continue;
                for (var i = 0; i < own->Skeleton->Bones.Length; i++)
                    if (HandRig.Read(own, i, out var was)) HandRig.Write(own, i, moved.Then(was));
            }
        }
        if (config.ClosedLeashHand && request.Fist > 0f) HandRig.For(havok)?.Apply(havok, request.Fist, Tuning);
    }

    private void Disable(string reason, Exception? ex)
    {
        if (disabledReason is not null) return;
        disabledReason = reason;
        if (ex is null) Plugin.Log.Warning($"[leash-pose] leash poses off for this session: {reason}.");
        else Plugin.Log.Warning(ex, $"[leash-pose] leash poses off for this session: {reason}.");
    }
}
