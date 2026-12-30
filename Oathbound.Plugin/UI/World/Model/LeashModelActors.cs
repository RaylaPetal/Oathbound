using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using Oathbound.Plugin.Config;
using Penumbra.Api.Enums;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace Oathbound.Plugin.UI;

/// One leash as the overlay last laid it out. `Points` run from the leading end to the grip; `NeckAt` and `HandAt`
/// are the bones the ends were read from, so posing can follow them if they've moved since. `HandleTop` is the top of
/// the handle loop, whose bottom is the grip.
public sealed record LeashModelSnapshot(Guid PairingId, ICharacter Sub, ICharacter Owner, Vector3[] Points,
    Vector3 NeckAt, Vector3 HandAt, Vector3 HandleTop, LeashStyle Style, LeashLook Look, float CameraDistance, long At);

/// The client-only objects that show the 3D leashes. Everything here except `Pose` runs on the framework thread.
public sealed unsafe class LeashModelActors : IDisposable
{
    public const int MaxModels = 4;
    private const float Hysteresis = 2f;
    /// A snapshot older than this means the overlay didn't lay the leash out this frame.
    private const long FreshMs = 100;
    private const long HideMs = 300;
    private const long VerifyMs = 3000;
    private const int MaxAttempts = 5;
    private const uint NoIndex = 0xFFFFFFFF;

    private enum Stage { Assigned, Drawing, Shown }

    private sealed class Actor
    {
        public required Guid PairingId;
        public required ushort ClientIndex;
        public required nint Address;
        public required string LookKey;
        public Stage Stage = Stage.Assigned;
        public long StageAt;
        public bool Hidden;
        public int LookTries;
        public nint Skeleton;
        public readonly int[] Bones = new int[LeashModelRig.AllBones.Length];
        public readonly BonePose[] Reference = new BonePose[LeashModelRig.AllBones.Length];
    }

    private readonly LeashModelLooks looks;
    private readonly Dictionary<Guid, Actor> actors = new();
    private readonly Dictionary<Guid, int> attempts = new();
    private readonly HashSet<Guid> failed = new();
    private readonly List<Guid> drop = new();
    private readonly BonePose[] desired = new BonePose[LeashModelRig.AllBones.Length];
    private readonly Vector3[] points = new Vector3[LeashRope.MaxPoints];

    private readonly PenumbraIpc penumbra;

    public LeashModelActors(LeashModelLooks looks, PenumbraIpc penumbra)
    {
        this.looks = looks;
        this.penumbra = penumbra;
    }

    /// Set when Penumbra refused the files; the service turns the 3D leash off for the session.
    public string? Fault { get; private set; }

    public bool IsShown(Guid pairingId) => actors.TryGetValue(pairingId, out var actor) && actor.Stage == Stage.Shown && !actor.Hidden;

    public int Count => actors.Count;

    public void Update(IReadOnlyDictionary<Guid, LeashModelSnapshot> snapshots, long now)
    {
        // Nearest to the camera first; leashes already shown get a head start so two at similar distances don't swap.
        var wanted = snapshots.Values
            .Where(s => now - s.At <= HideMs && !failed.Contains(s.PairingId))
            .OrderBy(s => s.CameraDistance - (actors.ContainsKey(s.PairingId) ? Hysteresis : 0f))
            .Take(MaxModels)
            .ToDictionary(s => s.PairingId);

        drop.Clear();
        foreach (var (id, actor) in actors)
            if (!wanted.TryGetValue(id, out var s) || looks.KeyFor(s.Style, s.Look) != actor.LookKey || Native(actor) == null)
                drop.Add(id);
        foreach (var id in drop) Remove(id);

        foreach (var snapshot in wanted.Values)
        {
            if (!actors.TryGetValue(snapshot.PairingId, out var actor))
            {
                if (Create(snapshot, now) is not { } made) continue;
                actor = made;
            }
            Advance(actor, snapshot, now);
        }
    }

    private Actor? Create(LeashModelSnapshot snapshot, long now)
    {
        if (Fault is not null || Plugin.ObjectTable.LocalPlayer is not { } me) return null;
        Guid? collection = null;
        if (looks.ForAllKey is null)
        {
            collection = looks.CollectionFor(snapshot.Style, snapshot.Look);
            if (collection is null && !ForAll(snapshot)) return null;
        }

        var manager = ClientObjectManager.Instance();
        var index = manager->CreateBattleCharacter(NoIndex, 0);
        if (index == NoIndex) return null; // No free slot right now; tried again next frame.
        var chara = manager->GetObjectByIndex((ushort)index);
        if (chara == null) return null;

        // Set up from the local player rather than left blank: the game expects a set-up character.
        chara->CharacterSetup.CopyFromCharacter((Character*)me.Address, CharacterSetupContainer.CopyFlags.Position);
        ForgetCopied(chara);
        Nameless(chara);
        SetLook(chara);
        var middle = Middle(snapshot);
        chara->GameObject.SetPosition(middle.X, middle.Y, middle.Z);
        var objectIndex = chara->GameObject.ObjectIndex;
        // Otherwise Penumbra shows it with the local player's mods, and an assignment to it would land on them.
        penumbra.TrySetCutsceneParent(objectIndex, -1);

        var actor = new Actor
        {
            PairingId = snapshot.PairingId, ClientIndex = (ushort)index, Address = (nint)chara,
            LookKey = looks.KeyFor(snapshot.Style, snapshot.Look), StageAt = now,
        };
        actors[snapshot.PairingId] = actor;
        if (collection is { } own)
        {
            var result = penumbra.TryAssignTemporaryCollection(own, objectIndex);
            if (result != PenumbraApiEc.Success)
            {
                Plugin.Log.Information($"[leash-model] Penumbra didn't assign the leash object its files ({result?.ToString() ?? "unreachable"}).");
                if (!ForAll(snapshot))
                {
                    Remove(snapshot.PairingId);
                    return null;
                }
                actor.LookKey = looks.KeyFor(snapshot.Style, snapshot.Look);
            }
        }
        Plugin.Log.Debug($"[leash-model] leash object {objectIndex} made");
        return actor;
    }

    private bool ForAll(LeashModelSnapshot snapshot)
    {
        if (looks.UseForAll(snapshot.Style, snapshot.Look)) return true;
        Fault = "Penumbra didn't take the leash files";
        return false;
    }

    private void Advance(Actor actor, LeashModelSnapshot snapshot, long now)
    {
        var chara = Native(actor);
        if (chara == null) return;
        var middle = Middle(snapshot);
        chara->GameObject.SetPosition(middle.X, middle.Y, middle.Z);

        switch (actor.Stage)
        {
            case Stage.Assigned:
                // Again just before drawing: the game can put the copied look back in between.
                SetLook(chara);
                chara->GameObject.EnableDraw();
                actor.Stage = Stage.Drawing;
                actor.StageAt = now;
                return;
            case Stage.Drawing:
                if (chara->ModelContainer.ModelCharaId != LeashModelRig.ModelCharaId)
                {
                    chara->GameObject.DisableDraw();
                    if (++actor.LookTries > MaxAttempts) Retry(actor.PairingId, "the leash object didn't take the model");
                    else actor.Stage = Stage.Assigned;
                    return;
                }
                if (Verify(actor, chara))
                {
                    actor.Stage = Stage.Shown;
                    attempts.Remove(actor.PairingId);
                    Plugin.Log.Debug($"[leash-model] leash object {chara->GameObject.ObjectIndex} shown");
                }
                else if (now - actor.StageAt > VerifyMs)
                {
                    // Drawn, but not with our files: every Zazel gets them, and it's made again.
                    if (looks.ForAllKey is null && ForAll(snapshot)) Remove(actor.PairingId);
                    else Retry(actor.PairingId, "the leash object didn't show the leash model");
                }
                return;
            case Stage.Shown:
                var fresh = now - snapshot.At <= FreshMs;
                if (fresh == !actor.Hidden) return;
                if (fresh) chara->GameObject.EnableDraw();
                else chara->GameObject.DisableDraw();
                actor.Hidden = !fresh;
                return;
        }
    }

    /// What it took over from the local player: statuses and status effects. A copied effect crashed the reference
    /// plugin's stand-in in a hot spring.
    private static void ForgetCopied(Character* chara)
    {
        chara->Effects.StatusEffects = default;
        var statuses = &((BattleChara*)chara)->StatusManager;
        statuses->Status.Clear();
        statuses->NumValidStatuses = 0;
    }

    /// No name over it and nothing to target; no NPC identity, so no chat bubbles or the like.
    private static void Nameless(Character* chara)
    {
        chara->NameId = 0;
        chara->EventHandlerNameId = 0;
        chara->TransformationNameId = 0;
        chara->GameObject.BaseId = 0;
        chara->GameObject.LayoutId = 0;
        chara->GameObject.TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
        chara->GameObject.Name.Clear();
    }

    /// The borrowed model and nothing else. A real race stays in the customize data: the game and Penumbra look the
    /// clan up for height, and clan 0 is past the end of their table.
    private static void SetLook(Character* chara)
    {
        chara->ModelContainer.ModelCharaId = LeashModelRig.ModelCharaId;
        chara->ModelContainer.ModelSkeletonId = 0;
        chara->DrawData.CustomizeData = default;
        var customize = (byte*)&chara->DrawData.CustomizeData;
        customize[0] = 1; customize[1] = 0; customize[2] = 1; customize[3] = 50; customize[4] = 1;
        for (var slot = 0; slot < 10; slot++) chara->DrawData.Equipment((DrawDataContainer.EquipmentSlot)slot) = default;
        for (var slot = 0; slot < 2; slot++) chara->DrawData.Weapon((DrawDataContainer.WeaponSlot)slot).ModelId = default;
    }

    /// The object really shows the borrowed skeleton: every bone we pose is in it.
    private static bool Verify(Actor actor, Character* chara)
    {
        var pose = PoseOf(chara);
        if (pose == null) return false;
        var skeleton = pose->Skeleton;
        var bones = skeleton->Bones;
        for (var k = 0; k < LeashModelRig.AllBones.Length; k++)
        {
            actor.Bones[k] = -1;
            for (var i = 0; i < bones.Length; i++)
                if (bones[i].Name.String == LeashModelRig.AllBones[k]) { actor.Bones[k] = i; break; }
            if (actor.Bones[k] < 0) return false;
        }

        // Model-space reference pose: the game skins with pose × reference⁻¹, so posing at desired × reference makes
        // the mesh land where desired puts it.
        var count = bones.Length;
        var model = new BonePose[count];
        for (var i = 0; i < count; i++)
        {
            var local = ToPose(skeleton->ReferencePose[i]);
            var parent = skeleton->ParentIndices[i];
            model[i] = parent >= 0 && parent < i ? model[parent].Then(local) : local;
        }
        for (var k = 0; k < LeashModelRig.AllBones.Length; k++) actor.Reference[k] = model[actor.Bones[k]];
        actor.Skeleton = (nint)skeleton;
        return true;
    }

    /// Called from the render hook, after animation and before the frame is drawn. Lays every shown leash's bones
    /// along its rope.
    public void Pose(IReadOnlyDictionary<Guid, LeashModelSnapshot> snapshots)
    {
        foreach (var actor in actors.Values)
        {
            if (actor.Stage != Stage.Shown || actor.Hidden || !snapshots.TryGetValue(actor.PairingId, out var snapshot)) continue;
            var chara = Native(actor);
            if (chara == null) continue;
            var pose = PoseOf(chara);
            if (pose == null || (nint)pose->Skeleton != actor.Skeleton) continue;
            var characterBase = (CharacterBase*)chara->GameObject.DrawObject;

            // The ends follow the bones they were read from, so the leash doesn't trail its holder by a frame.
            var count = snapshot.Points.Length;
            var neckMoved = BoneLocator.TryGetWorld(snapshot.Sub, BoneLocator.Neck, out var neck) ? neck - snapshot.NeckAt : Vector3.Zero;
            var handMoved = BoneLocator.TryGetWorld(snapshot.Owner, BoneLocator.RightHand, out var hand) ? hand - snapshot.HandAt : Vector3.Zero;
            for (var i = 0; i < count; i++)
                points[i] = snapshot.Points[i] + Vector3.Lerp(neckMoved, handMoved, count > 1 ? i / (count - 1f) : 1f);
            LeashModelPose.Desired(points.AsSpan(0, count), snapshot.HandleTop + handMoved, desired);

            var transform = characterBase->Skeleton->Transform;
            var root = new BonePose(new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z),
                new Quaternion(transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W),
                transform.Scale.X).Inverse();
            for (var k = 0; k < desired.Length; k++)
            {
                var bone = root.Then(desired[k]).Then(actor.Reference[k]);
                var target = pose->AccessBoneModelSpace(actor.Bones[k], hkaPose.PropagateOrNot.DontPropagate);
                if (target == null) continue;
                target->Translation.X = bone.Translation.X;
                target->Translation.Y = bone.Translation.Y;
                target->Translation.Z = bone.Translation.Z;
                target->Rotation.X = bone.Rotation.X;
                target->Rotation.Y = bone.Rotation.Y;
                target->Rotation.Z = bone.Rotation.Z;
                target->Rotation.W = bone.Rotation.W;
                target->Scale.X = target->Scale.Y = target->Scale.Z = bone.Scale;
            }
        }
    }

    public void Remove(Guid pairingId)
    {
        if (!actors.Remove(pairingId, out var actor)) return;
        var manager = ClientObjectManager.Instance();
        if (manager->GetObjectByIndex(actor.ClientIndex) == (Character*)actor.Address)
        {
            ((Character*)actor.Address)->GameObject.DisableDraw();
            manager->DeleteObjectByIndex(actor.ClientIndex, 0);
        }
    }

    public void RemoveAll()
    {
        foreach (var id in actors.Keys.ToList()) Remove(id);
    }

    /// Forget which leashes failed, so turning the setting back on tries them again.
    public void Reset()
    {
        RemoveAll();
        attempts.Clear();
        failed.Clear();
        Fault = null;
    }

    public void Dispose() => RemoveAll();

    private void Retry(Guid pairingId, string reason)
    {
        Remove(pairingId);
        var tries = attempts.GetValueOrDefault(pairingId) + 1;
        attempts[pairingId] = tries;
        if (tries < MaxAttempts) return;
        failed.Add(pairingId);
        Plugin.Log.Warning($"[leash-model] {reason} after {tries} tries - drawing that leash as a line instead.");
    }

    private Character* Native(Actor actor)
    {
        var chara = ClientObjectManager.Instance()->GetObjectByIndex(actor.ClientIndex);
        return chara == (Character*)actor.Address ? chara : null;
    }

    private static hkaPose* PoseOf(Character* chara)
    {
        var draw = chara->GameObject.DrawObject;
        if (draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if (skeleton == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        return pose == null || pose->Skeleton == null ? null : pose;
    }

    private static BonePose ToPose(FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t) =>
        new(new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
            new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), t.Scale.X);

    private static Vector3 Middle(LeashModelSnapshot snapshot) => snapshot.Points[snapshot.Points.Length / 2];
}
