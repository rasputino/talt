using Talt.Core.Construction;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;
using Talt.Tests.Support;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Per-vehicle statistics and route sums (feature 023, T006, data-model.md VehicleYearStatistics).</summary>
public sealed class VehicleStatisticsTests
{
    [Fact]
    public void TrafficIsCapacityWeighted_AndLoadPercentRounds()
    {
        var traffic = default(VehicleTraffic);
        Assert.Null(VehicleYearStatistics.Of(0, traffic).LoadPercent);
        traffic = traffic.WithDistance(9, 20, 20).WithDistance(1, 0, 20).WithBoarding(20, passengers: true).WithBoarding(5, passengers: false);
        var actual = VehicleYearStatistics.Of(123, traffic);
        Assert.Equal(90, actual.LoadPercent);
        Assert.Equal(new VehicleYearStatistics(123, 20, 5, 180, 200), actual);
        Assert.Equal(traffic, traffic.WithBoarding(0, true).WithDistance(0, 5, 5));
        Assert.Equal(new VehicleYearStatistics(246, 40, 10, 360, 400), actual.Plus(actual));
    }

    [Fact]
    public void OccupancyFollowsMergingPartialUnloadingAndClearingTheHold()
    {
        var hold = new CargoHold();
        var first = new HeldCargo(0, 7, 1, -1, 2, 3);
        hold.Add(first);
        hold.Add(first with { Amount = 2 });
        hold.Add(first with { Origin = 4, Amount = 5 });
        Assert.Equal(14, hold.Total);
        hold.SetAmount(0, 4);
        Assert.Equal(9, hold.Total);
        hold.SetPart(0, 0, 0);
        Assert.Equal(5, hold.Total);
        hold.Clear();
        Assert.Equal(0, hold.Total);
    }

    [Fact]
    public void RoadDistanceMatchesEveryMovement_AndTheYearClosesPerVehicle()
    {
        var (kit, a, b, depot) = EarningTests.TownLine();
        var fleet = kit.Simulation.RoadVehicles!;
        Assert.True(kit.Run(new BuyVehicleCommand(Company.PlayerId, depot, "bus-townsman")).Succeeded);
        DestinationsKit.Give(kit.Simulation, kit.Run, FleetKind.Road, [a, b], [fleet.IdAt(0)]);
        Assert.False(fleet.HasPreviousYearAt(0));
        long occupied = 0, offered = 0;
        var firstYear = kit.Simulation.Date.Year;
        while (kit.Simulation.Date.Year == firstYear)
        {
            var before = fleet.TotalDistance;
            var serving = fleet.TargetKindAt(0) == VehicleTargetKind.Stop;
            var load = fleet.HoldAt(0).Total;
            kit.Simulation.Tick(false);
            var distance = serving ? fleet.TotalDistance - before : 0;
            occupied += distance * load;
            offered += distance * fleet.ModelAt(0).Capacity;
            if (kit.Simulation.Date.Year == firstYear)
            {
                var live = fleet.CurrentYearAt(0);
                Assert.Equal(occupied, live.OccupiedDistance);
                Assert.Equal(offered, live.CapacityDistance);
                Assert.Equal(fleet.ProfitThisYearAt(0), live.Profit);
            }
        }

        Assert.True(occupied > 0);
        Assert.True(fleet.HasPreviousYearAt(0));
        Assert.Equal(occupied, fleet.PreviousYearAt(0).OccupiedDistance);
        Assert.Equal(offered, fleet.PreviousYearAt(0).CapacityDistance);
        Assert.Equal(0, fleet.CurrentYearAt(0).CapacityDistance);
    }

    [Fact]
    public void SellingAnotherVehicleKeepsTheSwappedVehiclesStatistics()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var sold = kit.Buy(depot);
        var moving = kit.Buy(depot);
        kit.Line([west, east], moving);
        kit.Days(1);
        var before = kit.Vehicles.CurrentYearAt(kit.Slot(moving));
        Assert.True(before.CapacityDistance > 0);
        Assert.True(kit.Run(new SellVehicleCommand(Company.PlayerId, sold)).Succeeded);
        Assert.Equal(0, kit.Slot(moving));
        Assert.Equal(before, kit.Vehicles.CurrentYearAt(0));
        kit.Days(1);
        Assert.True(kit.Vehicles.CurrentYearAt(0).CapacityDistance > before.CapacityDistance);
    }

    [Fact]
    public void StatisticsStayWithTheVehicle_WhenItsDestinationsChange_AndRoutesSumTheirVehicles()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var bus = kit.Buy(depot);
        var other = kit.Buy(depot);
        var shared = kit.Line([west, east], bus, other);
        kit.Days(10);
        var routes = new RouteSummaries();
        routes.Refresh(kit.Simulation);
        var mine = kit.Vehicles.CurrentYearAt(kit.Slot(bus));
        var theirs = kit.Vehicles.CurrentYearAt(kit.Slot(other));
        Assert.Equal(2, routes[shared].Vehicles);
        Assert.Equal(mine.Plus(theirs), routes[shared].Current);
        Assert.True(mine.CapacityDistance > 0);

        // A different list: the bus keeps what it carried (FR-016); the old route keeps only the other bus.
        Assert.True(kit.Run(new EditDestinationsCommand(Company.PlayerId, new VehicleRef(FleetKind.Road, bus), DestinationEdit.Move, 0, To: 1)).Succeeded);
        var own = kit.Vehicles.ListAt(kit.Slot(bus));
        Assert.NotEqual(shared, own);
        Assert.Equal(mine, kit.Vehicles.CurrentYearAt(kit.Slot(bus)));
        routes.Refresh(kit.Simulation);
        Assert.Equal(1, routes[shared].Vehicles);
        Assert.Equal(theirs, routes[shared].Current);
        Assert.Equal(mine, routes[own].Current);
        Assert.False(routes[own].HasPrevious);
    }

    [Fact]
    public void TrainsCloseTheirYear()
    {
        var (kit, a, b, depot) = Rails.TrainMovementTests.Corridor();
        var id = kit.Train(depot);
        kit.Line([a, b], id);
        var train = kit.Trains.Find(id)!;
        kit.Ticks(4 * GameClock.TicksPerDay);
        Assert.True(train.Traffic.CapacityDistance > 0);
        var traffic = train.Traffic;
        var profit = train.ProfitThisYear;
        kit.Trains.AdvanceYear(kit.Simulation.Date);
        Assert.True(train.HasLastYear);
        Assert.Equal(traffic, train.TrafficLastYear);
        Assert.Equal(profit, train.ProfitLastYear);
        Assert.Equal(default, train.Traffic);
    }

    [Fact]
    public void DrivingOnWarmedLanesDoesNotAllocate()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        kit.Line([west, east], kit.Buy(depot));
        kit.Days(40);
        var distance = kit.Vehicles.TotalDistance;
        AllocationAssert.NoSteadyStateAllocations(() => kit.Simulation.Tick(parallel: false), 40, "road tick on warmed lanes");
        Assert.True(kit.Vehicles.TotalDistance > distance);
    }

    [Fact]
    public void RecordingTrafficAndSpacingDoNotAllocate()
    {
        var lists = new DestinationListRegistry();
        var id = lists.Acquire(0, ServiceMode.Road, [new Destination(1, StopRule.LoadIfAvailable), new Destination(2, StopRule.LoadIfAvailable)]);
        var traffic = default(VehicleTraffic);
        long tick = 0;
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            traffic = traffic.WithDistance(1000, 4, 10).WithBoarding(1, passengers: true);
            lists.SpacingWait(id, tick);
            lists.RecordDeparture(id, tick);
            lists.RecordLoop(id, 400);
            tick++;
        }, 200, "vehicle statistics and spacing");
        Assert.True(traffic.CapacityDistance > 0);
    }
}
