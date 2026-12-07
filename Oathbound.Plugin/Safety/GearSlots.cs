using System;
using System.Collections.Generic;
using Glamourer.Api.Enums;

namespace Oathbound.Plugin.Safety;

/// The gear slots a piece can be taken off from, their wire words and Glamourer's per-slot "nothing" items.
public static class GearSlots
{
    /// Glamourer's own "nothing" item per slot (`ItemManager.NothingId`). Both rings share one.
    public static readonly IReadOnlyDictionary<ApiEquipSlot, ulong> NothingIds = new Dictionary<ApiEquipSlot, ulong>
    {
        [ApiEquipSlot.Head] = 4294967164,
        [ApiEquipSlot.Body] = 4294967163,
        [ApiEquipSlot.Hands] = 4294967162,
        [ApiEquipSlot.Legs] = 4294967160,
        [ApiEquipSlot.Feet] = 4294967159,
        [ApiEquipSlot.Ears] = 4294967158,
        [ApiEquipSlot.Neck] = 4294967157,
        [ApiEquipSlot.Wrists] = 4294967156,
        [ApiEquipSlot.RFinger] = 4294967155,
        [ApiEquipSlot.LFinger] = 4294967155,
    };

    /// In the order the Owner's UI lists them.
    public static readonly IReadOnlyList<ApiEquipSlot> Strippable =
    [
        ApiEquipSlot.Head, ApiEquipSlot.Body, ApiEquipSlot.Hands, ApiEquipSlot.Legs, ApiEquipSlot.Feet,
        ApiEquipSlot.Ears, ApiEquipSlot.Neck, ApiEquipSlot.Wrists, ApiEquipSlot.LFinger, ApiEquipSlot.RFinger,
    ];

    /// 0 for a slot without one.
    public static ulong NothingId(ApiEquipSlot slot) => NothingIds.TryGetValue(slot, out var id) ? id : 0;

    public static bool IsNothing(ApiEquipSlot slot, ulong itemId) => itemId == 0 || (NothingIds.TryGetValue(slot, out var id) && itemId == id);

    public static string SlotName(ApiEquipSlot slot) => slot switch
    {
        ApiEquipSlot.Head => "head",
        ApiEquipSlot.Body => "body",
        ApiEquipSlot.Hands => "hands",
        ApiEquipSlot.Legs => "legs",
        ApiEquipSlot.Feet => "feet",
        ApiEquipSlot.Ears => "earrings",
        ApiEquipSlot.Neck => "necklace",
        ApiEquipSlot.Wrists => "bracelets",
        ApiEquipSlot.RFinger => "right ring",
        ApiEquipSlot.LFinger => "left ring",
        _ => slot.ToString().ToLowerInvariant(),
    };

    /// Part of the command text both clients agree on; never change an existing word.
    public static string WireWord(ApiEquipSlot slot) => slot switch
    {
        ApiEquipSlot.Head => "head",
        ApiEquipSlot.Body => "body",
        ApiEquipSlot.Hands => "hands",
        ApiEquipSlot.Legs => "legs",
        ApiEquipSlot.Feet => "feet",
        ApiEquipSlot.Ears => "ears",
        ApiEquipSlot.Neck => "neck",
        ApiEquipSlot.Wrists => "wrists",
        ApiEquipSlot.LFinger => "ring-l",
        ApiEquipSlot.RFinger => "ring-r",
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Not a strippable slot."),
    };

    public static bool TryParseWireWord(string? word, out ApiEquipSlot slot)
    {
        foreach (var candidate in Strippable)
        {
            if (string.Equals(WireWord(candidate), word, StringComparison.OrdinalIgnoreCase))
            {
                slot = candidate;
                return true;
            }
        }
        slot = default;
        return false;
    }
}
