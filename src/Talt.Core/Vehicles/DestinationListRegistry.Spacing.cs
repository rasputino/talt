namespace Talt.Core.Vehicles;

public sealed partial class DestinationListRegistry
{
    /// <summary>Vehicles of the list in service at the last recount (research R7).</summary>
    public int InServiceOf(int id) => Get(id).InService;

    /// <summary>Measured round trip of the list in ticks, 0 while unknown (research R7).</summary>
    public long RoundTripOf(int id) => Get(id).RoundTripTicks;

    /// <summary>Tick of the list's last departure from its first destination, −1 none.</summary>
    public long LastDepartureOf(int id) => Get(id).LastDeparture;

    /// <summary>
    /// Ticks a vehicle of the list ready to leave its first destination at <paramref name="tick"/> still has to wait to
    /// keep spacing (spec FR-017a/b); 0 means it may leave. Never more than the remainder of the target gap.
    /// </summary>
    public long SpacingWait(int id, long tick)
    {
        if (!Exists(id))
        {
            return 0;
        }

        var list = _byId[id]!;
        if (list.InService < 2 || list.RoundTripTicks <= 0 || list.LastDeparture < 0)
        {
            return 0;
        }

        var gap = list.RoundTripTicks / list.InService;
        var elapsed = tick - list.LastDeparture;
        return elapsed >= gap ? 0 : gap - elapsed;
    }

    /// <summary>A vehicle of the list leaves its first destination at <paramref name="tick"/>.</summary>
    public void RecordDeparture(int id, long tick)
    {
        if (Exists(id))
        {
            _byId[id]!.LastDeparture = tick;
        }
    }

    /// <summary>
    /// A vehicle of the list is back at its first destination <paramref name="loopTicks"/> after leaving it, folded
    /// into the round trip with a 3:1 integer moving average (research R7). Measured from departure to arrival, so
    /// time spent waiting for spacing never lengthens the round trip it is computed from.
    /// </summary>
    public void RecordLoop(int id, long loopTicks)
    {
        if (Exists(id) && loopTicks > 0)
        {
            var list = _byId[id]!;
            list.RoundTripTicks = list.RoundTripTicks == 0 ? loopTicks : ((3 * list.RoundTripTicks) + loopTicks) / 4;
        }
    }

    /// <summary>Clears every list's in-service count before a recount.</summary>
    public void BeginInServiceRecount()
    {
        foreach (var id in _live)
        {
            _byId[id]!.InService = 0;
        }
    }

    /// <summary>Counts one vehicle of the list as in service during a recount; −1 is ignored.</summary>
    public void CountInService(int id)
    {
        if (Exists(id))
        {
            _byId[id]!.InService++;
        }
    }
}
