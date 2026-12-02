using System.Globalization;
using Talt.Core.Saves;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Saves;

/// <summary>
/// Saves from before feature 023: every vehicle's old line becomes its own destination list, identical ones shared
/// (T017, contracts/save-sections.md). Expectations come from the pre-023 build (Fixtures/line-migration.txt).
/// </summary>
public sealed class LineMigrationTests
{
    public static TheoryData<string> Fixtures => new() { "rich-modes.talt", "rich-intermodal.talt", "rich-statistics.talt" };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryVehicleKeepsItsOldStops_AndIdenticalOnesShareARoute(string fixture)
    {
        var (expected, routes) = Expected(fixture);
        var result = SaveGame.Load(Path(fixture));
        Assert.True(result.Succeeded, result.Problem);
        var simulation = result.Simulation!;
        var lists = simulation.RoadVehicles!.Lists;
        Assert.Equal(routes, lists.Count);
        foreach (var (kind, ordinal, index, rows) in expected)
        {
            var (list, stopIndex, mode, hasLastYear, traffic) = Vehicle(simulation, kind, ordinal - 1);
            Assert.True(rows.AsSpan().SequenceEqual(lists.RowsOf(list)), $"{kind} {ordinal}: destinations");
            Assert.Equal(index, stopIndex);
            Assert.Equal(mode, lists.ModeOf(list));
            Assert.False(hasLastYear); // Statistics start over (spec FR-016).
            Assert.Equal(default, traffic);
        }
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void MigrationIsDeterministic_AndTheGameRoundTrips(string fixture)
    {
        var first = SaveGame.Load(Path(fixture)).Simulation!;
        var second = SaveGame.Load(Path(fixture)).Simulation!;
        Assert.Equal(first.ComputeFingerprint(), second.ComputeFingerprint());
        RoundTrip.AssertContinuesIdentically(first, RoundTrip.SaveAndLoad(first), 400);
    }

    [Fact]
    public void CompanyTotalsAndHistoryAreUnchanged()
    {
        var result = SaveGame.Load(Path("rich-statistics.talt"));
        var simulation = result.Simulation!;
        var player = simulation.Construction!.Player;

        // The migration touches vehicles and lists only: money and the company ledger are what the save held.
        var restored = RoundTrip.SaveAndLoad(simulation);
        Assert.Equal(player.Balance, restored.Construction!.Player.Balance);
        Assert.Equal(player.Ledger!.Month(0, 0), restored.Construction.Player.Ledger!.Month(0, 0));
    }

    private static (int List, int StopIndex, ServiceMode Mode, bool HasLastYear, VehicleTraffic Traffic) Vehicle(GameSimulation simulation, string kind, int slot)
    {
        switch (kind)
        {
            case "road":
                var road = simulation.RoadVehicles!;
                return (road.ListAt(slot), road.StopIndexAt(slot), ServiceMode.Road, road.HasPreviousYearAt(slot), default);
            case "train":
                var train = simulation.Trains!.TrainAt(slot);
                return (train.ListId, train.StopIndex, ServiceMode.Rail, train.HasLastYear, train.Traffic);
            default:
                var fleet = simulation.Intermodal!;
                var v = fleet.At(slot);
                return (v.ListId, v.StopIndex, fleet.ModeOf(v), v.HasLastYear, v.Traffic);
        }
    }

    private static (List<(string Kind, int Ordinal, int Index, Destination[] Rows)> Vehicles, int Routes) Expected(string fixture)
    {
        var vehicles = new List<(string, int, int, Destination[])>();
        var routes = -1;
        var inside = false;
        foreach (var line in File.ReadLines(Path("line-migration.txt")))
        {
            if (line.StartsWith('#') || line.Length == 0)
            {
                continue;
            }

            if (line.EndsWith(':'))
            {
                inside = line == fixture + ":";
                continue;
            }

            if (!inside)
            {
                continue;
            }

            var parts = line.Split(' ');
            if (parts[0] == "routes")
            {
                routes = int.Parse(parts[1], CultureInfo.InvariantCulture);
                continue;
            }

            // <kind> <ordinal> line <id> idx <index> stops <station:rule>...
            var rows = parts[7..].Select(stop =>
            {
                var pair = stop.Split(':');
                return new Destination(int.Parse(pair[0], CultureInfo.InvariantCulture), (StopRule)int.Parse(pair[1], CultureInfo.InvariantCulture));
            }).ToArray();
            vehicles.Add((parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[5], CultureInfo.InvariantCulture), rows));
        }

        Assert.True(routes >= 0 && vehicles.Count > 0, $"no expectations for {fixture}");
        return (vehicles, routes);
    }

    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Saves", "Fixtures", name);
}
