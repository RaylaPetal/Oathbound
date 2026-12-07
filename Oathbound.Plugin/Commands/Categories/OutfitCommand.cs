using System;
using System.Collections.Generic;
using System.Linq;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;
using Glamourer.Api.Enums;

namespace Oathbound.Plugin.Commands;

public enum StripResult
{
    Stripped,
    Unavailable,
    AlreadyStripped,
    HeldBy,
    Failed,
    AlreadyEmpty,
}

/// Alias-triggered outfit changes plus the Owner's force-apply, which locks out the Sub's own aliases until released.
/// Locking only locks the slots the design changes.
public sealed class OutfitCommand
{
    private const string Owner = "Outfit";

    /// Restraints may take over slots this owner holds.
    public const string SlotLockOwner = Owner;

    /// The Owner's strips, a separate owner so an outfit apply (which drops the "Outfit" locks) never ends them, and so
    /// a strip over a locked outfit sets the outfit's piece aside instead of replacing it. Must not start with "Outfit:".
    public const string StripOwner = "OutfitStrip";

    private readonly PluginConfig config;
    private readonly GlamourerIpc glamourer;
    private readonly SlotLockManager slotLocks;
    private readonly SubRuntimeState runtimeState;
    private readonly MoodlesCommand moodles;

    /// The pairing whose Owner's command (or rulebook) is being run; set by ChatCommandListener around dispatch.
    public Guid? CommandSourcePairingId { get; set; }

    /// (pairing, design id, design name) after an apply that came from that pairing's Owner.
    public event Action<Guid, Guid, string>? OwnerDesignApplied;

    /// The Owner's revert all took every outfit off.
    public event Action? RevertedToBase;

    /// Before the allowlist filter.
    public int? LastScanTotalDesigns { get; private set; }

    /// Null on success.
    public string? LastScanError { get; private set; }

    public OutfitCommand(PluginConfig config, GlamourerIpc glamourer, SlotLockManager slotLocks, SubRuntimeState runtimeState, MoodlesCommand moodles)
    {
        this.config = config;
        this.glamourer = glamourer;
        this.slotLocks = slotLocks;
        this.runtimeState = runtimeState;
        this.moodles = moodles;
        PruneStripRecords();
    }

    public (bool Success, string? Reason) Apply(OutfitAliasDefinition alias)
    {
        if (runtimeState.OutfitForceLocked)
            return (false, "the outfit is currently force-locked by your Owner.");

        var result = ApplyDesign(alias.DesignId, alias.DesignName, alias.Locked, alias.AttachedMoodle, moodleOverride: null);
        if (result.Success)
            runtimeState.OutfitName = alias.DesignName;
        return result;
    }

    /// Also clears the outfit's attached moodle even when nothing was locked. Never changes the look.
    public bool Unlock()
    {
        if (runtimeState.OutfitForceLocked)
            return false;

        var hadStrips = slotLocks.DropLock(StripOwner, promote: false);
        var hadLock = slotLocks.DropLock(Owner);
        var hadMoodle = moodles.Ledger.Release(AttachedMoodleLedger.OutfitSource);
        return hadStrips || hadLock || hadMoodle;
    }

    /// The Owner only knows the design's name. The default moodle comes from the first alias for this design that has one.
    /// `lockOutfit` false is `outfit wear`: nothing is locked, unless it has a timer. `replaceStrips` ends the strips on
    /// the slots the design changes, so the design shows there.
    public (bool Success, string? Reason) ForceApply(string designName, string? moodleOverride = null, bool lockOutfit = true, DateTime? expiresAtUtc = null, bool replaceStrips = true)
    {
        lockOutfit |= expiresAtUtc is not null;
        var design = config.WardrobeMapping.LocalDesigns.Values
            .FirstOrDefault(d => string.Equals(d.Name, designName, StringComparison.OrdinalIgnoreCase));
        if (design is null)
            return (false, $"no wardrobe design named \"{designName}\" in your Sub's scanned catalog.");

        var aliasMoodle = config.Aliases.Outfits.FirstOrDefault(a => a.DesignId == design.DesignId && a.AttachedMoodle is not null)?.AttachedMoodle;
        if (replaceStrips)
            ReleaseStripsOn(glamourer.GetDesignEquipSlots(design.DesignId));
        var (success, reason) = ApplyDesign(design.DesignId, designName, lockOutfit, aliasMoodle, moodleOverride);
        if (!success)
            return (false, reason);

        runtimeState.OutfitForceLocked = lockOutfit;
        runtimeState.OutfitName = designName;
        config.OwnerLocks.Outfit = lockOutfit
            ? new OutfitLock { DesignName = designName, ByPairingId = CommandSourcePairingId, ExpiresAtUtc = expiresAtUtc }
            : null;
        config.Save();
        return (true, null);
    }

    /// The Owner's `revert all`: every slot an outfit changed gets back what it showed before the first outfit, slot by
    /// slot; a slot a restraint or the collar still locks keeps its piece. The caller releases restraints first.
    /// Strips are left alone; `revert all` ends them separately with ReleaseStrips.
    public bool RevertToBase()
    {
        RevertedToBase?.Invoke();
        ForceUnlock(includeStrips: false);
        runtimeState.OutfitName = null;
        var reverted = slotLocks.Release(Owner);
        slotLocks.VerifySoon();
        return reverted;
    }

    /// The Sub's "Put it back on": the same design again, leaving locks and the attached moodle as they are; any slot
    /// another lock holds (a restraint, the collar) is put back by enforcement.
    public bool Reapply(Guid designId)
    {
        if (glamourer.ApplyDesign(designId) != GlamourerApiEc.Success)
            return false;
        slotLocks.VerifySoon();
        return true;
    }

    /// Ends the lock only; the outfit stays on. `includeStrips` also ends the hold on stripped slots, which keep
    /// showing nothing until the Sub puts something on.
    public bool ForceUnlock(bool includeStrips = true)
    {
        // Before the outfit's own locks, so the outfit piece set aside under a strip is dropped rather than shown again.
        var hadStrips = includeStrips && slotLocks.DropLock(StripOwner, promote: false);
        var hadLock = slotLocks.DropLock(Owner);
        runtimeState.OutfitForceLocked = false;
        if (config.OwnerLocks.Outfit is not null)
        {
            config.OwnerLocks.Outfit = null;
            config.Save();
        }
        var hadMoodle = moodles.Ledger.Release(AttachedMoodleLedger.OutfitSource);
        return hadStrips || hadLock || hadMoodle;
    }

    /// A timed lock ran out: unlike the Owner's unlock, the punishment outfit and every strip come off too.
    public void ExpireLock()
    {
        Plugin.Log.Information($"Timed outfit lock on \"{config.OwnerLocks.Outfit?.DesignName}\" expired - reverting.");
        RevertToBase();
        ReleaseStrips();
    }

    /// Slots held stripped right now, including one a restraint or the collar covers for the moment.
    public IReadOnlyList<ApiEquipSlot> StrippedSlots =>
        GearSlots.Strippable.Where(s => slotLocks.LockOwner(s) == StripOwner || slotLocks.SetAsideOwner(s) == StripOwner).ToList();

    public (StripResult Result, string? Detail) Strip(ApiEquipSlot slot)
    {
        if (!glamourer.IsAvailable)
            return (StripResult.Unavailable, null);
        var lockOwner = slotLocks.LockOwner(slot);
        if (lockOwner == StripOwner || slotLocks.SetAsideOwner(slot) == StripOwner)
            return (StripResult.AlreadyStripped, null);
        if (lockOwner is not null && lockOwner != Owner)
            return (StripResult.HeldBy, lockOwner);
        if (glamourer.GetEquipSlotValue(slot) is not { } worn)
            return (StripResult.Failed, "Glamourer couldn't report what the slot shows.");
        if (GearSlots.IsNothing(slot, worn.ItemId))
            return (StripResult.AlreadyEmpty, null);
        // Left over from a strip an unlock ended: the Sub may have dressed since, and a dress must put that back instead.
        if (slotLocks.ClaimedSlots(StripOwner).Contains(slot))
            slotLocks.ForgetClaim(StripOwner, [slot]);
        var nothing = new Dictionary<ApiEquipSlot, SlotLockValue> { [slot] = new(GearSlots.NothingId(slot), 0, 0) };
        if (!slotLocks.TryLock(StripOwner, nothing, [Owner]))
            return (StripResult.Failed, "Glamourer couldn't take the piece off.");

        config.OwnerLocks.OutfitStrips.RemoveAll(r => r.Slot == slot);
        config.OwnerLocks.OutfitStrips.Add(new OutfitStripRecord { Slot = slot, ByPairingId = CommandSourcePairingId });
        config.Save();
        slotLocks.VerifySoon();
        return (StripResult.Stripped, null);
    }

    /// Ends the strip on `slot` (null: every strip) and puts back what it showed before; false if nothing was stripped.
    /// Under a restraint or the collar, the earlier piece comes back when that lock ends.
    public bool Dress(ApiEquipSlot? slot)
    {
        var slots = slotLocks.HeldSlots(StripOwner).Where(s => slot is null || s == slot).ToList();
        if (slots.Count == 0)
            return false;
        slotLocks.ReleaseSlots(StripOwner, slots);
        PruneStripRecords();
        slotLocks.VerifySoon();
        return true;
    }

    /// Ends every strip and puts back what each slot showed before it.
    public bool ReleaseStrips()
    {
        var released = slotLocks.Release(StripOwner);
        PruneStripRecords();
        return released;
    }

    /// Ends the strips a pairing that is gone made; strips from no pairing (a local test) stay until released.
    public void ReleaseStripsWhere(Func<Guid, bool> pairingGone)
    {
        var slots = config.OwnerLocks.OutfitStrips.Where(r => r.ByPairingId is { } id && pairingGone(id)).Select(r => r.Slot).ToList();
        if (slots.Count == 0)
            return;
        Plugin.Log.Information($"Outfit strips on {string.Join(", ", slots)} ended: the pairing that made them is gone.");
        slotLocks.ReleaseSlots(StripOwner, slots);
        config.OwnerLocks.OutfitStrips.RemoveAll(r => slots.Contains(r.Slot));
        config.Save();
        PruneStripRecords();
    }

    private void ReleaseStripsOn(IEnumerable<ApiEquipSlot> slots)
    {
        var covered = slotLocks.HeldSlots(StripOwner).Intersect(slots).ToList();
        if (covered.Count == 0)
            return;
        slotLocks.ReleaseSlots(StripOwner, covered);
        PruneStripRecords();
    }

    /// A record outlives its strip only after something ended it outside this class (panic, an older version).
    private void PruneStripRecords()
    {
        var held = slotLocks.HeldSlots(StripOwner);
        if (config.OwnerLocks.OutfitStrips.RemoveAll(r => !held.Contains(r.Slot)) > 0)
            config.Save();
    }

    /// A slot already locked by another owner (e.g. the collar's Neck) is restored right after the apply, so it never
    /// visibly changes; every other slot the design changes applies and locks normally.
    private (bool Success, string? Reason) ApplyDesign(Guid designId, string designName, bool locked, AttachedMoodleRef? defaultMoodle, string? moodleOverride)
    {
        // Drop the previous outfit's locks first, so enforcement doesn't snap back to the old pieces.
        slotLocks.DropLock(Owner);

        var slots = glamourer.GetDesignEquipSlots(designId);
        var conflicts = slotLocks.ConflictingLocks(slots, Owner);

        // Before the design changes anything, so each slot remembers what the Sub wore there.
        var newlyClaimed = slots.Except(slotLocks.ClaimedSlots(Owner)).ToHashSet();
        if (!slotLocks.Claim(Owner, slots))
            return (false, "Glamourer couldn't report what your gear slots show, so the outfit wasn't put on.");

        var ec = glamourer.ApplyDesign(designId);
        if (ec != GlamourerApiEc.Success)
        {
            slotLocks.ReleaseClaim(Owner, newlyClaimed);
            var reason = $"Glamourer refused the apply: {ec}.";
            Plugin.Log.Warning($"Outfit apply failed for \"{designName}\": {reason}");
            return (false, reason);
        }

        // This one's moodle replaces the previous outfit's, or clears it.
        moodles.HoldAttached(AttachedMoodleLedger.OutfitSource, defaultMoodle, moodleOverride);
        if (CommandSourcePairingId is { } sourcePairingId)
            OwnerDesignApplied?.Invoke(sourcePairingId, designId, designName);

        foreach (var (slot, _) in conflicts)
        {
            // A slot a restraint or the collar locks keeps its piece; this outfit's piece is set aside for when it comes off.
            if (glamourer.GetEquipSlotValue(slot) is { } designPiece)
                slotLocks.SetAsideUnder(slot, Owner, new SlotLockValue(designPiece.ItemId, designPiece.Stain, designPiece.Stain2), relock: locked);
            if (slotLocks.GetLockedValue(slot) is { } existingLock)
                glamourer.SetItemOnce(slot, existingLock.ItemId, [existingLock.Stain, existingLock.Stain2]);
        }

        if (!locked || slots.Count == 0)
            return (true, null);

        var toLock = new Dictionary<ApiEquipSlot, SlotLockValue>();
        foreach (var slot in slots.Except(conflicts.Select(c => c.Slot)))
        {
            if (glamourer.GetEquipSlotValue(slot) is { } value)
                toLock[slot] = new SlotLockValue(value.ItemId, value.Stain, value.Stain2);
        }

        if (toLock.Count > 0 && !slotLocks.TryRegisterAlreadyApplied(Owner, toLock))
            return (false, "the design applied visually, but locking its slots afterward failed unexpectedly.");

        if (conflicts.Count == 0)
            return (true, null);

        var skipped = string.Join(", ", conflicts.Select(c => $"{c.Slot} (kept {c.Owner}'s)"));
        return (true, $"Skipped {skipped} - already locked by something else.");
    }

    /// An empty folder scope includes all designs.
    public void Rescan()
    {
        // An unavailable Glamourer throws here, before anything is touched, so the previous catalog survives.
        IReadOnlyList<GlamourerDesign> allDesigns;
        try
        {
            allDesigns = glamourer.GetDesigns();
        }
        catch (Exception ex)
        {
            LastScanError = "Glamourer is not available - kept the previously scanned designs.";
            Plugin.Log.Warning(ex, "Wardrobe rescan skipped: Glamourer IPC unavailable.");
            return;
        }
        LastScanError = null;
        LastScanTotalDesigns = allDesigns.Count;

        var allowlist = config.WardrobeFolderAllowlist;
        var matched = allowlist.Count == 0
            ? allDesigns
            : allDesigns.Where(d => allowlist.Any(folder => IsUnderFolder(d.FullPath, folder))).ToList();

        var entries = matched.Select(d => new WardrobeDesignEntry { DesignId = d.Id, Name = d.DisplayName });
        config.WardrobeMapping.LocalDesigns = entries.ToDictionary(e => e.DesignId);
        config.CatalogScans.Wardrobe = true;
        config.Save();
    }

    private static bool IsUnderFolder(string fullPath, string folder) =>
        fullPath.StartsWith(folder.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> ExportNames() =>
        config.WardrobeMapping.LocalDesigns.Values.Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
}
