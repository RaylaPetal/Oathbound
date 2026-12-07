using System.Linq;
using Glamourer.Api.Enums;
using Oathbound.Plugin.Games;
using Oathbound.Plugin.Safety;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "Strip and dress command words" and the shared per-slot "nothing" helper.
public class GearSlotsTests
{
    private static readonly ApiEquipSlot[] ExpectedOrder =
    [
        ApiEquipSlot.Head, ApiEquipSlot.Body, ApiEquipSlot.Hands, ApiEquipSlot.Legs, ApiEquipSlot.Feet,
        ApiEquipSlot.Ears, ApiEquipSlot.Neck, ApiEquipSlot.Wrists, ApiEquipSlot.LFinger, ApiEquipSlot.RFinger,
    ];

    [Fact]
    public void Strippable_lists_the_ten_gear_slots_in_ui_order()
    {
        Assert.Equal(ExpectedOrder, GearSlots.Strippable.ToArray());
    }

    [Theory]
    [InlineData(ApiEquipSlot.MainHand)]
    [InlineData(ApiEquipSlot.OffHand)]
    public void Weapons_are_not_strippable(ApiEquipSlot slot)
    {
        Assert.DoesNotContain(slot, GearSlots.Strippable);
    }

    [Theory]
    [InlineData(ApiEquipSlot.Head, "head")]
    [InlineData(ApiEquipSlot.Body, "body")]
    [InlineData(ApiEquipSlot.Hands, "hands")]
    [InlineData(ApiEquipSlot.Legs, "legs")]
    [InlineData(ApiEquipSlot.Feet, "feet")]
    [InlineData(ApiEquipSlot.Ears, "ears")]
    [InlineData(ApiEquipSlot.Neck, "neck")]
    [InlineData(ApiEquipSlot.Wrists, "wrists")]
    [InlineData(ApiEquipSlot.LFinger, "ring-l")]
    [InlineData(ApiEquipSlot.RFinger, "ring-r")]
    public void Wire_words_are_fixed_and_round_trip(ApiEquipSlot slot, string word)
    {
        Assert.Equal(word, GearSlots.WireWord(slot));
        Assert.True(GearSlots.TryParseWireWord(word, out var parsed));
        Assert.Equal(slot, parsed);
    }

    [Fact]
    public void Every_strippable_slot_round_trips_through_its_wire_word()
    {
        foreach (var slot in GearSlots.Strippable)
        {
            Assert.True(GearSlots.TryParseWireWord(GearSlots.WireWord(slot), out var parsed), slot.ToString());
            Assert.Equal(slot, parsed);
        }
    }

    [Theory]
    [InlineData("HANDS", ApiEquipSlot.Hands)]
    [InlineData("Feet", ApiEquipSlot.Feet)]
    [InlineData("Ring-L", ApiEquipSlot.LFinger)]
    [InlineData("RING-R", ApiEquipSlot.RFinger)]
    public void Wire_words_match_case_insensitively(string word, ApiEquipSlot expected)
    {
        Assert.True(GearSlots.TryParseWireWord(word, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void Left_and_right_ring_are_different_slots()
    {
        Assert.True(GearSlots.TryParseWireWord("ring-l", out var left));
        Assert.True(GearSlots.TryParseWireWord("ring-r", out var right));
        Assert.Equal(ApiEquipSlot.LFinger, left);
        Assert.Equal(ApiEquipSlot.RFinger, right);
    }

    [Theory]
    [InlineData("weapon")]
    [InlineData("glasses")]
    [InlineData("all")]
    [InlineData("")]
    [InlineData("mainhand")]
    [InlineData("ring")]
    [InlineData("earrings")]
    public void Unknown_slot_words_are_rejected(string word)
    {
        Assert.False(GearSlots.TryParseWireWord(word, out _));
    }

    [Theory]
    [InlineData(ApiEquipSlot.Head, 4294967164UL)]
    [InlineData(ApiEquipSlot.Body, 4294967163UL)]
    [InlineData(ApiEquipSlot.Hands, 4294967162UL)]
    [InlineData(ApiEquipSlot.Legs, 4294967160UL)]
    [InlineData(ApiEquipSlot.Feet, 4294967159UL)]
    [InlineData(ApiEquipSlot.Ears, 4294967158UL)]
    [InlineData(ApiEquipSlot.Neck, 4294967157UL)]
    [InlineData(ApiEquipSlot.Wrists, 4294967156UL)]
    [InlineData(ApiEquipSlot.RFinger, 4294967155UL)]
    [InlineData(ApiEquipSlot.LFinger, 4294967155UL)]
    public void Nothing_ids_are_glamourers_per_slot_nothing_items(ApiEquipSlot slot, ulong nothing)
    {
        Assert.Equal(nothing, (ulong)GearSlots.NothingId(slot));
        Assert.True(GearSlots.IsNothing(slot, nothing));
    }

    [Fact]
    public void An_empty_slot_counts_as_nothing()
    {
        Assert.True(GearSlots.IsNothing(ApiEquipSlot.Hands, 0));
    }

    [Fact]
    public void A_real_piece_or_another_slots_nothing_is_not_nothing()
    {
        Assert.False(GearSlots.IsNothing(ApiEquipSlot.Hands, 1003));
        Assert.False(GearSlots.IsNothing(ApiEquipSlot.Hands, (ulong)GearSlots.NothingId(ApiEquipSlot.Head)));
    }

    [Fact]
    public void Slot_names_are_shared_with_games()
    {
        foreach (var slot in GearSlots.Strippable)
            Assert.Equal(GearSlots.SlotName(slot), StripService.SlotName(slot));
        Assert.Equal("hands", GearSlots.SlotName(ApiEquipSlot.Hands));
        Assert.Equal("feet", GearSlots.SlotName(ApiEquipSlot.Feet));
    }
}
