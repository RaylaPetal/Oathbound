using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;

namespace Oathbound.Plugin.Safety;

/// Which source holds which Moodles status, so a status is only removed once nothing else holds it. Source keys:
/// outfit, restraint:<deviceId>, follow, collar, cage, manual:<statusId>, lock:<statusId> (the Owner's locked moodles). Persisted so a moodle whose source didn't survive
/// a reload can still be removed.
public sealed class AttachedMoodleLedger
{
    public const string OutfitSource = "outfit";
    public const string FollowSource = "follow";
    public const string CollarSource = "collar";
    public const string CageSource = "cage";
    public const string RestraintPrefix = "restraint:";
    private const string ManualPrefix = "manual:";
    public const string LockPrefix = "lock:";

    private readonly PluginConfig config;
    private readonly MoodlesIpc moodles;
    private bool reconciledAfterLoad;

    // Moodles can drop statuses across a load screen. Held ones seen on just before it are put back after; one whose
    // own timer ran out isn't in the snapshot, so it stays off.
    private static readonly TimeSpan SnapshotInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(1.5);
    private HashSet<Guid> activeBeforeLoad = [];
    private DateTime nextSnapshotAt;
    private bool wasBetweenAreas;
    private DateTime? loadedAt;

    public AttachedMoodleLedger(PluginConfig config, MoodlesIpc moodles)
    {
        this.config = config;
        this.moodles = moodles;
    }

    private Dictionary<string, Guid> Holds => config.AttachedMoodleHolds;

    public static string RestraintSource(string deviceId) => RestraintPrefix + deviceId;
    public static string ManualSource(Guid statusId) => ManualPrefix + statusId;
    public static string LockSource(Guid statusId) => LockPrefix + statusId;

    public bool IsHeld(Guid statusId) => Holds.ContainsValue(statusId);

    public bool HoldsSource(string source) => Holds.ContainsKey(source);

    /// Re-holding re-applies (the collar's reassertion); holding a different status releases the previous one.
    /// False, recording nothing, if Moodles couldn't apply it.
    public bool Hold(string source, Guid statusId)
    {
        if (Holds.TryGetValue(source, out var previous) && previous != statusId)
            Release(source);

        if (!ApplyHeld(statusId))
            return false;

        if (!Holds.TryGetValue(source, out var existing) || existing != statusId)
        {
            Holds[source] = statusId;
            config.Save();
        }
        return true;
    }

    /// Re-applies a held status Moodles may have dropped. False if `source` holds nothing.
    public bool Reassert(string source) => Holds.TryGetValue(source, out var statusId) && ApplyHeld(statusId);

    /// Built-ins aren't in the Sub's library, so they go on from their data.
    private bool ApplyHeld(Guid statusId) =>
        BuiltinMoodles.IsBuiltin(statusId) ? moodles.ApplyBuiltin(statusId) : moodles.ApplyStatus(statusId);

    /// Releases every source holding one of Oathbound's own moodles.
    public void ReleaseBuiltins()
    {
        foreach (var source in Holds.Where(h => BuiltinMoodles.IsBuiltin(h.Value)).Select(h => h.Key).ToList())
            Release(source);
    }

    /// Removes the status only if no other source still holds it.
    public bool Release(string source)
    {
        if (!Holds.Remove(source, out var statusId))
            return false;

        config.Save();
        if (!Holds.ContainsValue(statusId))
            moodles.RemoveStatus(statusId);
        return true;
    }

    public void ReleaseAllWithPrefix(string prefix)
    {
        foreach (var source in Holds.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            Release(source);
    }

    /// Clear-then-reapply, since listing the Sub's current statuses would mean mirroring Moodles' huge tuple.
    /// Re-applied moodles get their duration reset.
    public bool ClearUnheld()
    {
        foreach (var source in Holds.Keys.Where(k => k.StartsWith(ManualPrefix, StringComparison.Ordinal)).ToList())
            Holds.Remove(source);
        config.Save();

        if (!moodles.ClearStatus())
            return false;

        foreach (var statusId in Holds.Values.Distinct().ToList())
            ApplyHeld(statusId);
        return true;
    }

    /// Everything goes except the collar's, which is re-applied.
    public bool ClearAllExceptCollar()
    {
        foreach (var source in Holds.Keys.Where(k => k != CollarSource).ToList())
            Holds.Remove(source);
        config.Save();

        if (!moodles.ClearStatus())
            return false;

        if (Holds.TryGetValue(CollarSource, out var collarStatus))
            ApplyHeld(collarStatus);
        return true;
    }

    public void ClearAllForPanic()
    {
        Holds.Clear();
        config.Save();
        moodles.ClearStatus();
    }

    /// Restraint and leash holds don't survive a reload, so their moodles are removed once the player exists.
    public void OnFrameworkUpdate()
    {
        if (Player.Object is null)
            return;

        if (!reconciledAfterLoad)
        {
            reconciledAfterLoad = true;
            ReleaseAllWithPrefix(RestraintPrefix);
            Release(FollowSource);
            RemoveUnheldBuiltins();
        }

        ReassertAfterLoadScreen();
    }

    private void ReassertAfterLoadScreen()
    {
        var now = DateTime.UtcNow;
        if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
        {
            wasBetweenAreas = true;
            loadedAt = null;
            return;
        }
        if (wasBetweenAreas)
        {
            loadedAt ??= now;
            if (now - loadedAt.Value < SettleDelay)
                return;
            wasBetweenAreas = false;
            loadedAt = null;
            if (Holds.Count > 0 && moodles.GetActiveStatusIds() is { } active)
            {
                foreach (var statusId in Holds.Values.Distinct().Where(id => activeBeforeLoad.Contains(id) && !active.Contains(id)).ToList())
                {
                    Plugin.Log.Debug($"Held moodle {statusId} was dropped by a load screen - putting it back.");
                    ApplyHeld(statusId);
                }
            }
            nextSnapshotAt = now;
        }
        if (now < nextSnapshotAt)
            return;
        nextSnapshotAt = now + SnapshotInterval;
        activeBeforeLoad = Holds.Count == 0 ? [] : moodles.GetActiveStatusIds() ?? activeBeforeLoad;
    }

    /// Built-ins left from an earlier session, such as after a crash. Never touches any other moodle.
    private void RemoveUnheldBuiltins()
    {
        if (moodles.GetActiveStatusIds() is not { } active)
            return;
        foreach (var id in BuiltinMoodles.AllIds.Where(id => active.Contains(id) && !Holds.ContainsValue(id)))
            moodles.RemoveStatus(id);
    }
}
