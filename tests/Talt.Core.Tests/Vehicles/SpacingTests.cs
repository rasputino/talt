using Talt.Core.Construction;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>
/// Automatic spacing of the vehicles of one route at its first destination (feature 023, T041, research R7, spec
/// FR-017a/b), the in-service count it divides by and route totals (T040).
/// </summary>
public sealed class SpacingTests
{
    private static (VehicleKit Kit, int List, int[] Buses) FourBuses()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var buses = new int[4];
        for (var i = 0; i < buses.Length; i++)
        {
            buses[i] = kit.Buy(depot);
        }

        return (kit, kit.Line([west, east], buses), buses);
    }

    [Fact]
    public void FourVehiclesLeaveTheFirstDestinationAboutAQuarterOfTheRoundTripApart()
    {
        var (kit, list, _) = FourBuses();
        var lists = kit.Vehicles.Lists;
        kit.Days(120); // A round trip of the corridor takes about 40 days: loops measured, buses spread.
        Assert.InRange(lists.InServiceOf(list), 2, 4); // One may be broken down or at the depot for service.
        Assert.True(lists.RoundTripOf(list) > 0, $"departure {lists.LastDepartureOf(list)}, " + string.Join("; ",
            Enumerable.Range(0, kit.Vehicles.Count).Select(s => $"{kit.Vehicles.StatusAt(s)} idx {kit.Vehicles.StopIndexAt(s)} target {kit.Vehicles.TargetIdAt(s)}")));

        var departures = new List<long>();
        var last = lists.LastDepartureOf(list);
        for (var tick = 0; tick < 160 * GameClock.TicksPerDay; tick++)
        {
            kit.Ticks(1);
            if (lists.LastDepartureOf(list) != last)
            {
                last = lists.LastDepartureOf(list);
                departures.Add(last);
            }
        }

        Assert.True(departures.Count >= 6, $"{departures.Count} departures");
        var gap = lists.RoundTripOf(list) / 4; // The largest in-service count gives the smallest target gap.
        for (var i = 1; i < departures.Count; i++)
        {
            // Never much closer than the target gap (the round trip estimate moves a little between loops).
            Assert.True(departures[i] - departures[i - 1] >= gap * 3 / 4, $"gap {departures[i] - departures[i - 1]} < target {gap}");
        }
    }

    /// <summary>
    /// Regression (T053 benchmarks): a vehicle held for spacing tried to load and leave on every tick, which made the
    /// 50 000-bus tick 50 % slower. It must keep the normal loading step rate, and its window must show the wait on
    /// every tick of it.
    /// </summary>
    [Fact]
    public void AVehicleWaitingForSpacing_LoadsAtTheStepRate_AndShowsTheWaitThroughout()
    {
        var (kit, _, buses) = FourBuses();
        var interval = kit.Vehicles.Rules.LoadIntervalTicks;
        var checkedTicks = 0;
        for (var tick = 0; tick < 200 * GameClock.TicksPerDay && checkedTicks < 10 * interval; tick++)
        {
            kit.Ticks(1);
            foreach (var bus in buses)
            {
                var slot = kit.Slot(bus);
                if (kit.Vehicles.SpacingWaitAt(slot) <= 0)
                {
                    continue;
                }

                // Follow this bus until it leaves: at most one loading step per interval, and the wait always shown.
                var steps = 0;
                var waited = 0;
                while (kit.Vehicles.StateAt(slot).Has(RoadVehicleBits.AtStop) && kit.Vehicles.StopIndexAt(slot) == 0)
                {
                    steps += kit.Vehicles.LoadTimerAt(slot) == 0 ? 1 : 0;
                    Assert.True(kit.Vehicles.SpacingWaitAt(slot) > 0 || kit.Vehicles.LoadTimerAt(slot) == 0, "the wait disappeared while waiting");
                    kit.Ticks(1);
                    waited++;
                }

                Assert.True(steps <= (waited / interval) + 2, $"{steps} loading steps in {waited} ticks (interval {interval})");
                checkedTicks += waited;
                break;
            }
        }

        Assert.True(checkedTicks >= interval, "no bus waited for spacing");
    }

    [Fact]
    public void StoppedVehiclesDoNotCount_AndALoneVehicleNeverWaits()
    {
        var (kit, list, buses) = FourBuses();
        var lists = kit.Vehicles.Lists;
        kit.Days(5);
        Assert.Equal(4, lists.InServiceOf(list));
        foreach (var bus in buses[1..])
        {
            Assert.True(kit.Run(new StartVehicleCommand(Company.PlayerId, bus, Start: false)).Succeeded);
        }

        kit.Days(2);
        Assert.Equal(1, lists.InServiceOf(list));
        Assert.Equal(0, lists.SpacingWait(list, kit.Simulation.CurrentTick));
        Assert.Equal(0, VehicleDestinations.SpacingWaitOf(kit.Simulation, new VehicleRef(FleetKind.Road, buses[0])));
    }

    [Fact]
    public void TheInServiceCountEqualsAFullScan()
    {
        var (kit, list, buses) = FourBuses();
        var random = new Talt.Core.Determinism.DeterministicRandom(41);
        for (var day = 0; day < 30; day++)
        {
            var bus = buses[random.NextInt(0, buses.Length)];
            var slot = kit.Slot(bus);
            var stopped = kit.Vehicles.StateAt(slot).Has(RoadVehicleBits.Stopped);
            kit.Run(new StartVehicleCommand(Company.PlayerId, bus, Start: stopped));
            kit.Days(1);
            var expected = 0;
            for (var s = 0; s < kit.Vehicles.Count; s++)
            {
                expected += kit.Vehicles.ListAt(s) == list && kit.Vehicles.InServiceAt(s) ? 1 : 0;
            }

            Assert.Equal(expected, kit.Vehicles.Lists.InServiceOf(list));
        }
    }

    [Fact]
    public void ParallelAndSequentialTicksMatch_WithSpacingAndEditsInFlight()
    {
        static ulong Play(bool parallel)
        {
            var (kit, _, buses) = FourBuses();
            kit.Days(20, parallel);
            var bus = new VehicleRef(FleetKind.Road, buses[2]);
            Assert.True(kit.Run(new EditDestinationsCommand(Company.PlayerId, bus, DestinationEdit.Rule, 0, Rule: StopRule.FullLoad)).Succeeded);
            kit.Days(10, parallel);
            Assert.True(kit.Run(new CopyDestinationsCommand(Company.PlayerId, bus, new VehicleRef(FleetKind.Road, buses[0]))).Succeeded);
            kit.Days(10, parallel);
            return kit.Simulation.ComputeFingerprint();
        }

        Assert.Equal(Play(false), Play(true));
    }

    [Fact]
    public void RouteTotalsSumTheirVehicles_AndLoadComesFromSummedDistances()
    {
        var (kit, list, buses) = FourBuses();
        kit.Days(30);
        var routes = new RouteSummaries();
        routes.Refresh(kit.Simulation);
        var sum = default(VehicleYearStatistics);
        foreach (var bus in buses)
        {
            sum = sum.Plus(kit.Vehicles.CurrentYearAt(kit.Slot(bus)));
        }

        var route = routes[list];
        Assert.Equal(4, route.Vehicles);
        Assert.Equal(sum, route.Current);
        Assert.False(route.HasPrevious); // No vehicle of the route has closed a year yet.
        Assert.True(sum.CapacityDistance > 0);
        Assert.Equal((int)Math.Round(sum.OccupiedDistance * 100.0 / sum.CapacityDistance, MidpointRounding.AwayFromZero), route.Current.LoadPercent);
        Assert.Equal(default, routes[list + 1]);
    }
}
