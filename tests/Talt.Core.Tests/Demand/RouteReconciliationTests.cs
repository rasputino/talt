using Talt.Core.Construction;
using Talt.Core.Roads;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Demand;

/// <summary>
/// Feature 017 (SC-002): buses carry destination passengers from A to C over lines A–B and B–C, changing at B. An
/// independent tally of every delivery and of every bus's earnings reconciles the company's monthly and annual final
/// deliveries and each line's operating result, across month and year boundaries.
/// </summary>
public sealed class RouteReconciliationTests
{
    private sealed class Tally(IDeliveryListener? inner, GameSimulation simulation, int origin, int destination) : IDeliveryListener
    {
        public Dictionary<(int Year, int Month, int Cargo), long> ByMonth { get; } = [];

        public long Journeys { get; private set; }

        public void OnDelivered(in CargoDelivery delivery)
        {
            if (delivery.ConsumerKind != DeliveryConsumer.DebugService)
            {
                var key = (simulation.Date.Year, simulation.Date.Month, delivery.Cargo);
                ByMonth[key] = ByMonth.GetValueOrDefault(key) + delivery.Amount;
                if (delivery.OriginStation == origin && delivery.DestinationStation == destination)
                {
                    Journeys += delivery.Amount;
                }
            }

            inner?.OnDelivered(delivery);
        }
    }

    [Fact]
    public void TransferJourneyReconcilesLineAccountsAndCompanyDeliveries()
    {
        var d = DemandKit.ThreeTowns(seed: 1);
        var simulation = d.Kit.Simulation;

        // The kit's towns are not joined by road: connect A–B and B–C so both lines' buses can drive their legs.
        Assert.True(Connect(d, d.TownA, d.TownB) && Connect(d, d.TownB, d.TownC), d.Kit.Last.ReasonCode);
        var tally = new Tally(d.Stations.DeliveryListener, simulation, d.A, d.C);
        d.Stations.DeliveryListener = tally;
        var vehicles = d.Vehicles;
        for (var slot = 0; slot < vehicles.Count; slot++)
        {
            Assert.True(d.Kit.Run(new StartVehicleCommand(Company.PlayerId, vehicles.IdAt(slot), Start: true)).Succeeded);
        }

        foreach (var stop in new[] { d.A, d.B, d.C })
        {
            d.Stations.MarkServed(stop, d.Passengers);
        }

        // The 1950 buses are slow on these long roads; 500 days also cross the 1950 year end.
        d.Kit.Days(500);
        Assert.True(d.Stations.DirectedTransferred > 0, "passengers for C changed buses at B");
        Assert.True(tally.Journeys > 0, "passengers from A reached C");

        // Company final deliveries: each delivery is counted once, in the month and the year in which it happened.
        var ledger = simulation.Construction!.Player.Ledger!;
        Assert.True(ledger.YearCount >= 2);
        var reconciled = 0L;
        for (var back = 0; back < ledger.MonthCount; back++)
        {
            var (year, month) = ledger.MonthDate(back);
            for (var cargo = 0; cargo < simulation.Content.CargoCount; cargo++)
            {
                var expected = tally.ByMonth.GetValueOrDefault((year, month, cargo));
                Assert.Equal(expected, ledger.MonthDelivered(back, cargo));
                reconciled += expected;
            }
        }

        Assert.Equal(tally.ByMonth.Values.Sum(), reconciled); // every tallied month is still in the 24-month ring
        for (var back = 0; back < ledger.YearCount; back++)
        {
            var year = ledger.YearNumber(back);
            for (var cargo = 0; cargo < simulation.Content.CargoCount; cargo++)
            {
                var expected = tally.ByMonth.Where(e => e.Key.Year == year && e.Key.Cargo == cargo).Sum(e => e.Value);
                Assert.Equal(expected, ledger.YearDelivered(back, cargo));
            }
        }

        // Line accounts: each line's result is what its own buses earned and spent on that leg, including the transfer
        // credit the first leg earns at B and the share the second leg gives up at C, for the open and the closed year.
        var thisYear = new Dictionary<int, long>();
        var lastYear = new Dictionary<int, long>();
        for (var slot = 0; slot < vehicles.Count; slot++)
        {
            var line = vehicles.ListAt(slot);
            thisYear[line] = thisYear.GetValueOrDefault(line) + vehicles.ProfitThisYearAt(slot);
            lastYear[line] = lastYear.GetValueOrDefault(line) + vehicles.ProfitLastYearAt(slot);
        }

        var routes = new RouteSummaries();
        routes.Refresh(d.Kit.Simulation);
        foreach (var line in new[] { d.LineAB, d.LineBC })
        {
            Assert.Equal(thisYear[line], routes[line].Current.Profit);
            Assert.True(routes[line].HasPrevious);
            Assert.Equal(lastYear[line], routes[line].Previous.Profit);
            Assert.True(routes[line].Previous.Passengers + routes[line].Current.Passengers > 0);
        }
    }

    // Town centres may be buildings or town property: try nearby end tiles, nearest first, until a road plan is valid.
    private static bool Connect(DemandKit d, int from, int to)
    {
        var (ax, az) = d.Kit.Simulation.Towns!.CentreOf(from);
        var (bx, bz) = d.Kit.Simulation.Towns!.CentreOf(to);
        for (var r = 0; r <= 4; r++)
        {
            for (var i = -r; i <= r; i++)
            {
                foreach (var (sx, sz, ex, ez) in new[] { (ax + i, az - r, bx + i, bz + r), (ax - r, az + i, bx + r, bz - i), (ax + i, az + r, bx - i, bz - r), (ax + r, az + i, bx - r, bz + i) })
                {
                    if (d.Kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", sx, sz, ex, ez)).Succeeded)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
