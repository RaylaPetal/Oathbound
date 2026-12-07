using System;
using System.Collections.Generic;
using System.Linq;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Safety;
using Glamourer.Api.Enums;

namespace Oathbound.Plugin.Commands;

/// The Sub's collar presets (Neck item and/or left ring each), one applied at pairing acceptance or by an Owner's
/// `collar lock`. A preset's pieces lock under one SlotLockManager owner, so they're applied and released together.
public sealed class CollarCommand
{
    /// PanicHandler keeps this owner's lock through panic.
    public const string Owner = "Collar";

    /// Timer-based rather than a Moodles change event.
    private const long MoodleReassertIntervalMs = 10_000;

    private readonly PluginConfig config;
    private readonly SlotLockManager slotLocks;
    private readonly SubRuntimeState runtimeState;
    private readonly MoodlesCommand moodles;

    private long nextMoodleReassertTicks;

    /// How often a locked collar whose lock isn't held (after a restart, or while Glamourer is down) is retried.
    private const long RestoreRetryMs = 5_000;
    private long nextRestoreTicks;

    public CollarCommand(PluginConfig config, SlotLockManager slotLocks, SubRuntimeState runtimeState, MoodlesCommand moodles)
    {
        this.config = config;
        this.slotLocks = slotLocks;
        this.runtimeState = runtimeState;
        this.moodles = moodles;
    }

    /// Re-applies the assigned Moodle while the owning pairing is paired, locked or not, so removing it doesn't stick.
    public void OnFrameworkUpdate()
    {
        var owningPairing = config.CollarOwningPairingId is { } id ? config.FindPairingById(id) : null;
        if (owningPairing is not { IsPaired: true } || !config.Permissions.Collar)
            return;

        RestoreLockIfNeeded(owningPairing.Id);
        if (EffectiveMoodleId is null)
            return;

        var now = Environment.TickCount64;
        if (now < nextMoodleReassertTicks)
            return;

        ApplyAssignedMoodle();
    }

    /// The slot lock lives in memory only, so a restart or reload would otherwise leave a locked collar unenforced.
    private void RestoreLockIfNeeded(Guid pairingId)
    {
        if (!runtimeState.CollarForceLocked || slotLocks.HasLock(Owner) || !Plugin.ClientState.IsLoggedIn)
            return;
        var now = Environment.TickCount64;
        if (now < nextRestoreTicks)
            return;
        nextRestoreTicks = now + RestoreRetryMs;
        if (config.Collars.Find(config.CollarLockedPresetId) is { } locked && Lock(pairingId, locked))
            Plugin.Log.Information("Collar lock restored.");
    }

    /// The locked preset, else the one the owning pairing would get; it stays assigned after an unlock.
    public CollarPreset? CurrentPreset =>
        config.Collars.Find(config.CollarLockedPresetId)
        ?? (config.CollarOwningPairingId is { } id ? DefaultFor(id) : null);

    public CollarPreset? DefaultFor(Guid pairingId) =>
        config.Collars.DefaultFor(pairingId, config.FindPairingById(pairingId)?.DefaultCollarPresetId);

    public bool IsLockedPreset(string presetId) => runtimeState.CollarForceLocked && config.CollarLockedPresetId == presetId;

    /// The Sub's assigned moodle, else Oathbound's Collared when turned on.
    private Guid? EffectiveMoodleId =>
        Guid.TryParse(CurrentPreset?.MoodleStatusId, out var assigned) ? assigned : moodles.BuiltinId(BuiltinMoodleKind.Collared);

    /// Released through the ledger's collar source, so only this one status is removed.
    private void ApplyAssignedMoodle()
    {
        nextMoodleReassertTicks = Environment.TickCount64 + MoodleReassertIntervalMs;
        if (EffectiveMoodleId is { } statusId)
            moodles.Ledger.Hold(AttachedMoodleLedger.CollarSource, statusId);
    }

    /// Adds or replaces a preset. Refused for the locked preset, and for a change that would drop the pairing that
    /// locked it.
    public bool SavePreset(CollarPreset edited)
    {
        if (IsLockedPreset(edited.Id))
            return false;
        if (string.IsNullOrWhiteSpace(edited.Name) || !edited.IsConfigured || config.Collars.NameTaken(edited.Name, edited.Id))
            return false;

        edited.Name = edited.Name.Trim();
        var index = config.Collars.Presets.FindIndex(p => p.Id == edited.Id);
        if (index >= 0)
            config.Collars.Presets[index] = edited;
        else
            config.Collars.Presets.Add(edited);
        config.Save();
        return true;
    }

    public bool DeletePreset(string presetId)
    {
        if (IsLockedPreset(presetId))
            return false;
        if (config.Collars.Presets.RemoveAll(p => p.Id == presetId) == 0)
            return false;
        foreach (var pairing in config.Pairings.Where(p => p.DefaultCollarPresetId == presetId))
            pairing.DefaultCollarPresetId = null;
        config.Save();
        return true;
    }

    public void SetDefault(PairingState pairing, string? presetId)
    {
        pairing.DefaultCollarPresetId = presetId;
        config.Save();
    }

    /// Who may use a preset. The pairing that locked it is never dropped while it's locked.
    public bool SetAccess(string presetId, bool allOwners, IEnumerable<Guid> pairingIds)
    {
        if (config.Collars.Find(presetId) is not { } preset)
            return false;
        var ids = pairingIds.Distinct().ToList();
        if (IsLockedPreset(presetId) && config.CollarOwningPairingId is { } owner && !allOwners && !ids.Contains(owner))
            return false;
        preset.AllOwners = allOwners;
        preset.PairingIds = ids;
        config.Save();
        return true;
    }

    /// Applies the named preset, or the pairing's default when `presetId` is null; never falls back to another preset.
    public CollarApplyResult ForceApply(Guid pairingId, string? presetId = null)
    {
        CollarPreset? preset;
        if (presetId is null)
        {
            preset = DefaultFor(pairingId);
            if (preset is null)
                return CollarApplyResult.NoCollar;
        }
        else
        {
            preset = config.Collars.Find(presetId);
            if (preset is null || !preset.IsConfigured || !preset.UsableBy(pairingId))
                return CollarApplyResult.NotAllowed;
        }
        return Lock(pairingId, preset) ? CollarApplyResult.Applied : CollarApplyResult.Failed;
    }

    /// Always takes over as the collar-owning pairing; only one pairing and one preset hold the collar slots.
    /// One TryLock for both pieces, so a conflict on either slot locks neither; a slot the earlier preset held and
    /// this one doesn't is released only after the new pieces are on.
    private bool Lock(Guid pairingId, CollarPreset preset)
    {
        var pieces = new Dictionary<ApiEquipSlot, SlotLockValue>();
        if (preset.ItemId is { } neckItem)
            pieces[ApiEquipSlot.Neck] = new SlotLockValue(neckItem, preset.Stain, preset.Stain2);
        if (preset.RingItemId is { } ringItem)
            pieces[ApiEquipSlot.LFinger] = new SlotLockValue(ringItem, preset.RingStain, preset.RingStain2);
        if (pieces.Count == 0)
            return false;

        var heldBefore = slotLocks.HasLock(Owner);
        // A lost game's penalty or an Owner's strip yields to the collar; the slot is bare again if the collar comes off first.
        if (!slotLocks.TryLock(Owner, pieces, [Games.StripService.PenaltyOwner, OutfitCommand.StripOwner]))
        {
            // TryLock doesn't roll back a Glamourer failure on the second slot; don't leave half a collar locked.
            if (!heldBefore && slotLocks.HasLock(Owner))
                slotLocks.Release(Owner);
            return false;
        }

        var dropped = CollarSlots.Where(slot => !pieces.ContainsKey(slot) && slotLocks.LockOwner(slot) == Owner).ToList();
        if (dropped.Count > 0)
            slotLocks.ReleaseSlots(Owner, dropped);

        var previousMoodle = EffectiveMoodleId;
        config.CollarOwningPairingId = pairingId;
        config.CollarLockedPresetId = preset.Id;
        config.Save();
        runtimeState.CollarForceLocked = true;
        if (previousMoodle != EffectiveMoodleId)
            moodles.Ledger.Release(AttachedMoodleLedger.CollarSource);
        ApplyAssignedMoodle();

        return true;
    }

    private static readonly ApiEquipSlot[] CollarSlots = [ApiEquipSlot.Neck, ApiEquipSlot.LFinger];

    /// Ignored unless `pairingId` owns the collar. The moodle keeps reasserting, since it tracks the pairing.
    public bool ForceUnlock(Guid pairingId)
    {
        if (config.CollarOwningPairingId != pairingId)
            return false;
        if (!slotLocks.HasLock(Owner))
            return false;

        slotLocks.Release(Owner);
        config.CollarOwningPairingId = null;
        config.CollarLockedPresetId = null;
        config.Save();
        runtimeState.CollarForceLocked = false;

        return true;
    }

    /// Called when the collar-owning pairing ends; never on panic. Clears the moodle even when unlocked.
    public void ReleaseOnUnpair()
    {
        if (slotLocks.HasLock(Owner))
        {
            slotLocks.Release(Owner);
            runtimeState.CollarForceLocked = false;
        }

        config.CollarOwningPairingId = null;
        config.CollarLockedPresetId = null;
        config.Save();

        moodles.Ledger.Release(AttachedMoodleLedger.CollarSource);
    }
}

public enum CollarApplyResult { Applied, NoCollar, NotAllowed, Failed }
