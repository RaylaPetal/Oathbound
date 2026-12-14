using System.Linq;
using Glamourer.Api.Enums;
using Newtonsoft.Json;
using Oathbound.Plugin.Commands;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.Ipc;
using Oathbound.Plugin.Safety;
using Oathbound.Plugin.Tests.Fakes;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// A reaction putting on one of the user's own restraints: RestraintCommand.WearOwn and ReactionService's restraint action.
public class ReactionRestraintTests
{
    private const ulong Harness = 9100;

    private static RestraintDeviceDefinition AddHarness(SubHarness sub)
    {
        var device = new RestraintDeviceDefinition { Name = "rope harness", Slot = ApiEquipSlot.Body, ItemId = Harness };
        sub.Config.RestraintMapping.Devices[device.Id] = device;
        return device;
    }

    [Fact]
    public void WearOwn_puts_a_device_on_unlocked()
    {
        using var sub = new SubHarness();
        var device = AddHarness(sub);
        var restraints = sub.Restraints();

        Assert.True(restraints.WearOwn(OwnRestraintKind.Device, device.Id));

        Assert.Equal(Harness, sub.On(ApiEquipSlot.Body));
        var worn = Assert.Single(restraints.Worn);
        Assert.Equal(device.Id, worn.RuntimeId);
        Assert.Null(worn.Lock);
    }

    [Fact]
    public void WearOwn_leaves_a_worn_restraint_as_it_is()
    {
        using var sub = new SubHarness();
        var device = AddHarness(sub);
        var restraints = sub.Restraints();
        restraints.WearOwn(OwnRestraintKind.Device, device.Id);

        Assert.True(restraints.WearOwn(OwnRestraintKind.Device, device.Id));

        Assert.True(restraints.IsActive(device.Id));
        Assert.Single(restraints.Worn);
        Assert.Equal(Harness, sub.On(ApiEquipSlot.Body));
    }

    [Fact]
    public void TakeOff_removes_what_WearOwn_put_on()
    {
        using var sub = new SubHarness();
        var device = AddHarness(sub);
        var restraints = sub.Restraints();
        restraints.WearOwn(OwnRestraintKind.Device, device.Id);

        Assert.True(restraints.TakeOff(device.Id));

        Assert.False(restraints.IsActive(device.Id));
        Assert.Empty(restraints.Worn);
    }

    [Fact]
    public void WearOwn_fails_for_a_deleted_restraint()
    {
        using var sub = new SubHarness();
        var restraints = sub.Restraints();

        Assert.False(restraints.WearOwn(OwnRestraintKind.Device, "gone"));
        Assert.False(restraints.WearOwn(OwnRestraintKind.ConfiguredMod, "gone"));
        Assert.NotNull(restraints.LastFailureReason);
        Assert.Empty(restraints.Worn);
    }

    [Fact]
    public void WearOwn_fails_for_a_configured_mod_with_no_item_or_rules()
    {
        using var sub = new SubHarness();
        sub.Config.RestraintMapping.ConfiguredMods.Add(new ConfiguredModRestraint { CatalogId = "cat1", Alias = "cuffs" });
        var restraints = sub.Restraints();

        Assert.False(restraints.WearOwn(OwnRestraintKind.ConfiguredMod, "cat1"));
        Assert.Contains("no item or rules", restraints.LastFailureReason);
    }

    [Fact]
    public void ToggleByWord_still_toggles()
    {
        using var sub = new SubHarness();
        AddHarness(sub);
        var restraints = sub.Restraints();

        Assert.True(restraints.ToggleByWord("rope harness"));
        Assert.Single(restraints.Worn);
        Assert.True(restraints.ToggleByWord("rope harness"));
        Assert.Empty(restraints.Worn);
    }

    [Fact]
    public void A_restraint_alone_counts_as_an_action()
    {
        var rule = new ReactionRule { RestraintKind = OwnRestraintKind.Device, RestraintId = "abc" };
        Assert.True(rule.HasAnyAction);
        Assert.False(new ReactionRule { RestraintKind = OwnRestraintKind.Device }.HasAnyAction);
    }

    [Fact]
    public void A_reaction_saved_before_restraints_has_none()
    {
        var old = JsonConvert.DeserializeObject<ReactionRule>("{\"EmoteId\":5,\"ChatMessage\":\"hi\"}")!;
        Assert.Null(old.RestraintKind);
        Assert.False(old.HasRestraint);
        Assert.True(old.HasAnyAction);
    }

    private static ReactionService Reactions(SubHarness sub, RestraintCommand restraints)
    {
        var penumbra = new PenumbraIpc(sub.Config);
        return new ReactionService(sub.Config, sub.RuntimeState, null!, sub.Glamourer, sub.SlotLocks, penumbra,
            new TemporaryModSettingsCoordinator(penumbra), new MoodlesIpc(), new RestrictionRuleManager(), restraints);
    }

    [Fact]
    public void Firing_a_restraint_reaction_wears_it()
    {
        using var sub = new SubHarness();
        sub.Config.TosAcknowledged = true;
        var device = AddHarness(sub);
        var restraints = sub.Restraints();
        using var reactions = Reactions(sub, restraints);

        reactions.Fire(new ReactionRule { RestraintKind = OwnRestraintKind.Device, RestraintId = device.Id });

        Assert.True(restraints.IsActive(device.Id));
        Assert.Null(restraints.Worn.Single().Lock);
    }

    [Fact]
    public void Without_the_acknowledgement_only_the_other_actions_run()
    {
        using var sub = new SubHarness();
        sub.Config.TosAcknowledged = false;
        var device = AddHarness(sub);
        var restraints = sub.Restraints();
        using var reactions = Reactions(sub, restraints);

        reactions.Fire(new ReactionRule
        {
            RestraintKind = OwnRestraintKind.Device, RestraintId = device.Id,
            ItemSlot = ApiEquipSlot.Hands, ItemId = SubHarness.OtherGloves,
        });

        Assert.False(restraints.IsActive(device.Id));
        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }

    [Fact]
    public void A_deleted_restraint_doesnt_stop_the_other_actions()
    {
        using var sub = new SubHarness();
        sub.Config.TosAcknowledged = true;
        var restraints = sub.Restraints();
        using var reactions = Reactions(sub, restraints);

        reactions.Fire(new ReactionRule
        {
            RestraintKind = OwnRestraintKind.Device, RestraintId = "gone",
            ItemSlot = ApiEquipSlot.Hands, ItemId = SubHarness.OtherGloves,
        });

        Assert.Empty(restraints.Worn);
        Assert.Equal(SubHarness.OtherGloves, sub.On(ApiEquipSlot.Hands));
    }
}
