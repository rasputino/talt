using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Roads;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Tests.Construction;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Road vehicle test helpers: a flat hand-made map, commands applied at once, ticks with the invariant check.</summary>
internal sealed class VehicleKit
{
    public VehicleKit(GameSimulation simulation)
    {
        Simulation = simulation;
        Simulation.CommandProcessed += processed => Last = processed.Result;
    }

    public GameSimulation Simulation { get; }

    public ConstructionState State => Simulation.Construction!;

    public RoadVehicleSystem Vehicles => Simulation.RoadVehicles!;

    public StationRegistry Stations => Simulation.Stations!;

    public CommandResult Last { get; private set; }

    /// <summary>A flat map with no towns or industries.</summary>
    public static VehicleKit Flat(int size = 64, long balance = 100_000_000) => On(new TestMap(size), balance);

    /// <summary>A hand-made map with no towns or industries.</summary>
    public static VehicleKit On(TestMap map, long balance = 100_000_000)
    {
        var size = map.Size;
        var data = map.Build();
        var settings = new ScenarioSettings(Seed: 3, StartYear: 1950, MapSizeTiles: size, RoadSpacing: 16, RoadRemovalChancePerMille: 0,
            VehicleCount: 0, LineCount: 1, Map: data.Settings);
        return new VehicleKit(GameSimulation.Create(settings, data, rules: TestMap.Rules with { StartingBalance = balance }));
    }

    public CommandResult Run(ISimulationCommand command)
    {
        Simulation.Submit(command);
        Simulation.ProcessPendingCommands();
        return Last;
    }

    public void Road(int x0, int z0, int x1, int z1) =>
        Assert.True(Run(new BuildRoadCommand(Company.PlayerId, "paved", x0, z0, x1, z1)).Succeeded, Last.ReasonCode);

    /// <summary>Builds a bay or drive-through stop and returns its station id.</summary>
    public int Stop(string piece, int x, int z)
    {
        Assert.True(Run(new BuildStationCommand(Company.PlayerId, piece, x, z)).Succeeded, Last.ReasonCode);
        Assert.True(Stations.TryGetStationAt(x, z, out var id));
        return id;
    }

    public int Depot(int x, int z)
    {
        Assert.True(Run(new BuildDepotCommand(Company.PlayerId, x, z)).Succeeded, Last.ReasonCode);
        Assert.True(Vehicles.Depots.TryGetAt(State.Map.Index(x, z), out var id));
        return id;
    }

    public int Buy(int depot, string model = "bus-townsman", string cargo = "")
    {
        Assert.True(Run(new BuyVehicleCommand(Company.PlayerId, depot, model, cargo)).Succeeded, Last.ReasonCode);
        return Vehicles.LastCreatedId;
    }

    /// <summary>
    /// Gives each vehicle the destinations (the first by edits, the others by copying it) and starts it; returns the
    /// shared list id (the route), or −1 without vehicles.
    /// </summary>
    public int Line(int[] stations, params int[] vehicles)
    {
        for (var i = 0; i < vehicles.Length; i++)
        {
            var self = new VehicleRef(FleetKind.Road, vehicles[i]);
            if (i == 0)
            {
                foreach (var edit in EditDestinationsCommand.Append(Company.PlayerId, self, stations))
                {
                    Assert.True(Run(edit).Succeeded, Last.ReasonCode);
                }
            }
            else
            {
                Assert.True(Run(new CopyDestinationsCommand(Company.PlayerId, self, new VehicleRef(FleetKind.Road, vehicles[0]))).Succeeded, Last.ReasonCode);
            }

            Assert.True(Run(new StartVehicleCommand(Company.PlayerId, vehicles[i], Start: true)).Succeeded, Last.ReasonCode);
        }

        return vehicles.Length == 0 ? -1 : Vehicles.ListAt(Vehicles.SlotOf(vehicles[0]));
    }

    public int Slot(int vehicleId) => Vehicles.SlotOf(vehicleId);

    /// <summary>Runs ticks, checking the invariants after every one.</summary>
    public void Ticks(int ticks, bool parallel = true)
    {
        for (var i = 0; i < ticks; i++)
        {
            Simulation.Tick(parallel);
            var problem = Vehicles.CheckInvariants();
            Assert.True(problem is null, $"tick {Simulation.CurrentTick}: {problem}");
        }
    }

    public void Days(int days, bool parallel = true) => Ticks(days * GameClock.TicksPerDay, parallel);

    /// <summary>
    /// A straight east-west road on z = 20 from x = 8 to x = 48 with a bus bay south of each end and a depot south of the
    /// middle; returns (west stop, east stop, depot).
    /// </summary>
    public (int West, int East, int Depot) Corridor()
    {
        Road(8, 20, 48, 20);
        var west = Stop("bus-bay", 8, 21);
        var east = Stop("bus-bay", 48, 21);
        var depot = Depot(28, 21);
        return (west, east, depot);
    }
}
