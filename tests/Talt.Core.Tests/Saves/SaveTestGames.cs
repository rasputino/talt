using Talt.Core.Construction;
using Talt.Core.Finance;
using Talt.Core.Intermodal;
using Talt.Core.Maps;
using Talt.Core.Rails;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Saves;

/// <summary>
/// Games for save tests (research R13). <see cref="Rich"/> uses every system of the game: a generated map with towns and
/// industries, terraforming and roads from construction, stations, buses on lines, trains with signals, destination cargo
/// routed over both modes, ships and aircraft (feature 021), a loan, a removed station and an undo record. Later features add their state here
/// (contracts/save-sections.md, rule 5).
/// </summary>
internal static class SaveTestGames
{
    public static readonly ScenarioSettings Settings = new(
        Seed: 21,
        StartYear: 1955,
        MapSizeTiles: 256,
        VehicleCount: 0,
        Map: new MapSettings(256, 256, Seed: 21, Roughness: 20, MaxHeight: 24, WaterAmount: 10, SeaLevel: 4));

    /// <summary>A game with every system in use, run <paramref name="ticks"/> ticks after seeding.</summary>
    public static GameSimulation Rich(int ticks = 400, bool parallel = false, int startYear = 1955)
    {
        var simulation = GameSimulation.Create(Settings with { StartYear = startYear });
        simulation.Submit(new ChangeLoanCommand(Company.PlayerId, LoanMode.Borrow)); // Before the seeders switch to infinite money.
        simulation.Tick(parallel);
        Submit(simulation, VehicleSeeder.Plan(simulation, 40, spacing: 20));
        simulation.Tick(parallel);
        Submit(simulation, TrainSeeder.Plan(simulation, 12));
        simulation.Tick(parallel);

        simulation.Submit(new SetReplacementCommand(Company.PlayerId, false, simulation.RoadVehicles!.ModelAt(0).Id, string.Empty, false, true));
        simulation.Submit(new SetReplacementCommand(Company.PlayerId, true, simulation.Trains!.ModelOf(simulation.Trains.TrainAt(0).Parts[0]).Id, string.Empty, true, true));

        // A station that is built and removed again (removed-centre bookkeeping, feature 011).
        var extra = StationSeeder.Plan(simulation, 2);
        Submit(simulation, extra);
        simulation.Tick(parallel);
        if (extra.Count > 0)
        {
            simulation.Submit(new RemoveStationCommand(Company.PlayerId, extra[0].X, extra[0].Z));
        }

        simulation.Tick(parallel);
        AddWaterAndAir(simulation, parallel);
        for (var t = 0; t < ticks; t++)
        {
            simulation.Tick(parallel);
        }

        return simulation;
    }

    /// <summary>
    /// Feature 021: two connected docks with ferries, a lock and canal on the shore, and two airports with aircraft,
    /// so ships, aircraft, runway and gate ownership and waterways are in every rich save.
    /// </summary>
    private static void AddWaterAndAir(GameSimulation simulation, bool parallel)
    {
        const int player = Company.PlayerId;
        var map = simulation.Construction!.Map;
        var water = simulation.Construction.Terminals.Water;
        var route = new List<int>();
        BuildTerminalCommand? first = null;
        BuildTerminalCommand? second = null;
        for (var z = 2; z < map.Depth - 2 && second is null; z += 3)
        {
            for (var x = 2; x < map.Width - 2 && second is null; x += 3)
            {
                var dock = new BuildTerminalCommand(player, TerminalKind.Dock, x, z, x, z);
                if (!dock.Validate(simulation).Succeeded) continue;
                if (first is null)
                {
                    first = dock;
                }
                else if (Math.Abs(x - first.X) + Math.Abs(z - first.Z) >= 30
                    && water.TryFindRoute(Access(first), Access(dock), route))
                {
                    second = dock;
                }
            }
        }

        Assert.NotNull(second);
        var lockSite = FindLock(simulation);
        simulation.Submit(first!);
        simulation.Submit(second);
        simulation.Submit(lockSite.Lock);
        simulation.Submit(lockSite.Canal);
        var airports = FindAirports(simulation);
        simulation.Submit(airports.Small);
        simulation.Submit(airports.Large);
        simulation.Tick(parallel);
        Assert.Equal(6, simulation.Construction.Terminals.Facilities.Count);

        var stations = simulation.Stations!;
        int StationOf(BuildTerminalCommand command) => stations.TryGetStationAt(command.X, command.Z, out var id) ? id : -1;
        var (portA, portB) = (StationOf(first!), StationOf(second));
        var (small, large) = (StationOf(airports.Small), StationOf(airports.Large));
        simulation.Submit(new BuyIntermodalVehicleCommand(player, portA, "estuary-ferry", "passengers"));
        simulation.Submit(new BuyIntermodalVehicleCommand(player, portB, "estuary-ferry", "mail"));
        simulation.Submit(new BuyIntermodalVehicleCommand(player, small, "swift-courier", "passengers"));
        simulation.Submit(new BuyIntermodalVehicleCommand(player, large, "swift-courier", "mail"));
        simulation.Tick(parallel);
        var fleet = simulation.Intermodal!;
        Assert.Equal(4, fleet.Count);
        var lines = simulation.RoadVehicles!.Lines;
        var waterLine = lines.NextId;
        simulation.Submit(new CreateLineCommand(player, [portA, portB], IntermodalVehicleId: fleet.At(0).Id));
        simulation.Tick(parallel);
        var airLine = lines.NextId;
        simulation.Submit(new CreateLineCommand(player, [small, large], IntermodalVehicleId: fleet.At(2).Id));
        simulation.Tick(parallel);
        simulation.Submit(new AssignIntermodalLineCommand(player, fleet.At(1).Id, waterLine));
        simulation.Submit(new AssignIntermodalLineCommand(player, fleet.At(3).Id, airLine));
        simulation.Tick(parallel);
        for (var i = 0; i < fleet.Count; i++)
        {
            Assert.True(fleet.At(i).LineId >= 0, "every ship and aircraft has a line");
        }

        int Access(BuildTerminalCommand dock) => TerminalPlanner.DockAccess(simulation.Construction, map.Index(dock.X, dock.Z));
    }

    private static (BuildTerminalCommand Lock, BuildTerminalCommand Canal) FindLock(GameSimulation simulation)
    {
        var map = simulation.Construction!.Map;
        ReadOnlySpan<(int X, int Z)> directions = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        for (var z = 3; z < map.Depth - 3; z++)
        {
            for (var x = 3; x < map.Width - 3; x++)
            {
                if (!map.IsWater(map.Index(x, z))) continue;
                foreach (var (dx, dz) in directions)
                {
                    var lockCommand = new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, x, z, x + dx, z + dz);
                    var canal = new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, x + 2 * dx, z + 2 * dz, x + 2 * dx, z + 2 * dz);
                    if (lockCommand.Validate(simulation).Succeeded && canal.Validate(simulation).Succeeded
                        && map.Heights[map.Index(x + 2 * dx, z + 2 * dz)] == map.Heights[map.Index(x + dx, z + dz)])
                    {
                        return (lockCommand, canal);
                    }
                }
            }
        }

        Assert.Fail("the rich map has no shore for a lock");
        return default;
    }

    private static (BuildTerminalCommand Small, BuildTerminalCommand Large) FindAirports(GameSimulation simulation)
    {
        var map = simulation.Construction!.Map;
        BuildTerminalCommand? small = null;
        for (var z = 2; z < map.Depth - 8; z += 2)
        {
            for (var x = 2; x < map.Width - 11; x += 2)
            {
                if (small is null)
                {
                    var candidate = new BuildTerminalCommand(Company.PlayerId, TerminalKind.SmallAirport, x, z, x, z);
                    if (candidate.Validate(simulation).Succeeded) small = candidate;
                    continue;
                }

                // Far enough apart that the two footprints never touch.
                if (Math.Abs(x - small.X) + Math.Abs(z - small.Z) < 40) continue;
                var large = new BuildTerminalCommand(Company.PlayerId, TerminalKind.LargeAirport, x, z, x, z);
                if (large.Validate(simulation).Succeeded) return (small, large);
            }
        }

        Assert.Fail("the rich map has no flat ground for two airports");
        return default;
    }

    /// <summary>Ticks until <paramref name="condition"/> holds (at most <paramref name="limit"/> ticks).</summary>
    public static void RunUntil(GameSimulation simulation, Func<GameSimulation, bool> condition, int limit = 20_000, bool parallel = false)
    {
        for (var t = 0; t < limit && !condition(simulation); t++)
        {
            simulation.Tick(parallel);
        }

        Assert.True(condition(simulation), "the condition was never reached");
    }

    private static void Submit(GameSimulation simulation, IEnumerable<global::Talt.Core.Commands.ISimulationCommand> commands)
    {
        foreach (var command in commands)
        {
            simulation.Submit(command);
        }
    }
}
