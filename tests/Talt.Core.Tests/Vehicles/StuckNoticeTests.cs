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
}
