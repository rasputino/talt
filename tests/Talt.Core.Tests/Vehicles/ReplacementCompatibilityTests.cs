using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Tests.Rails;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

public sealed class ReplacementCompatibilityTests
{
    private static VehicleModel Road(string id) => VehicleRules.Default.Models[VehicleRules.Default.FindModel(id)];

    private static RollingStockModel Rail(string id) => RailRules.Default.Models[RailRules.Default.FindModel(id)];

    [Theory]
    [InlineData("bus-townsman", "bus-voltline", 1950, true)]
    [InlineData("bus-townsman", "bus-copperfin", 1960, true)]
    [InlineData("truck-tipper", "truck-ridgewell", 1980, true)]
    [InlineData("truck-box", "truck-bracken", 2020, true)]
    [InlineData("bus-townsman", "bus-copperfin", 2000, false)] // target retired
    [InlineData("bus-townsman", "bus-glasswing", 2000, false)] // target not on sale yet
    [InlineData("bus-voltline", "bus-townsman", 1950, false)] // target older
    [InlineData("bus-townsman", "bus-townsman", 1950, false)] // same model
    [InlineData("bus-townsman", "truck-ridgewell", 1980, false)] // bus by truck
    [InlineData("truck-tipper", "truck-tidewell", 2000, false)] // bulk by tanker
    [InlineData("truck-tanker", "truck-bracken", 2020, false)] // tanker by box
    public void RoadPairs(string source, string target, int year, bool expected) =>
        Assert.Equal(expected, ReplacementCompatibility.CanReplace(Road(source), Road(target), year));

    [Theory]
    [InlineData("loco-ironhorse", "loco-ridgeforge", 1985, true)]
    [InlineData("loco-ironhorse", "loco-meridian", 1950, true)]
    [InlineData("wagon-hopper", "wagon-deepwell", 1985, true)]
    [InlineData("wagon-coach", "wagon-clearview", 1990, true)]
    [InlineData("railcar-swift", "railcar-finchmere", 1970, true)]
    [InlineData("loco-ironhorse", "loco-meridian", 2000, false)] // target retired
    [InlineData("loco-meridian", "loco-ironhorse", 1950, false)] // target older
    [InlineData("wagon-hopper", "wagon-clearview", 1990, false)] // bulk by passengers
    [InlineData("wagon-coach", "railcar-finchmere", 1970, false)] // wagon by locomotive
    [InlineData("loco-ironhorse", "railcar-finchmere", 1970, false)] // cargo-less locomotive by railcar
    [InlineData("railcar-swift", "loco-aurora", 1970, false)] // railcar by cargo-less locomotive
    public void RailPairs(string source, string target, int year, bool expected) =>
        Assert.Equal(expected, ReplacementCompatibility.CanReplace(Rail(source), Rail(target), year));

    /// <summary>
    /// The road rule is by cargo category; with validated data that is the same as the depot catalog's earlier filter
    /// (same kind and overlapping cargo), because categories partition the cargo and buses carry passengers.
    /// </summary>
    [Fact]
    public void RoadCategoryMatchesKindAndCargoOverlap()
    {
        foreach (var source in VehicleRules.Default.Models)
        {
            foreach (var target in VehicleRules.Default.Models)
            {
                var byCategory = source.CargoCategory == target.CargoCategory;
                var byMask = source.Kind == target.Kind && (source.CargoMask & target.CargoMask) != 0;
                Assert.True(byCategory == byMask, $"{source.Id} -> {target.Id}");
            }
        }
    }

    /// <summary>Every target the depot catalog lists is accepted by the command, and every accepted target is listed.</summary>
    [Theory]
    [InlineData(1850)]
    [InlineData(1935)]
    [InlineData(1960)]
    [InlineData(1985)]
    [InlineData(2001)]
    [InlineData(2040)]
    [InlineData(2060)]
    public void ListedTargetsAreExactlyTheValidOnes(int year)
    {
        var simulation = new RailKit(startYear: year).Simulation;
        Assert.Equal(year, simulation.Date.Year);
        var road = simulation.RoadVehicles!.Rules;
        var rail = simulation.Trains!.Rules;
        var listed = 0;
        foreach (var source in road.Models)
        {
            var targets = ReplacementCompatibility.Targets(road, source, year).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            listed += targets.Count;
            foreach (var target in road.Models)
            {
                var result = new SetReplacementCommand(Company.PlayerId, false, source.Id, target.Id, false, false).Validate(simulation);
                Assert.True(targets.Contains(target.Id) == result.Succeeded, $"road {source.Id} -> {target.Id} in {year}: {result.ReasonCode}");
            }
        }

        foreach (var source in rail.Models)
        {
            var targets = ReplacementCompatibility.Targets(rail, source, year).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            listed += targets.Count;
            foreach (var target in rail.Models)
            {
                var result = new SetReplacementCommand(Company.PlayerId, true, source.Id, target.Id, false, false).Validate(simulation);
                Assert.True(targets.Contains(target.Id) == result.Succeeded, $"rail {source.Id} -> {target.Id} in {year}: {result.ReasonCode}");
            }
        }

        Assert.True(year == 1850 || listed > 0, $"no replacement targets at all in {year}");
    }
}
