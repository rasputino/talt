using Talt.Core.Construction;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Depot renewal and replacement of road vehicles (feature 016, US3).</summary>
public sealed class RoadReplacementTests
{
    private const int TownsmanLifeDays = 12 * 365;

    [Fact]
    public void DeferredRuleReplacesOnlyTheVehicleAtEndOfLife_DefaultTimingReplacesBoth()
    {
        var kit = VehicleKit.Flat();
        var (_, _, depot) = kit.Corridor();
        var young = kit.Slot(kit.Buy(depot));
        var old = kit.Slot(kit.Buy(depot));
        kit.Vehicles.SetAgeDays(old, TownsmanLifeDays);

        Assert.True(kit.Run(new SetReplacementCommand(Company.PlayerId, false, "bus-townsman", "bus-voltline", true, false)).Succeeded);
        kit.Vehicles.ReplaceInDepot(young);
        kit.Vehicles.ReplaceInDepot(old);
        Assert.Equal("bus-townsman", kit.Vehicles.ModelAt(young).Id);
        Assert.Equal("bus-voltline", kit.Vehicles.ModelAt(old).Id);
        Assert.Equal(0, kit.Vehicles.AgeDaysAt(old));

        Assert.True(kit.Run(new SetReplacementCommand(Company.PlayerId, false, "bus-townsman", "bus-voltline", false, false)).Succeeded);
        kit.Vehicles.ReplaceInDepot(young);
        Assert.Equal("bus-voltline", kit.Vehicles.ModelAt(young).Id);
    }

    [Fact]
    public void RetiredModelWithoutSuccessorNotifiesOnce_ThenTheChosenSuccessorApplies()
    {
        var kit = VehicleKit.Flat();
        var (_, _, depot) = kit.Corridor();
        var slot = kit.Slot(kit.Buy(depot));
        kit.Vehicles.SetAgeDays(slot, TownsmanLifeDays);
        Assert.True(kit.Run(new SetReplacementCommand(Company.PlayerId, false, "bus-townsman", "", false, true)).Succeeded);
        Drain(kit);
        var before = kit.State.Player.Balance;

        kit.State.Year = 1979; // The Townsman's last sale year is 1978.
        kit.Vehicles.ReplaceInDepot(slot);
        kit.Vehicles.ReplaceInDepot(slot);
        Assert.Equal(1, CountRenewalNotices(kit));
        Assert.Equal("bus-townsman", kit.Vehicles.ModelAt(slot).Id);
        Assert.Equal(before, kit.State.Player.Balance);

        kit.State.Player.RoadReplacements.Set("bus-townsman", new ReplacementRule("bus-voltline", false, true));
        kit.Vehicles.ReplaceInDepot(slot);
        Assert.Equal("bus-voltline", kit.Vehicles.ModelAt(slot).Id);
        Assert.Equal(0, CountRenewalNotices(kit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RetiredSuccessorFallsBackToSameModelRenewalOrNotifies(bool renew)
    {
        var kit = VehicleKit.Flat();
        var (_, _, depot) = kit.Corridor();
        var slot = kit.Slot(kit.Buy(depot, "bus-voltline"));
        kit.Vehicles.SetAgeDays(slot, 15 * 365);
        // A rule restored from a save after its successor retired (the Copperfin is sold 1952-1994).
        kit.State.Player.RoadReplacements.Set("bus-voltline", new ReplacementRule("bus-copperfin", false, renew));
        Drain(kit);

        kit.State.Year = 1995;
        kit.Vehicles.ReplaceInDepot(slot);
        Assert.Equal("bus-voltline", kit.Vehicles.ModelAt(slot).Id);
        Assert.Equal(renew ? 0 : 15 * 365, kit.Vehicles.AgeDaysAt(slot));
        Assert.Equal(renew ? 0 : 1, CountRenewalNotices(kit));
    }

    [Fact]
    public void UnaffordableExchangeLeavesVehicleAndFundsUnchanged()
    {
        var kit = VehicleKit.Flat();
        var (_, _, depot) = kit.Corridor();
        var slot = kit.Slot(kit.Buy(depot));
        var company = kit.State.Player;
        company.Spend(company.Balance);
        Assert.True(kit.Run(new SetReplacementCommand(Company.PlayerId, false, "bus-townsman", "bus-voltline", false, false)).Succeeded);

        kit.Vehicles.ReplaceInDepot(slot);
        Assert.Equal("bus-townsman", kit.Vehicles.ModelAt(slot).Id);
        Assert.Equal(0, company.Balance);
        Talt.Tests.Support.AllocationAssert.NoSteadyStateAllocations(() => kit.Vehicles.ReplaceInDepot(slot), 100,
            "road depot replacement evaluation");
    }

    private static void Drain(VehicleKit kit)
    {
        while (kit.Vehicles.Notices.TryDequeue(out _))
        {
        }
    }

    private static int CountRenewalNotices(VehicleKit kit)
    {
        var count = 0;
        while (kit.Vehicles.Notices.TryDequeue(out var notice))
        {
            count += notice.Kind == VehicleNoticeKind.RenewalDue ? 1 : 0;
        }

        return count;
    }
}
