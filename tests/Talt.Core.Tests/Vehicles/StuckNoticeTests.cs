using Talt.Core.Construction;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>
/// A short wait in a queue is not a jam: a vehicle that cannot move tries to turn round after a few days and the player is
/// only told it is stuck after it has stood still much longer (vehicles.json "stuck").
/// </summary>
public class StuckNoticeTests
{
    [Fact]
    public void TheShippedRules_ReportLaterThanTheyTurnRound()
    {
        var rules = VehicleRules.Default;
        Assert.Equal(10, rules.StuckNoticeDays);
        Assert.Equal(4, rules.StuckTurnaroundDays);
        Assert.Equal(2, rules.StuckTurnaroundRetryDays);
    }

    [Fact]
    public void AVehicleThatCannotMove_IsReportedOnlyAfterTheNoticePeriod()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var front = kit.Buy(depot);
        kit.Line([west, east], front);

        // The front bus drives off towards the west stop; stop it on the road a few tiles away from the depot.
        var width = kit.State.Map.Width;
        for (var t = 0; t < 10 * GameClock.TicksPerDay; t++)
        {
            kit.Ticks(1);
            var lane = kit.Vehicles.StateAt(kit.Slot(front)).Lane;
            if (lane >= 0 && (lane / 8) % width <= 22)
            {
                break;
            }
        }

        Assert.True(kit.Run(new StartVehicleCommand(Company.PlayerId, front, Start: false)).Succeeded, kit.Last.ReasonCode);
        kit.Days(1);

        // A second bus bound for another stop on the same side leaves the depot the same way and runs into it (behind a
        // vehicle going to the same stop it would only be queueing).
        var middle = kit.Stop("bus-bay", 14, 21);
        var back = kit.Buy(depot);
        kit.Line([middle, east], back);
        while (kit.Vehicles.Notices.TryDequeue(out _))
        {
        }

        // The front one brakes to a halt; then the back one stands behind it, wanting to move.
        int Still() => kit.Vehicles.StateAt(kit.Slot(back)).StillTicks;
        for (var t = 0; t < 8 * GameClock.TicksPerDay && Still() < 10; t++)
        {
            kit.Ticks(1);
        }

        Assert.True(Still() >= 10, "the back vehicle should be held up behind the stopped one");

        // Standing right behind it near the end of the tile it cannot turn round, so it stays still: the player hears
        // nothing for the first days, and is told once it has stood still for the notice period.
        var noticeTicks = VehicleRules.Default.StuckNoticeDays * GameClock.TicksPerDay;
        var reportedAt = -1;
        for (var t = 0; t < 12 * GameClock.TicksPerDay && reportedAt < 0; t++)
        {
            kit.Ticks(1);
            while (kit.Vehicles.Notices.TryDequeue(out var notice))
            {
                if (notice.Kind == VehicleNoticeKind.Stuck && notice.VehicleId == back)
                {
                    reportedAt = Still();
                }
            }
        }

        Assert.Equal(noticeTicks, reportedAt);
        Assert.True(kit.Vehicles.StateAt(kit.Slot(back)).Has(RoadVehicleBits.Stuck));
    }

    [Fact]
    public void AQueueAtABusyStop_IsNotStuck_EvenOverSeveralTilesOrPassingThrough()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var middle = kit.Stop("bus-stop", 18, 20); // Drive-through, on the road between the depot and the west stop.

        // The first bus waits at the middle stop for a full load that never comes (no town): it blocks the stop.
        var loader = kit.Buy(depot);
        kit.Line([middle, east], loader);
        Assert.True(kit.Run(new EditDestinationsCommand(Company.PlayerId, new VehicleRef(FleetKind.Road, loader), DestinationEdit.Rule, 0,
            Rule: StopRule.FullLoad)).Succeeded, kit.Last.ReasonCode);

        // Three more buses for the same stop queue behind it, back over the next tiles; a fifth only passes through the
        // stop on its way to the west end, so it waits behind the queue.
        var queued = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            kit.Days(1);
            var bus = kit.Buy(depot);
            kit.Line([middle, east], bus);
            queued.Add(bus);
        }

        kit.Days(1);
        var passing = kit.Buy(depot);
        kit.Line([west, east], passing);
        queued.Add(passing);
        while (kit.Vehicles.Notices.TryDequeue(out _))
        {
        }

        kit.Days(VehicleRules.Default.StuckNoticeDays + 4);
        Assert.True(kit.Vehicles.StateAt(kit.Slot(loader)).Has(RoadVehicleBits.AtStop), "the first bus should still be loading");
        var width = kit.State.Map.Width;
        var tiles = new HashSet<int>();
        foreach (var bus in queued)
        {
            var state = kit.Vehicles.StateAt(kit.Slot(bus));
            Assert.True(state.Lane >= 0 && state.Speed == 0, $"bus {bus} should stand in the queue");
            Assert.True(state.StillTicks < VehicleRules.Default.StuckTurnaroundDays * GameClock.TicksPerDay, $"bus {bus} counted {state.StillTicks} ticks as stuck");
            tiles.Add((state.Lane >> 3) % width);
        }

        Assert.True(tiles.Count >= 2, "the queue should reach back over more than one tile");
        while (kit.Vehicles.Notices.TryDequeue(out var notice))
        {
            Assert.NotEqual(VehicleNoticeKind.Stuck, notice.Kind);
        }
    }
}
