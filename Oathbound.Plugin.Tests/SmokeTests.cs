using Glamourer.Api.Enums;
using Oathbound.Plugin.Tests.Fakes;
using Xunit;

namespace Oathbound.Plugin.Tests;

public class SmokeTests
{
    [Fact]
    public void LockedOutfitIsEnforced()
    {
        using var sub = new SubHarness();
        var (ok, reason) = sub.Outfit.ForceApply(SubHarness.Maid);
        Assert.True(ok, reason);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        sub.SubEquips(ApiEquipSlot.Hands, SubHarness.OtherGloves);
        Assert.Equal(SubHarness.MaidGloves, sub.On(ApiEquipSlot.Hands));
        Assert.True(sub.Outfit.RevertToBase());
        Assert.Equal(SubHarness.OwnGloves, sub.On(ApiEquipSlot.Hands));
    }
}
