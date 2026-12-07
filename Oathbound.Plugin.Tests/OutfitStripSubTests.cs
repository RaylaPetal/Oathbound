using System;
using System.Collections.Generic;
using System.Linq;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Games;
using Oathbound.Plugin.Safety;
using Oathbound.Plugin.Tests.Fakes;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// The Sub's client: OutfitCommand's strip/dress and their lifetime over the real SlotLockManager, with Glamourer faked.
public class OutfitStripSubTests
{
    private static readonly string[] RefusedResults = ["Unavailable", "AlreadyStripped", "HeldBy", "Failed", "AlreadyEmpty"];

    private static ulong Nothing(ApiEquipSlot slot) => (ulong)GearSlots.NothingId(slot);

    private static string StripResultName(SubHarness sub, ApiEquipSlot slot) => sub.Outfit.Strip(slot).Item1.ToString();

    private static void AssertStripApplied(SubHarness sub, ApiEquipSlot slot)
    {
        var result = StripResultName(sub, slot);
        Assert.DoesNotContain(result, RefusedResults);
        Assert.Equal(Nothing(slot), sub.On(slot));
    }

    private static void AssertHeldAsNothing(SubHarness sub, ApiEquipSlot slot)
    {
        Assert.Equal(Nothing(slot), sub.On(slot));
        sub.SubEquips(slot, SubHarness.OtherGloves);
        Assert.Equal(Nothing(slot), sub.On(slot));
    }

    // ---- Strip owner ----

    [Fact]
    public void Strips_use_their_own_slot_lock_owner()
    {
        Assert.Equal("OutfitStrip", OutfitCommand.StripOwner);
        Assert.False(OutfitCommand.StripOwner.StartsWith(OutfitCommand.SlotLockOwner + ":", StringComparison.Ordinal));
        Assert.NotEqual(OutfitCommand.SlotLockOwner, OutfitCommand.StripOwner);
    }

    [Fact]
    public void Restraints_may_take_over_a_stripped_slot()
    {
        Assert.Contains(OutfitCommand.StripOwner, SubHarness.RestraintTakesOverFrom);
    }

    // ---- Requirement: Stripping a piece ----

    [Fact]
    public void Piece_comes_off_and_stays_off()
    {
        using var sub = new SubHarness();

        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.True(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.Contains(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);
        Assert.Equal(SubHarness.OwnFeet, sub.On(ApiEquipSlot.Feet));
        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
    }

    [Fact]
    public void Strip_records_which_pairing_stripped_the_slot()
    {
        using var sub = new SubHarness();

        AssertStripApplied(sub, ApiEquipSlot.Hands);

        var record = Assert.Single(sub.Config.OwnerLocks.OutfitStrips);
        Assert.Equal(ApiEquipSlot.Hands, record.Slot);
        Assert.Equal(sub.OwnerPairing.Id, record.ByPairingId);
    }

    [Fact]
    public void Sub_tries_to_put_it_back()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Reload_keeps_the_strip()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.Reload();

        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.Contains(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);
        AssertHeldAsNothing(sub, ApiEquipSlot.Hands);
        Assert.Contains(sub.Config.OwnerLocks.OutfitStrips, r => r.Slot == ApiEquipSlot.Hands);

        // What the slot showed before the strip survives the reload too.
        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Strip_on_top_of_a_locked_outfit()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));

        AssertStripApplied(sub, ApiEquipSlot.Hands);

        AssertHeldAsNothing(sub, ApiEquipSlot.Hands);
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Body));
        sub.SubEquips(ApiEquipSlot.Body, 5555);
        Assert.Equal(SubHarness.MaidBody, sub.On(ApiEquipSlot.Body));
    }

    [Fact]
    public void Left_and_right_ring_are_stripped_independently()
    {
        using var sub = new SubHarness();

        AssertStripApplied(sub, ApiEquipSlot.LFinger);
        Assert.Equal(SubHarness.OwnRingR, sub.On(ApiEquipSlot.RFinger));
        AssertStripApplied(sub, ApiEquipSlot.RFinger);

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.LFinger));
        Assert.Equal(SubHarness.OwnRingL, sub.On(ApiEquipSlot.LFinger));
        Assert.Equal(Nothing(ApiEquipSlot.RFinger), sub.On(ApiEquipSlot.RFinger));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.RFinger));
    }

    // ---- Requirement: Slots that are not stripped ----

    [Fact]
    public void Slot_held_by_a_restraint_is_refused()
    {
        using var sub = new SubHarness();
        Assert.True(sub.PutOnRestraint(ApiEquipSlot.Hands, SubHarness.RestraintMittens));

        Assert.Equal("HeldBy", StripResultName(sub, ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.RestraintMittens, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.RestraintsOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.DoesNotContain(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Slot_held_by_the_collar_is_refused()
    {
        using var sub = new SubHarness();
        var (collar, presetId) = sub.Collar();
        Assert.Equal(CollarApplyResult.Applied, collar.ForceApply(sub.OwnerPairing.Id, presetId));
        Assert.Equal(SubHarness.CollarPiece, sub.On(ApiEquipSlot.Neck));

        Assert.Equal("HeldBy", StripResultName(sub, ApiEquipSlot.Neck));

        Assert.Equal(SubHarness.CollarPiece, sub.On(ApiEquipSlot.Neck));
        Assert.Equal(CollarCommand.Owner, sub.SlotLocks.LockOwner(ApiEquipSlot.Neck));
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Slot_held_by_a_game_penalty_is_refused()
    {
        using var sub = new SubHarness();
        sub.Config.Games.StripOrder = [ApiEquipSlot.Hands];
        var games = new StripService(sub.Config, sub.Glamourer, sub.SlotLocks);
        Assert.Contains(ApiEquipSlot.Hands, games.LockNaked("s1"));
        Assert.Equal(StripService.PenaltyOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        var writes = sub.Game.Writes.Count;

        Assert.Equal("HeldBy", StripResultName(sub, ApiEquipSlot.Hands));

        Assert.Equal(StripService.PenaltyOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.Equal(writes, sub.Game.Writes.Count);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Slot_already_empty_is_refused(bool glamourerNothingItem)
    {
        using var sub = new SubHarness();
        sub.Game.Equipment[ApiEquipSlot.Head] = new(glamourerNothingItem ? Nothing(ApiEquipSlot.Head) : 0);
        var writes = sub.Game.Writes.Count;

        Assert.Equal("AlreadyEmpty", StripResultName(sub, ApiEquipSlot.Head));

        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Head));
        Assert.Equal(writes, sub.Game.Writes.Count);
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Slot_already_stripped_is_refused()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Feet);
        var writes = sub.Game.Writes.Count;

        Assert.Equal("AlreadyStripped", StripResultName(sub, ApiEquipSlot.Feet));

        Assert.Equal(writes, sub.Game.Writes.Count);
        Assert.Single(sub.Config.OwnerLocks.OutfitStrips);
        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Feet));
        Assert.Equal(SubHarness.OwnFeet, sub.On(ApiEquipSlot.Feet));
    }

    [Fact]
    public void Slot_stripped_and_then_covered_by_a_restraint_is_still_already_stripped()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.PutOnRestraint(ApiEquipSlot.Hands, SubHarness.RestraintMittens));

        Assert.Equal("AlreadyStripped", StripResultName(sub, ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.RestraintMittens, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Glamourer_unavailable_is_refused_as_unavailable()
    {
        using var sub = new SubHarness();
        sub.Game.Available = false;

        Assert.Equal("Unavailable", StripResultName(sub, ApiEquipSlot.Body));

        sub.Game.Available = true;
        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Body));
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Slot_that_cannot_be_read_is_refused_as_failed()
    {
        using var sub = new SubHarness();
        sub.Game.StateReadable = false;

        Assert.Equal("Failed", StripResultName(sub, ApiEquipSlot.Body));

        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Body));
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Slot_that_cannot_be_set_is_refused_as_failed()
    {
        using var sub = new SubHarness();
        sub.Game.WritesSucceed = false;

        Assert.Equal("Failed", StripResultName(sub, ApiEquipSlot.Body));

        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Body));
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    // ---- Requirement: Dressing a stripped piece ----

    [Fact]
    public void Dress_one_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        AssertStripApplied(sub, ApiEquipSlot.Feet);

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.DoesNotContain(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);
        AssertHeldAsNothing(sub, ApiEquipSlot.Feet);
        var left = Assert.Single(sub.Config.OwnerLocks.OutfitStrips);
        Assert.Equal(ApiEquipSlot.Feet, left.Slot);

        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Dress_back_into_a_locked_outfit()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Dress_all()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Head);
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        AssertStripApplied(sub, ApiEquipSlot.Feet);

        Assert.True(sub.Outfit.Dress(null));

        Assert.Equal(SubHarness.OwnHead, sub.On(ApiEquipSlot.Head));
        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnFeet, sub.On(ApiEquipSlot.Feet));
        foreach (var slot in new[] { ApiEquipSlot.Head, ApiEquipSlot.Hands, ApiEquipSlot.Feet })
            Assert.False(sub.SlotLocks.IsLocked(slot), slot.ToString());
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Nothing_to_dress_at_all()
    {
        using var sub = new SubHarness();
        var writes = sub.Game.Writes.Count;

        Assert.False(sub.Outfit.Dress(null));

        Assert.Equal(writes, sub.Game.Writes.Count);
    }

    [Fact]
    public void Nothing_to_dress_on_that_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        var writes = sub.Game.Writes.Count;

        Assert.False(sub.Outfit.Dress(ApiEquipSlot.Legs));

        Assert.Equal(writes, sub.Game.Writes.Count);
        Assert.Equal(SubHarness.OwnLegs, sub.On(ApiEquipSlot.Legs));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
    }

    // ---- Requirement: Outfit unlock ends the hold on strips ----

    [Fact]
    public void Unlock_leaves_the_look_as_it_is()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.ForceUnlock());

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.Empty(sub.Outfit.StrippedSlots);
    }

    [Fact]
    public void Sub_can_re_equip_after_unlock()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.Outfit.ForceUnlock());

        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);

        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Unlock_with_only_strips_held_reports_applied()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Feet);

        Assert.True(sub.Outfit.ForceUnlock());
    }

    [Fact]
    public void Unlock_over_a_locked_outfit_keeps_the_stripped_slot_bare()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.ForceUnlock());

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.MaidBody, sub.On(ApiEquipSlot.Body));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Body));
    }

    [Fact]
    public void Dress_after_unlock_still_puts_back_the_pre_strip_piece()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.Outfit.ForceUnlock());

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Revert_all_after_unlock_still_puts_back_the_pre_strip_piece()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.Outfit.ForceUnlock());

        sub.Outfit.RevertToBase();
        sub.Outfit.ReleaseStrips();

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
    }

    [Fact]
    public void The_unlock_control_word_also_ends_the_hold()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.Outfit.Unlock();

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }

    // ---- Requirement: Reverts, timers and panic put pieces back ----

    [Fact]
    public void Revert_all()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        AssertStripApplied(sub, ApiEquipSlot.Feet);

        sub.Outfit.RevertToBase();
        sub.Outfit.ReleaseStrips();

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnFeet, sub.On(ApiEquipSlot.Feet));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Feet));
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Reverting_the_outfit_alone_does_not_put_stripped_pieces_back()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.Outfit.RevertToBase();

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        sub.Outfit.ReleaseStrips();
        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Timed_outfit_lock_expires()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid, expiresAtUtc: DateTime.UtcNow.AddMinutes(10)).Success);
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.Config.OwnerLocks.Outfit!.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        sub.OwnerLockService().OnFrameworkUpdate();

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Body));
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void Panic()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.SlotLocks.ReleaseAllForPanic(CollarCommand.Owner);

        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.Empty(sub.Outfit.StrippedSlots);
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Unpairing()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.OwnerPairing.Paired = false;
        sub.OwnerLockService().OnFrameworkUpdate();

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.Empty(sub.Outfit.StrippedSlots);
        Assert.Empty(sub.Config.OwnerLocks.OutfitStrips);
    }

    [Fact]
    public void A_strip_from_a_pairing_that_is_still_paired_survives_the_lock_check()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        sub.OwnerLockService().OnFrameworkUpdate();

        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.Single(sub.Config.OwnerLocks.OutfitStrips);
    }

    // ---- Requirement: A new Owner outfit wins over strips it covers ----

    [Fact]
    public void Design_covers_the_stripped_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);

        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.DoesNotContain(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);
        Assert.DoesNotContain(sub.Config.OwnerLocks.OutfitStrips, r => r.Slot == ApiEquipSlot.Hands);
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Design_does_not_cover_the_stripped_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Ears);

        Assert.True(sub.Outfit.ForceApply(SubHarness.Earless, lockOutfit: false).Success);

        Assert.Equal(SubHarness.EarlessBody, sub.On(ApiEquipSlot.Body));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Ears));
        Assert.Contains(ApiEquipSlot.Ears, sub.Outfit.StrippedSlots);
        AssertHeldAsNothing(sub, ApiEquipSlot.Ears);
    }

    [Fact]
    public void Revert_after_the_design_took_over()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);

        sub.Outfit.RevertToBase();
        sub.Outfit.ReleaseStrips();

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.OwnBody, sub.On(ApiEquipSlot.Body));
    }

    // ---- Requirement: Other outfit applies keep strips ----

    private static OutfitAliasDefinition MaidAlias(bool locked) =>
        new() { Alias = "maid time", DesignId = SubHarness.MaidId, DesignName = SubHarness.Maid, Locked = locked };

    [Fact]
    public void Custom_trigger_or_alias_outfit_keeps_the_strip()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.Apply(MaidAlias(locked: false)).Success);

        Assert.Equal(SubHarness.MaidBody, sub.On(ApiEquipSlot.Body));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        AssertHeldAsNothing(sub, ApiEquipSlot.Hands);
    }

    [Fact]
    public void Dress_after_an_alias_outfit()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.Outfit.Apply(MaidAlias(locked: true)).Success);
        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Put_it_back_on_keeps_the_strip()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.Outfit.Reapply(SubHarness.MaidId));
        sub.RaiseLookChanged();

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
    }

    // ---- Requirement: Restraints, the collar and games keep priority ----

    [Fact]
    public void Restraint_over_a_stripped_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);

        Assert.True(sub.PutOnRestraint(ApiEquipSlot.Hands, SubHarness.RestraintMittens));
        Assert.Equal(SubHarness.RestraintMittens, sub.On(ApiEquipSlot.Hands));
        Assert.Contains(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);

        sub.TakeOffRestraint(ApiEquipSlot.Hands);

        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        AssertHeldAsNothing(sub, ApiEquipSlot.Hands);
    }

    [Fact]
    public void Collar_over_a_stripped_neck()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Neck);
        var (collar, presetId) = sub.Collar();

        Assert.Equal(CollarApplyResult.Applied, collar.ForceApply(sub.OwnerPairing.Id, presetId));
        Assert.Equal(SubHarness.CollarPiece, sub.On(ApiEquipSlot.Neck));

        Assert.True(collar.ForceUnlock(sub.OwnerPairing.Id));

        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Neck));
        AssertHeldAsNothing(sub, ApiEquipSlot.Neck);
    }

    [Fact]
    public void Dress_while_a_restraint_holds_the_slot()
    {
        using var sub = new SubHarness();
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        Assert.True(sub.PutOnRestraint(ApiEquipSlot.Hands, SubHarness.RestraintMittens));

        Assert.True(sub.Outfit.Dress(ApiEquipSlot.Hands));

        Assert.Equal(SubHarness.RestraintMittens, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(SubHarness.RestraintsOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.DoesNotContain(ApiEquipSlot.Hands, sub.Outfit.StrippedSlots);

        sub.TakeOffRestraint(ApiEquipSlot.Hands);

        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
    }

    [Fact]
    public void Game_strip_skips_an_owner_strip()
    {
        using var sub = new SubHarness();
        sub.Config.Games.StripOrder = [ApiEquipSlot.Hands, ApiEquipSlot.Feet, ApiEquipSlot.Legs];
        AssertStripApplied(sub, ApiEquipSlot.Hands);
        var games = new StripService(sub.Config, sub.Glamourer, sub.SlotLocks);

        Assert.Equal(ApiEquipSlot.Feet, games.StripNext("s1", out _));

        Assert.Equal(Nothing(ApiEquipSlot.Feet), sub.On(ApiEquipSlot.Feet));
        Assert.Equal(OutfitCommand.StripOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
    }

    // ---- Slot locks: ending an owner's locks without changing the look ----

    [Fact]
    public void DropLock_without_promote_keeps_what_the_slot_shows()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        Assert.True(sub.SlotLocks.TryLock("Other", new Dictionary<ApiEquipSlot, SlotLockValue> { [ApiEquipSlot.Hands] = new(Nothing(ApiEquipSlot.Hands), 0, 0) },
            [OutfitCommand.SlotLockOwner]));

        Assert.True(sub.SlotLocks.DropLock("Other", promote: false));

        Assert.Equal(Nothing(ApiEquipSlot.Hands), sub.On(ApiEquipSlot.Hands));
        Assert.Null(sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
        Assert.False(sub.SlotLocks.IsLocked(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Body));

        // The earlier pieces are still recorded: releasing the outfit and the other holder restores the Sub's own.
        sub.SlotLocks.Release(OutfitCommand.SlotLockOwner);
        sub.SlotLocks.Release("Other");
        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void DropLock_with_promote_still_puts_the_set_aside_piece_back()
    {
        using var sub = new SubHarness();
        Assert.True(sub.Outfit.ForceApply(SubHarness.Maid).Success);
        Assert.True(sub.SlotLocks.TryLock("Other", new Dictionary<ApiEquipSlot, SlotLockValue> { [ApiEquipSlot.Hands] = new(Nothing(ApiEquipSlot.Hands), 0, 0) },
            [OutfitCommand.SlotLockOwner]));

        Assert.True(sub.SlotLocks.DropLock("Other"));

        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        Assert.Equal(OutfitCommand.SlotLockOwner, sub.SlotLocks.LockOwner(ApiEquipSlot.Hands));
    }
}
