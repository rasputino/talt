using Talt.Core.Rails;

namespace Talt.Core.Vehicles;

/// <summary>
/// The single rule for which model may be set as the depot replacement of another (feature 016). Both
/// <see cref="SetReplacementCommand"/> and the depot catalog's target list use it, so the interface never offers a
/// target the command rejects.
/// </summary>
/// <remarks>
/// A target must be newer than the source (a later first year) and on sale in the current year. Road vehicles must
/// share the cargo category: <c>vehicles.json</c> validation puts every cargo in exactly one category and ties buses
/// to the passenger category, so the category also fixes the vehicle kind and the cargo mask. Rolling stock must share
/// the kind and carry a common cargo; locomotives without cargo (an empty mask) only match each other.
/// </remarks>
public static class ReplacementCompatibility
{
    /// <summary>True when <paramref name="target"/> may replace <paramref name="source"/> in <paramref name="year"/>.</summary>
    public static bool CanReplace(VehicleModel source, VehicleModel target, int year)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return string.Equals(source.CargoCategory, target.CargoCategory, StringComparison.Ordinal) &&
            target.FirstYear > source.FirstYear && target.AvailableIn(year);
    }

    /// <summary>True when <paramref name="target"/> may replace <paramref name="source"/> in <paramref name="year"/>.</summary>
    public static bool CanReplace(RollingStockModel source, RollingStockModel target, int year)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return source.Kind == target.Kind && (source.CargoMask == target.CargoMask || (source.CargoMask & target.CargoMask) != 0) &&
            target.FirstYear > source.FirstYear && target.AvailableIn(year);
    }

    /// <summary>The road models that may replace <paramref name="source"/> in <paramref name="year"/>, in catalog order.</summary>
    public static IEnumerable<VehicleModel> Targets(VehicleRules rules, VehicleModel source, int year)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Models.Where(target => CanReplace(source, target, year));
    }

    /// <summary>The rolling stock that may replace <paramref name="source"/> in <paramref name="year"/>, in catalog order.</summary>
    public static IEnumerable<RollingStockModel> Targets(RailRules rules, RollingStockModel source, int year)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Models.Where(target => CanReplace(source, target, year));
    }
}
