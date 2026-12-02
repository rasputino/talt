using Talt.Core.Determinism;

namespace Talt.Core.Vehicles;

/// <summary>
/// A vehicle's boardings and distance-weighted occupancy for one calendar year (feature 023, data-model.md
/// VehicleYearStatistics). Profit stays in the vehicle's own profit fields, which existed before this feature.
/// </summary>
public readonly record struct VehicleTraffic(long Passengers, long Freight, long OccupiedDistance, long CapacityDistance)
{
    internal VehicleTraffic WithBoarding(int amount, bool passengers) =>
        amount <= 0 ? this : passengers ? this with { Passengers = Passengers + amount } : this with { Freight = Freight + amount };

    internal VehicleTraffic WithDistance(long distance, int occupied, int capacity) =>
        distance <= 0 ? this : this with
        {
            OccupiedDistance = OccupiedDistance + (occupied * distance),
            CapacityDistance = CapacityDistance + (capacity * distance),
        };

    internal void AppendTo(StateHasher hasher)
    {
        hasher.Append(Passengers);
        hasher.Append(Freight);
        hasher.Append(OccupiedDistance);
        hasher.Append(CapacityDistance);
    }
}

/// <summary>
/// Operating result, boardings and distance-weighted occupancy for one calendar year, of a vehicle or summed over the
/// vehicles of a route (data-model.md VehicleYearStatistics, Route).
/// </summary>
public readonly record struct VehicleYearStatistics(long Profit, long Passengers, long Freight, long OccupiedDistance, long CapacityDistance)
{
    /// <summary>Rounded percentage of available unit-distance used, or null before any capacity was offered.</summary>
    public int? LoadPercent => CapacityDistance == 0 ? null : (int)((((Int128)OccupiedDistance * 100) + (CapacityDistance / 2)) / CapacityDistance);

    public static VehicleYearStatistics Of(long profit, VehicleTraffic traffic) =>
        new(profit, traffic.Passengers, traffic.Freight, traffic.OccupiedDistance, traffic.CapacityDistance);

    /// <summary>The sum of two statistics (route totals, spec FR-015).</summary>
    public VehicleYearStatistics Plus(VehicleYearStatistics other) => new(
        Finance.Money.Add(Profit, other.Profit), Passengers + other.Passengers, Freight + other.Freight,
        OccupiedDistance + other.OccupiedDistance, CapacityDistance + other.CapacityDistance);
}
