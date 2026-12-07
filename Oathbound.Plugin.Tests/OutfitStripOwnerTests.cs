using System;
using System.Linq;
using System.Reflection;
using Glamourer.Api.Enums;
using Newtonsoft.Json;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Relay;
using Oathbound.Plugin.Rulebook;
using Oathbound.Plugin.Tests.Fakes;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// The Owner's side of stripping (composed text, chat line, status estimate), plus the rulebook ban, the feature
/// flag and the persisted strip records.
public class OutfitStripOwnerTests
{
    // ---- Composed command text ----

    /// Accepts the builder as an instance method (like the other Compose methods) or a static one.
    private static string Compose(string method, ApiEquipSlot? slot)
    {
        var builder = typeof(CommandComposer).GetMethod(method, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            ?? throw new MissingMethodException(nameof(CommandComposer), method);
        var target = builder.IsStatic ? null : new CommandComposer();
        object? arg = slot;
        return (string)builder.Invoke(target, [arg])!;
    }

    [Theory]
    [InlineData(ApiEquipSlot.Hands, "outfit strip hands")]
    [InlineData(ApiEquipSlot.Feet, "outfit strip feet")]
    [InlineData(ApiEquipSlot.LFinger, "outfit strip ring-l")]
    [InlineData(ApiEquipSlot.RFinger, "outfit strip ring-r")]
    public void Strip_command_text(ApiEquipSlot slot, string expected)
    {
        Assert.Equal(expected, Compose("OutfitStrip", slot));
    }

    [Fact]
    public void Dress_command_text()
    {
        Assert.Equal("outfit dress hands", Compose("OutfitDress", ApiEquipSlot.Hands));
        Assert.Equal("outfit dress all", Compose("OutfitDress", null));
    }

    [Fact]
    public void Composed_strip_words_parse_back_to_the_same_slot()
    {
        foreach (var slot in Safety.GearSlots.Strippable)
        {
            var text = Compose("OutfitStrip", slot);
            Assert.StartsWith("outfit strip ", text);
            Assert.True(Safety.GearSlots.TryParseWireWord(text["outfit strip ".Length..], out var parsed));
            Assert.Equal(slot, parsed);
        }
    }

    // ---- The Owner's chat line ----

    [Theory]
    [InlineData("outfit strip hands", "strip hands")]
    [InlineData("outfit dress hands", "dress hands")]
    [InlineData("outfit dress all", "dress all")]
    public void Describer_names_strip_and_dress(string command, string expected)
    {
        Assert.Equal(expected, CommandDescriber.Describe(command));
    }

    [Fact]
    public void Describer_keeps_existing_outfit_wording()
    {
        Assert.Equal("unlock outfit", CommandDescriber.Describe("outfit unlock"));
        Assert.Equal("lock outfit Maid", CommandDescriber.Describe("outfit lock \"Maid\""));
    }

    // ---- Requirement: Not available to rulebooks or Custom Triggers ----

    private const string RulebookBan = "Stripping pieces can't be a rulebook consequence.";

    [Theory]
    [InlineData("outfit strip hands")]
    [InlineData("outfit strip ring-l")]
    [InlineData("outfit dress hands")]
    [InlineData("outfit dress all")]
    public void Rulebook_editor_rejects_strip_and_dress(string command)
    {
        Assert.Equal(RulebookBan, ConsequenceValidator.Check(command));
    }

    [Fact]
    public void Sub_refuses_a_strip_consequence_in_a_list()
    {
        Assert.Equal(RulebookBan, ConsequenceValidator.CheckAll(["title clear", "outfit dress all"]));
    }

    [Fact]
    public void Rulebook_still_accepts_other_outfit_commands()
    {
        Assert.Null(ConsequenceValidator.Check("outfit lock \"Maid\""));
        Assert.Null(ConsequenceValidator.Check("outfit wear \"Maid\""));
        Assert.Null(ConsequenceValidator.Check("outfit unlock"));
    }

    // ---- Requirement: Feature gating for older Subs ----

    [Fact]
    public void Outfit_strip_feature_word()
    {
        Assert.Equal("outfitstrip", CharacterRecord.OutfitStripFeature);
    }

    [Fact]
    public void Pairing_does_not_assume_a_sub_can_strip()
    {
        Assert.False(new PairingState().PeerOutfitStrip);
    }

    [Fact]
    public void Pairing_remembers_that_the_sub_can_strip()
    {
        var pairing = new PairingState { PeerOutfitStrip = true };

        var copy = JsonConvert.DeserializeObject<PairingState>(JsonConvert.SerializeObject(pairing))!;

        Assert.True(copy.PeerOutfitStrip);
    }

    // ---- Persisted strip records ----

    [Fact]
    public void Owner_locks_start_with_no_strips()
    {
        Assert.NotNull(new OwnerLockState().OutfitStrips);
        Assert.Empty(new OwnerLockState().OutfitStrips);
    }

    [Fact]
    public void An_older_config_without_strips_loads_with_an_empty_list()
    {
        var locks = JsonConvert.DeserializeObject<OwnerLockState>("{\"Title\":null,\"Outfit\":null,\"Moodles\":[]}")!;

        Assert.NotNull(locks.OutfitStrips);
        Assert.Empty(locks.OutfitStrips);
    }

    [Fact]
    public void Strip_records_survive_a_save()
    {
        var pairingId = Guid.NewGuid();
        var locks = new OwnerLockState();
        locks.OutfitStrips.Add(new OutfitStripRecord { Slot = ApiEquipSlot.Hands, ByPairingId = pairingId });

        var copy = JsonConvert.DeserializeObject<OwnerLockState>(JsonConvert.SerializeObject(locks))!;

        var record = Assert.Single(copy.OutfitStrips);
        Assert.Equal(ApiEquipSlot.Hands, record.Slot);
        Assert.Equal(pairingId, record.ByPairingId);
    }

    // ---- Requirement: Owner's estimate of stripped slots ----

    [Fact]
    public void Applied_strip_is_marked()
    {
        var owner = new OwnerHarness();

        owner.Applied("outfit strip feet");

        Assert.Contains(ApiEquipSlot.Feet, owner.Estimate!.StrippedSlots);
    }

    [Fact]
    public void Several_applied_strips_are_all_marked()
    {
        var owner = new OwnerHarness();

        owner.Applied("outfit strip feet");
        owner.Applied("outfit strip ring-l");

        Assert.Equal(new[] { ApiEquipSlot.Feet, ApiEquipSlot.LFinger }.OrderBy(s => s), owner.Estimate!.StrippedSlots.OrderBy(s => s));
    }

    [Fact]
    public void Refused_strip_is_not_marked()
    {
        var owner = new OwnerHarness();

        owner.Refused("outfit strip hands");

        Assert.DoesNotContain(ApiEquipSlot.Hands, owner.Estimate?.StrippedSlots ?? Enumerable.Empty<ApiEquipSlot>());
    }

    [Fact]
    public void Unanswered_strip_is_not_marked_yet()
    {
        var owner = new OwnerHarness();

        owner.Waiting("outfit strip hands");

        Assert.DoesNotContain(ApiEquipSlot.Hands, owner.Estimate?.StrippedSlots ?? Enumerable.Empty<ApiEquipSlot>());
    }

    [Fact]
    public void Late_refusal_takes_the_mark_back_out()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip feet");

        owner.NotConfirmedThenRefused("outfit strip hands");

        Assert.DoesNotContain(ApiEquipSlot.Hands, owner.Estimate!.StrippedSlots);
        Assert.Contains(ApiEquipSlot.Feet, owner.Estimate!.StrippedSlots);
    }

    [Fact]
    public void Applied_dress_of_one_slot_unmarks_only_that_slot()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip hands");
        owner.Applied("outfit strip feet");

        owner.Applied("outfit dress hands");

        Assert.DoesNotContain(ApiEquipSlot.Hands, owner.Estimate!.StrippedSlots);
        Assert.Contains(ApiEquipSlot.Feet, owner.Estimate!.StrippedSlots);
    }

    [Fact]
    public void Refused_dress_keeps_the_mark()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip hands");

        owner.Refused("outfit dress hands");

        Assert.Contains(ApiEquipSlot.Hands, owner.Estimate!.StrippedSlots);
    }

    [Theory]
    [InlineData("outfit dress all")]
    [InlineData("outfit unlock")]
    [InlineData("revert all")]
    [InlineData("outfit lock \"Maid\"")]
    [InlineData("outfit wear \"Maid\"")]
    public void Applied_command_clears_every_mark(string command)
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip hands");
        owner.Applied("outfit strip feet");

        owner.Applied(command);

        Assert.Empty(owner.Estimate?.StrippedSlots ?? Enumerable.Empty<ApiEquipSlot>());
    }

    [Fact]
    public void New_outfit_refused_keeps_the_marks()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip feet");

        owner.Refused("outfit lock \"Maid\"");

        Assert.Contains(ApiEquipSlot.Feet, owner.Estimate!.StrippedSlots);
    }

    [Fact]
    public void Clearing_the_outfit_estimate_clears_marks()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip feet");

        owner.Estimates.ClearModule(owner.SubPairing.Id, "outfit");

        Assert.Empty(owner.Estimate?.StrippedSlots ?? Enumerable.Empty<ApiEquipSlot>());
    }

    [Fact]
    public void Timed_outfit_lock_ending_clears_marks()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit lock \"Maid\" lockfor:600");
        owner.Applied("outfit strip hands");
        Assert.Contains(ApiEquipSlot.Hands, owner.Estimate!.StrippedSlots);

        // The timer runs out on the Sub; the estimate follows by itself.
        typeof(OwnerStatusEstimate).GetProperty(nameof(OwnerStatusEstimate.OutfitEndsAtUtc))!.SetValue(owner.Estimate, DateTime.UtcNow.AddSeconds(-1));

        Assert.Empty(owner.Estimate?.StrippedSlots ?? Enumerable.Empty<ApiEquipSlot>());
    }

    [Fact]
    public void Snapshot_copies_stripped_slots()
    {
        var owner = new OwnerHarness();
        owner.Applied("outfit strip feet");
        var clone = (OwnerStatusEstimate)typeof(OwnerStatusEstimate).GetMethod("Clone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner.Estimate, null)!;

        Assert.Contains(ApiEquipSlot.Feet, clone.StrippedSlots);

        owner.Applied("outfit dress all");
        Assert.Contains(ApiEquipSlot.Feet, clone.StrippedSlots);
    }
}
