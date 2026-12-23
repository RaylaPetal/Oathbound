using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;

namespace Oathbound.Plugin.Commands;

/// The Owner's moodle override, matched by name against the Sub's scanned catalog. Applies immediately.
public sealed class MoodlesCommand
{
    private readonly PluginConfig config;
    private readonly MoodlesIpc moodles;
    private readonly CatalogStore catalogStore;

    /// Every apply/remove goes through here, so removal is one status at a time and respects other holders.
    public AttachedMoodleLedger Ledger { get; }

    /// So the UI can say "found N" before anything is picked.
    public int? LastScanTotalStatuses { get; private set; }
    public MoodlesScanStatus? LastScanStatus { get; private set; }
    public string? LastScanError { get; private set; }

    public MoodlesCommand(PluginConfig config, MoodlesIpc moodles, CatalogStore catalogStore, AttachedMoodleLedger ledger)
    {
        this.config = config;
        this.moodles = moodles;
        this.catalogStore = catalogStore;
        Ledger = ledger;
        ledger.StatusesCleared += appliedCustoms.Clear;
    }

    // Moodles can drop statuses across a load screen, some time after it ends. Those Oathbound put on that were on just
    // before it are put back while it settles; one whose own timer ran out isn't in the snapshot, so it stays off.
    private static readonly TimeSpan SnapshotInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan WatchAfterLoad = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan WatchCheckInterval = TimeSpan.FromSeconds(1);

    private sealed record AppliedCustom(CustomMoodle Moodle, string Applier, DateTime? EndsAtUtc);

    /// Unlocked moodles the Owner wrote; locked ones are put back by ReassertLocks.
    private readonly Dictionary<Guid, AppliedCustom> appliedCustoms = [];
    private HashSet<Guid> activeBeforeLoad = [];
    private DateTime nextSnapshotAt;
    private bool betweenAreas;
    private DateTime? watchUntil;
    private DateTime nextWatchCheck;

    public void OnFrameworkUpdate()
    {
        Ledger.OnFrameworkUpdate();
        if (Player.Object is null)
            return;

        var now = DateTime.UtcNow;
        if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
        {
            betweenAreas = true;
            watchUntil = null;
            return;
        }
        if (betweenAreas)
        {
            betweenAreas = false;
            watchUntil = now + WatchAfterLoad;
            nextWatchCheck = now + SettleDelay;
        }
        if (watchUntil is { } until)
        {
            // The pre-load snapshot is kept until the watch ends, so a late drop is still caught.
            if (now < until)
            {
                if (now >= nextWatchCheck)
                {
                    nextWatchCheck = now + WatchCheckInterval;
                    PutBackDropped(now);
                }
                return;
            }
            watchUntil = null;
            nextSnapshotAt = now;
        }
        if (now < nextSnapshotAt)
            return;
        nextSnapshotAt = now + SnapshotInterval;
        TakeSnapshot(now);
    }

    private void TakeSnapshot(DateTime now)
    {
        foreach (var id in appliedCustoms.Where(c => c.Value.EndsAtUtc <= now).Select(c => c.Key).ToList())
            appliedCustoms.Remove(id);
        var tracked = Ledger.HeldIds.Concat(appliedCustoms.Keys).ToHashSet();
        if (tracked.Count == 0)
        {
            activeBeforeLoad = [];
            return;
        }
        if (moodles.GetActiveStatusIds() is not { } active)
            return;
        // Taken off outside a load screen (by the Sub, or Moodles' own timer): no longer ours to put back.
        foreach (var id in appliedCustoms.Keys.Where(id => !active.Contains(id)).ToList())
            appliedCustoms.Remove(id);
        tracked.IntersectWith(active);
        activeBeforeLoad = tracked;
    }

    private void PutBackDropped(DateTime now)
    {
        if (activeBeforeLoad.Count == 0 || moodles.GetActiveStatusIds() is not { } active)
            return;
        foreach (var id in activeBeforeLoad.Where(id => !active.Contains(id)).ToList())
        {
            if (Ledger.IsHeld(id))
            {
                Plugin.Log.Debug($"Held moodle {id} was dropped by a load screen - putting it back.");
                Ledger.ApplyHeld(id);
            }
            else if (appliedCustoms.TryGetValue(id, out var custom))
            {
                var remaining = custom.EndsAtUtc is { } end ? (int)Math.Ceiling((end - now).TotalSeconds) : 0;
                if (custom.EndsAtUtc is not null && remaining <= 0)
                {
                    appliedCustoms.Remove(id);
                    continue;
                }
                Plugin.Log.Debug($"Custom moodle {id} was dropped by a load screen - putting it back.");
                moodles.ApplyData(WithSeconds(custom.Moodle, remaining), custom.Applier);
            }
        }
    }

    private static CustomMoodle WithSeconds(CustomMoodle moodle, int seconds) => new()
    {
        Id = moodle.Id, IconId = moodle.IconId, Kind = moodle.Kind, Seconds = seconds, Title = moodle.Title, Description = moodle.Description,
    };

    /// Individual statuses, not presets, so the Owner can command a single status.
    public void Rescan()
    {
        var result = moodles.GetOwnStatuses();
        LastScanStatus = result.Status;
        LastScanError = result.Error;
        if (result.Status != MoodlesScanStatus.Success)
            return;

        LastScanTotalStatuses = result.Statuses.Count;
        config.MoodlesMapping.LocalCatalog = result.Statuses
            .Select(s => new MoodlesStatusEntry { StatusId = s.Id.ToString(), Name = s.Name })
            .ToDictionary(e => e.StatusId);
        catalogStore.Save(config);
        if (!config.CatalogScans.Moodles)
        {
            config.CatalogScans.Moodles = true;
            config.Save();
        }
    }

    /// Case-insensitive; the Owner only knows status names. The Owner's moodle stays locked: put back if removed,
    /// kept through the Sub's clear word, until its timer runs out or the Owner removes it.
    public bool ForceApply(string statusName, DateTime? expiresAtUtc = null, Guid? byPairingId = null)
    {
        if (!TryResolveStatusId(statusName, out var statusId) || !Ledger.Hold(AttachedMoodleLedger.LockSource(statusId), statusId))
            return false;
        // The lock's hold replaces a plain one from an earlier apply.
        Ledger.Release(AttachedMoodleLedger.ManualSource(statusId));
        UpsertLock(new MoodleLock
        {
            StatusId = statusId,
            Name = config.MoodlesMapping.LocalCatalog.GetValueOrDefault(statusId.ToString())?.Name ?? statusName,
            ByPairingId = byPairingId,
            ExpiresAtUtc = expiresAtUtc,
        });
        return true;
    }

    /// A status name or a `"name" #hash` selector.
    public bool TryResolveStatusId(string statusName, out Guid statusId)
    {
        statusId = Guid.Empty;
        if (CommandSelector.TryRead(statusName, out var selector, out var tail) && tail.Length == 0) statusName = selector;
        var entry = CommandSelector.ResolveMoodle(config.MoodlesMapping.LocalCatalog.Values, statusName);
        return entry is not null && Guid.TryParse(entry.StatusId, out statusId);
    }

    /// The Owner's `moodle clear`: ends every lock, then keeps only what an outfit, restraint, leash or collar holds.
    public bool ForceClear()
    {
        EndAllLocks();
        return Ledger.ClearUnheld();
    }

    /// The Sub's clear word. Locked moodles stay: held ones survive in the ledger, written ones are put straight back.
    public bool Clear()
    {
        var cleared = Ledger.ClearUnheld();
        foreach (var locked in config.OwnerLocks.Moodles.Where(l => l.Custom is not null))
            moodles.ApplyData(locked.Custom!, locked.Applier);
        return cleared;
    }

    /// Applied from its data and never in the ledger. Without `locked` nothing puts it back once the Sub removes it.
    public LocalTestResult ApplyCustom(CustomMoodle moodle, string applier, bool locked = false, DateTime? expiresAtUtc = null, Guid? byPairingId = null)
    {
        if (moodles.ApplyData(moodle, applier) is { } problem)
            return LocalTestResult.Fail(problem);
        if (locked)
        {
            appliedCustoms.Remove(moodle.Id);
            UpsertLock(new MoodleLock { StatusId = moodle.Id, Name = MoodlesTextFormat.StripMarkup(moodle.Title), Custom = moodle, Applier = applier, ByPairingId = byPairingId, ExpiresAtUtc = expiresAtUtc });
        }
        else
        {
            appliedCustoms[moodle.Id] = new AppliedCustom(moodle, applier, moodle.Seconds > 0 ? DateTime.UtcNow.AddSeconds(moodle.Seconds) : null);
            activeBeforeLoad.Add(moodle.Id);
            DropLock(moodle.Id);
        }
        return LocalTestResult.Ok($"Custom moodle \"{MoodlesTextFormat.StripMarkup(moodle.Title)}\" applied.");
    }

    public bool RemoveCustom(Guid id)
    {
        appliedCustoms.Remove(id);
        DropLock(id);
        return moodles.RemoveStatus(id);
    }

    /// The Owner's `moodle remove "<name>"`: ends that moodle's lock and takes it off unless something else holds it.
    public bool Remove(string statusName)
    {
        var name = CommandSelector.TryRead(statusName, out var selector, out var tail) && tail.Length == 0 ? selector : statusName.Trim();
        var locked = config.OwnerLocks.Moodles.FirstOrDefault(l => string.Equals(MoodlesTextFormat.StripMarkup(l.Name), MoodlesTextFormat.StripMarkup(name), StringComparison.OrdinalIgnoreCase));
        if (locked is not null)
        {
            EndLock(locked);
            return true;
        }
        if (!TryResolveStatusId(statusName, out var statusId))
            return false;
        Ledger.Release(AttachedMoodleLedger.ManualSource(statusId));
        return Ledger.IsHeld(statusId) || moodles.RemoveStatus(statusId);
    }

    public void EndLock(MoodleLock locked)
    {
        config.OwnerLocks.Moodles.Remove(locked);
        config.Save();
        if (locked.Custom is not null)
            moodles.RemoveStatus(locked.StatusId);
        else
            Ledger.Release(AttachedMoodleLedger.LockSource(locked.StatusId));
    }

    public void EndAllLocks()
    {
        foreach (var locked in config.OwnerLocks.Moodles.ToList())
            EndLock(locked);
    }

    /// Puts back any locked moodle that's gone from the Sub, whoever took it off.
    public void ReassertLocks()
    {
        if (config.OwnerLocks.Moodles.Count == 0 || moodles.GetActiveStatusIds() is not { } active)
            return;
        foreach (var locked in config.OwnerLocks.Moodles.Where(l => !active.Contains(l.StatusId)))
        {
            Plugin.Log.Debug($"Locked moodle \"{locked.Name}\" was removed - putting it back.");
            if (locked.Custom is { } custom)
                moodles.ApplyData(custom, locked.Applier);
            else
                Ledger.Hold(AttachedMoodleLedger.LockSource(locked.StatusId), locked.StatusId);
        }
    }

    private void UpsertLock(MoodleLock locked)
    {
        config.OwnerLocks.Moodles.RemoveAll(l => l.StatusId == locked.StatusId);
        config.OwnerLocks.Moodles.Add(locked);
        config.Save();
    }

    private void DropLock(Guid statusId)
    {
        if (config.OwnerLocks.Moodles.RemoveAll(l => l.StatusId == statusId) > 0)
            config.Save();
    }

    /// Both the Moodles permission and the Sub's opt-in to moodles their Owner writes.
    public bool CustomAllowed => config.Permissions.Moodles && config.Permissions.OwnerWrittenMoodles;

    /// Raised when the built-in moodles are turned on, so each active state re-picks its moodle.
    public event Action? BuiltinMoodlesEnabled;

    public void SetUseBuiltinMoodles(bool use)
    {
        if (config.UseBuiltinMoodles == use)
            return;
        config.UseBuiltinMoodles = use;
        config.Save();
        if (use)
            BuiltinMoodlesEnabled?.Invoke();
        else
            Ledger.ReleaseBuiltins();
    }

    /// Null when the built-in moodles are off.
    public Guid? BuiltinId(BuiltinMoodleKind kind) => config.UseBuiltinMoodles ? BuiltinMoodles.IdOf(kind) : null;

    /// The Owner's `moodle:` override when allowed and found, else the Sub's default, else Oathbound's own `builtin`
    /// when turned on; with none, releases `source`. The Sub's default needs no Moodles permission - the action
    /// itself was already gated.
    public void HoldAttached(string source, AttachedMoodleRef? subDefault, string? ownerOverride, BuiltinMoodleKind? builtin = null)
    {
        Guid? statusId = null;
        if (!string.IsNullOrWhiteSpace(ownerOverride))
        {
            if (!config.Permissions.Moodles)
                Plugin.Log.Information($"Attached moodle override \"{ownerOverride}\" ignored for {source}: Moodles permission is off.");
            else if (TryResolveStatusId(ownerOverride, out var overrideId))
                statusId = overrideId;
            else
                Plugin.Log.Warning($"Attached moodle override \"{ownerOverride}\" for {source} matched no Moodles status - using the default.");
        }

        if (statusId is null && subDefault is { } fallback && fallback.StatusId != Guid.Empty)
            statusId = fallback.StatusId;

        if (statusId is null && builtin is { } kind)
            statusId = BuiltinId(kind);

        if (statusId is { } id)
            Ledger.Hold(source, id);
        else
            Ledger.Release(source);
    }

    /// By StatusId first, then by name, so an alias survives a rescan that renamed its status.
    public bool Apply(MoodlesAliasDefinition alias)
    {
        if (!string.IsNullOrEmpty(alias.StatusId) && config.MoodlesMapping.LocalCatalog.TryGetValue(alias.StatusId, out var exact))
            return Guid.TryParse(exact.StatusId, out var statusId) && Ledger.Hold(AttachedMoodleLedger.ManualSource(statusId), statusId);

        // A Sub's alias is never a lock.
        return TryResolveStatusId(alias.StatusName, out var byName) && Ledger.Hold(AttachedMoodleLedger.ManualSource(byName), byName);
    }

    public IReadOnlyList<string> ExportNames() =>
        config.MoodlesMapping.LocalCatalog.Values.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
}
