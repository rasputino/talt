using Talt.Core.Simulation;

namespace Talt.Core.Vehicles;

/// <summary>A route's totals: the vehicles sharing one destination list and their summed statistics (spec FR-015).</summary>
public readonly record struct RouteSummary(int Vehicles, VehicleYearStatistics Current, VehicleYearStatistics Previous, bool HasPrevious);

/// <summary>
/// Per-route sums for the routes overview (data-model.md RouteSummaries, research R9): fills a reused array indexed by
/// list id, walking each fleet once. Called by the client at most a few times a second, never from the tick.
/// </summary>
public sealed class RouteSummaries
{
    private RouteSummary[] _byList = [];

    /// <summary>One past the highest list id of the last refresh.</summary>
    public int Length { get; private set; }

    /// <summary>The totals of a list id (all zero for ids without vehicles).</summary>
    public RouteSummary this[int listId] => (uint)listId < (uint)Length ? _byList[listId] : default;

    /// <summary>Recomputes every route's totals from the vehicles.</summary>
    public void Refresh(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (simulation.RoadVehicles is not { } road)
        {
            Length = 0;
            return;
        }

        Length = road.Lists.NextId;
        if (_byList.Length < Length)
        {
            _byList = new RouteSummary[Math.Max(Length, _byList.Length * 2)];
        }

        Array.Clear(_byList, 0, Length);
        for (var slot = 0; slot < road.Count; slot++)
        {
            Add(road.ListAt(slot), road.CurrentYearAt(slot), road.PreviousYearAt(slot), road.HasPreviousYearAt(slot));
        }

        if (simulation.Trains is { } trains)
        {
            for (var slot = 0; slot < trains.Count; slot++)
            {
                var train = trains.TrainAt(slot);
                Add(train.ListId, VehicleYearStatistics.Of(train.ProfitThisYear, train.Traffic),
                    VehicleYearStatistics.Of(train.ProfitLastYear, train.TrafficLastYear), train.HasLastYear);
            }
        }

        if (simulation.Intermodal is { } fleet)
        {
            for (var slot = 0; slot < fleet.Count; slot++)
            {
                var v = fleet.At(slot);
                Add(v.ListId, VehicleYearStatistics.Of(v.ProfitThisYear, v.Traffic), VehicleYearStatistics.Of(v.ProfitLastYear, v.TrafficLastYear),
                    v.HasLastYear);
            }
        }
    }

    private void Add(int listId, VehicleYearStatistics current, VehicleYearStatistics previous, bool hasPrevious)
    {
        if ((uint)listId >= (uint)Length)
        {
            return;
        }

        ref var sum = ref _byList[listId];
        sum = new RouteSummary(sum.Vehicles + 1, sum.Current.Plus(current), sum.Previous.Plus(previous), sum.HasPrevious || hasPrevious);
    }
}
