using System;
using System.Collections.Generic;
using System.Linq;
using Glamourer.Api.Enums;
using Glamourer.Api.IpcSubscribers;
using Newtonsoft.Json.Linq;

namespace Oathbound.Plugin.Tests.Fakes;

/// The Sub's character as Glamourer sees it: one item per gear slot, designs that set some slots, and a log of every
/// slot write the plugin makes.
public sealed class FakeGlamourer
{
    public readonly record struct Piece(ulong ItemId, byte Stain = 0, byte Stain2 = 0);

    public Dictionary<ApiEquipSlot, Piece> Equipment { get; } = new();
    public Dictionary<Guid, Dictionary<ApiEquipSlot, Piece>> Designs { get; } = new();
    public List<(ApiEquipSlot Slot, ulong ItemId)> Writes { get; } = new();

    public bool Available { get; set; } = true;
    public bool StateReadable { get; set; } = true;
    public bool WritesSucceed { get; set; } = true;

    public FakeGlamourer(FakeIpcHub hub)
    {
        hub.Handle(ApiVersion.Label, _ => Available ? new object[] { 1, 6 } : throw new InvalidOperationException("Glamourer is not loaded."));
        hub.Handle(SetItem.Label, args =>
        {
            RequireAvailable();
            var slot = (ApiEquipSlot)Convert.ToInt32(args[1]);
            var itemId = Convert.ToUInt64(args[2]);
            var stains = args[3] as IReadOnlyList<byte> ?? Array.Empty<byte>();
            if (!WritesSucceed)
                return GlamourerApiEc.ItemInvalid;
            Writes.Add((slot, itemId));
            Equipment[slot] = new Piece(itemId, stains.Count > 0 ? stains[0] : (byte)0, stains.Count > 1 ? stains[1] : (byte)0);
            return GlamourerApiEc.Success;
        });
        hub.Handle(GetState.Label, _ =>
        {
            RequireAvailable();
            if (!StateReadable)
                return new object?[] { GlamourerApiEc.ActorNotFound, null };
            var equipment = new JObject();
            foreach (var (slot, piece) in Equipment)
                equipment[slot.ToString()] = new JObject { ["ItemId"] = piece.ItemId, ["Stain"] = piece.Stain, ["Stain2"] = piece.Stain2 };
            return new object?[] { GlamourerApiEc.Success, new JObject { ["Equipment"] = equipment } };
        });
        hub.Handle(ApplyDesign.Label, args =>
        {
            RequireAvailable();
            if (!Designs.TryGetValue((Guid)args[0]!, out var design))
                return GlamourerApiEc.DesignNotFound;
            foreach (var (slot, piece) in design)
                Equipment[slot] = piece;
            return GlamourerApiEc.Success;
        });
        hub.Handle(GetDesignJObject.Label, args =>
        {
            RequireAvailable();
            if (!Designs.TryGetValue((Guid)args[0]!, out var design))
                return null;
            var equipment = new JObject();
            foreach (var slot in Enum.GetValues<ApiEquipSlot>())
                equipment[slot.ToString()] = new JObject { ["Apply"] = design.ContainsKey(slot) };
            return new JObject { ["Equipment"] = equipment };
        });
        hub.Handle(RevertToAutomation.Label, _ => GlamourerApiEc.Success);
    }

    private void RequireAvailable()
    {
        if (!Available)
            throw new InvalidOperationException("Glamourer is not loaded.");
    }

    public ulong ItemOn(ApiEquipSlot slot) => Equipment.TryGetValue(slot, out var piece) ? piece.ItemId : 0;

    /// What the Sub does by hand in Glamourer or with a gearset: no plugin involved.
    public void SubEquips(ApiEquipSlot slot, ulong itemId) => Equipment[slot] = new Piece(itemId);
}
