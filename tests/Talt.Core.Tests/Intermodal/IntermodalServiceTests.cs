using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Determinism;
using Talt.Core.Intermodal;
using Talt.Core.Maps;
using Talt.Core.Saves;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Tests.Construction;
using Talt.Core.Tests.Saves;
using Talt.Core.Tests.Stations;
using Talt.Core.Vehicles;
using Talt.Tests.Support;

namespace Talt.Core.Tests.Intermodal;

public sealed class IntermodalServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MidJourneySaveContinuesWithTheSameCargoOrdersAndFingerprint(bool air)
    {
        var (kit, a, b) = Terminals(air);
        var first = Start(kit, a, b, air ? "swift-courier" : "estuary-ferry", "mail");
        var cargo = kit.Cargo("mail");
        var feeder = new CargoHold();
        feeder.Add(new HeldCargo(cargo, 7, a, -1, -1, 0));
        Assert.Equal(7, kit.Stations.Unload(a, feeder, UnloadMode.Transfer).Transferred);
        Apply(kit, new EditDestinationsCommand(Company.PlayerId, Ref(first), DestinationEdit.Rule, 1, Rule: StopRule.UnloadOnly));
        var v = kit.Simulation.Intermodal!.At(0);
        for (var t = 0; t < 1000 && v.Phase != (air ? IntermodalPhase.TakingOff : IntermodalPhase.Sailing); t++)
            kit.Simulation.Tick(false);
        Assert.Equal(air ? IntermodalPhase.TakingOff : IntermodalPhase.Sailing, v.Phase);
        Assert.Equal(7, v.Hold.Total);

        using var stream = new MemoryStream(RoundTrip.SaveBytes(kit.Simulation));
        var restored = SaveGame.Load(stream, new SaveLoadOptions(Rules: kit.State.Rules));
        Assert.True(restored.Succeeded, restored.Problem);
        var copy = restored.Simulation!;
        RoundTrip.AssertSameSections(kit.Simulation, copy);
        for (var t = 0; t < 2500 && kit.Stations.WaitingAt(b, cargo) == 0; t++)
        {
            kit.Simulation.Tick(false);
            copy.Tick(true);
        }

        Assert.Equal(7, kit.Stations.WaitingAt(b, cargo));
        Assert.Equal(0, v.Hold.Total);
        var stats = v.Traffic;
        Assert.Equal(7, stats.Freight);
        Assert.True(stats.CapacityDistance > 0);
        Assert.Equal(kit.Simulation.ComputeFingerprint(), copy.ComputeFingerprint());
    }

    [Fact]
    public void OpposingShipsKeepLockOrderAcrossSaveAndUnrelatedConstruction()
    {
        var map = new TestMap();
        for (var x = 5; x <= 24; x++) map.Water(x, 6, 9, x <= 14 ? 10 : 11);
        var kit = StationKit.Flat(map);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, 14, 6, 15, 6));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 5, 5, 5, 5));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 24, 5, 24, 5));
        var a = kit.StationAt(5, 5);
        var b = kit.StationAt(24, 5);
        var line = Start(kit, a, b, "estuary-ferry", "passengers");
        Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, b, "estuary-ferry"));
        var fleet = kit.Simulation.Intermodal!;
        var first = fleet.At(0);
        var second = fleet.At(1);
        Apply(kit, new CopyDestinationsCommand(Company.PlayerId, Ref(second.Id), Ref(line)));
        for (var t = 0; t < 1600 && second.Phase != IntermodalPhase.WaitingForLock; t++) kit.Simulation.Tick(false);
        Assert.Equal(IntermodalPhase.WaitingForLock, first.Phase);
        Assert.Equal(IntermodalPhase.WaitingForLock, second.Phase);
        for (var t = 0; t < 5; t++) kit.Simulation.Tick(false);
        using var stream = new MemoryStream(RoundTrip.SaveBytes(kit.Simulation));
        var restored = SaveGame.Load(stream, new SaveLoadOptions(Rules: kit.State.Rules));
        Assert.True(restored.Succeeded, restored.Problem);
        var copy = restored.Simulation!;
        Assert.Equal(kit.Simulation.ComputeFingerprint(), copy.ComputeFingerprint());
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, 30, 30, 30, 30));
        Assert.False(kit.Run(new RemoveTerminalCommand(Company.PlayerId, 14, 6)).Succeeded);
        var firstPassed = false;
        const int low = 14 * FixedMath.UnitsPerTile + FixedMath.UnitsPerTile / 2;
        const int high = low + FixedMath.UnitsPerTile;
        for (var t = 0; t < 2000 && second.StationId != a; t++)
        {
            kit.Simulation.Tick(false);
            copy.Tick(true);
            Assert.False(first.X > low && first.X < high && second.X > low && second.X < high);
            var matching = copy.Intermodal!;
            Assert.Equal((first.Phase, first.X, first.Z), (matching.At(0).Phase, matching.At(0).X, matching.At(0).Z));
            Assert.Equal((second.Phase, second.X, second.Z), (matching.At(1).Phase, matching.At(1).X, matching.At(1).Z));
            if (first.Phase == IntermodalPhase.Sailing && second.Phase == IntermodalPhase.WaitingForLock) firstPassed = true;
        }

        Assert.True(firstPassed);
        Assert.Equal(a, second.StationId);
    }

    [Fact]
    public void CanalRestoresStrandedShipAndItsDestinationCargoLinks()
    {
        var map = new TestMap();
        for (var x = 5; x <= 25; x++)
        {
            if (x != 15) map.Water(x, 6, 9, 10);
        }

        var kit = StationKit.Flat(map);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 5, 5, 5, 5));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 25, 5, 25, 5));
        var a = kit.StationAt(5, 5);
        var b = kit.StationAt(25, 5);
        Start(kit, a, b, "estuary-ferry", "passengers");
        kit.Days(1);
        var fleet = kit.Simulation.Intermodal!;
        var v = fleet.At(0);
        Assert.Equal(IntermodalPhase.NoRoute, v.Phase);
        var links = new Talt.Core.Demand.LinkCollector();
        fleet.CollectLinks(links);
        Assert.Equal(0, links.LineCount);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, 15, 6, 15, 6));
        fleet.CollectLinks(links);
        Assert.Equal(1, links.LineCount);
        for (var t = 0; t < 2000 && v.StationId != b; t++) kit.Simulation.Tick();
        Assert.Equal(b, v.StationId);
    }

    [Fact]
    public void FerryCompletesThePaidLegOfATransferredPassengerJourney()
    {
        var terrain = new TestMap();
        for (var x = 5; x < 55; x++) terrain.Water(x, 12, 9, 10);
        var flat = terrain.Build();
        var map = new MapData(flat.Settings, flat.Heights.ToArray(), flat.Terrain.ToArray(), flat.WaterLevels.ToArray(),
            flat.Flags.ToArray(), flat.SceneryData.ToArray(), [new Site(44, 17, SiteKind.Town, 4, 200), new Site(10, 46, SiteKind.Town, 4, 200)], default);
        var settings = new ScenarioSettings(Seed: 3, StartYear: 1950, MapSizeTiles: 64, VehicleCount: 0, Map: map.Settings);
        var kit = new StationKit(GameSimulation.Create(settings, map, rules: TestMap.Rules));
        var source = kit.ServeTown(1);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 5, 11, 5, 11));
        var transfer = kit.StationAt(5, 11);
        var passenger = kit.Cargo("passengers");
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 32, 13, 32, 13));
        var destination = kit.StationAt(32, 13);
        Assert.True(kit.Stations.Accepts(destination, passenger));
        Assert.True(kit.Stations.GroupServesTown(kit.Stations.GroupOf(destination), 0, passenger));
        Start(kit, transfer, destination, "estuary-ferry", "passengers");
        kit.Days(kit.Simulation.Router!.Rules.ApplyDelayDays + 1);
        var before = kit.Simulation.Finance!.TotalPaid;
        var feederHold = new CargoHold();
        feederHold.Add(new HeldCargo(passenger, 7, source, 1, 0, kit.Simulation.Date.DayNumber));
        var transferResult = kit.Stations.Unload(transfer, feederHold, UnloadMode.Transfer);
        Assert.Equal(7, transferResult.Transferred);
        Assert.True(transferResult.CreditEarned > 0);
        Assert.Equal(before, kit.Simulation.Finance.TotalPaid);
        var observer = new DeliveryCounter(kit.Stations.DeliveryListener!, source);
        kit.Stations.DeliveryListener = observer;
        for (var t = 0; t < 5000 && observer.Amount == 0; t++) kit.Simulation.Tick();
        Assert.Equal(7, observer.Amount);
        Assert.Equal(destination, observer.LastStation);
        Assert.True(kit.Simulation.Finance.TotalPaid > before);
        kit.Days(80);
        Assert.Equal(7, observer.Amount);
    }

    private sealed class DeliveryCounter(IDeliveryListener finance, int source) : IDeliveryListener
    {
        internal int Amount { get; private set; }
        internal int LastStation { get; private set; }

        public void OnDelivered(in CargoDelivery delivery)
        {
            finance.OnDelivered(delivery);
            if (delivery.OriginStation != source) return;
            Amount += delivery.Amount;
            LastStation = delivery.DestinationStation;
        }
    }

    [Fact]
    public void SavingContendedRunwaysPreservesQueueOrderAndConcurrentOperations()
    {
        var kit = StationKit.Flat();
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.LargeAirport, 6, 6, 6, 6));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.LargeAirport, 31, 6, 31, 6));
        var a = kit.StationAt(6, 6);
        var b = kit.StationAt(31, 6);
        var line = Start(kit, a, b, "swift-courier", "mail");
        var fleet = kit.Simulation.Intermodal!;
        for (var i = 0; i < 13; i++)
        {
            Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, i % 2 == 0 ? b : a, "swift-courier", "mail"));
            Apply(kit, new CopyDestinationsCommand(Company.PlayerId, Ref(fleet.At(fleet.Count - 1).Id), Ref(line)));
        }

        for (var i = 0; i < 4000 && !MixedUse(); i++) kit.Simulation.Tick(false);
        Assert.True(MixedUse(), "a landing overlaps a take-off on a different runway at one airport");
        using var stream = new MemoryStream(RoundTrip.SaveBytes(kit.Simulation));
        var restored = SaveGame.Load(stream, new SaveLoadOptions(Rules: kit.State.Rules));
        Assert.True(restored.Succeeded, restored.Problem);
        var copy = restored.Simulation!;
        for (var t = 0; t < 1000; t++)
        {
            kit.Simulation.Tick(false);
            copy.Tick(true);
            for (var slot = 0; slot < fleet.Count; slot++)
            {
                var vehicle = fleet.At(slot);
                var loaded = copy.Intermodal!.At(slot);
                Assert.Equal((vehicle.Phase, vehicle.Gate, vehicle.Runway), (loaded.Phase, loaded.Gate, loaded.Runway));
            }
        }

        Assert.Equal(kit.Simulation.ComputeFingerprint(), copy.ComputeFingerprint());

        bool MixedUse()
        {
            for (var i = 0; i < fleet.Count; i++)
            {
                var landing = fleet.At(i);
                if (landing.Phase != IntermodalPhase.Landing) continue;
                for (var j = 0; j < fleet.Count; j++)
                {
                    var departure = fleet.At(j);
                    if (departure.Phase != IntermodalPhase.TakingOff || departure.StationId != landing.TargetStationId) continue;
                    Assert.NotEqual(departure.Runway, landing.Runway);
                    return true;
                }
            }

            return false;
        }
    }

    [Fact]
    public void ParkedAircraftAccruesRunningCostsAndSellsAtDepreciatedValue()
    {
        var (kit, a, _) = Terminals(true);
        var game = kit.Simulation;
        var price = game.Finance!.Inflate(kit.State.Terminals.Rules.Models[kit.State.Terminals.Rules.FindModel("swift-courier")].Price);
        var balance = kit.State.Player.Balance;
        Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, a, "swift-courier"));
        Assert.Equal(balance - price, kit.State.Player.Balance);
        kit.Days(100);
        Assert.True(kit.State.Player.Balance < balance - price);
        var beforeSale = kit.State.Player.Balance;
        Apply(kit, new SellIntermodalVehicleCommand(Company.PlayerId, game.Intermodal!.At(0).Id));
        Assert.InRange(kit.State.Player.Balance - beforeSale, 1, price - 1);
        Assert.Equal(0, game.Finance.RunningCosts.ActiveCount);
    }

    [Fact]
    public void RefusesWrongModeAndInsufficientRunwayWithoutCharging()
    {
        var (kit, a, b) = Terminals(true, 1970);
        var balance = kit.State.Player.Balance;
        Assert.False(kit.Run(new BuyIntermodalVehicleCommand(Company.PlayerId, a, "basin-freighter")).Succeeded);
        Assert.Equal(ConstructionReasons.RunwayTooShort, kit.Run(new BuyIntermodalVehicleCommand(Company.PlayerId, a, "meridian-airliner")).ReasonCode);
        Assert.False(kit.Run(new BuyIntermodalVehicleCommand(Company.PlayerId, a, "swift-courier", "coal")).Succeeded);
        Assert.Equal(balance, kit.State.Player.Balance);
        Assert.Equal(0, kit.Simulation.Intermodal!.Count);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.LargeAirport, 40, 25, 40, 25));
        var large = kit.StationAt(40, 25);
        Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, large, "meridian-airliner"));
        var vehicle = kit.Simulation.Intermodal.At(0);
        Assert.Equal(ConstructionReasons.RunwayTooShort,
            kit.Run(new EditDestinationsCommand(Company.PlayerId, Ref(vehicle.Id), DestinationEdit.Add, 0, a)).ReasonCode);
        Assert.Equal(-1, vehicle.ListId);
    }

    [Fact]
    public void FleetTicksAllocateNothingBetweenTwoAirportsAfterWarmup()
    {
        var (kit, a, b) = Terminals(true);
        Start(kit, a, b, "swift-courier", "mail");
        var tick = 0L;
        AllocationAssert.NoSteadyStateAllocations(() => kit.Simulation.Intermodal!.Tick(++tick), 2000, "air service ticks");
    }

    [Fact]
    public void ShipTicksThroughALockAllocateNothingAfterWarmup()
    {
        var map = new TestMap();
        for (var x = 5; x <= 24; x++) map.Water(x, 6, 9, x <= 14 ? 10 : 11);
        var kit = StationKit.Flat(map);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, 14, 6, 15, 6));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 5, 5, 5, 5));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 24, 5, 24, 5));
        var a = kit.StationAt(5, 5);
        var b = kit.StationAt(24, 5);
        var line = Start(kit, a, b, "estuary-ferry", "passengers");
        Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, b, "estuary-ferry"));
        var fleet = kit.Simulation.Intermodal!;
        Apply(kit, new CopyDestinationsCommand(Company.PlayerId, Ref(fleet.At(1).Id), Ref(line)));
        var tick = kit.Simulation.CurrentTick;
        var locked = 0;
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            fleet.Tick(++tick);
            if (fleet.At(0).Phase == IntermodalPhase.WaitingForLock) locked++;
        }, 3000, "ship service ticks through a lock");
        Assert.True(locked > 0, "the measured ticks include lock maneuvers");
    }

    [Fact]
    public void AddingAStopTheFleetCannotUseIsRejected()
    {
        var (kit, a, _) = Terminals(air: false);
        var line = Start(kit, a, kit.StationAt(25, 5), "estuary-ferry", "passengers");
        Assert.True(kit.Road(10, 20, 30, 20).Succeeded);
        Assert.True(kit.Build("bus-bay", 15, 21).Succeeded);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.SmallAirport, 40, 30, 40, 30));
        var lists = kit.Simulation.RoadVehicles!.Lists;
        var version = lists.Version;
        foreach (var station in new[] { kit.StationAt(15, 21), kit.StationAt(40, 30) })
        {
            var result = kit.Run(new EditDestinationsCommand(Company.PlayerId, Ref(line), DestinationEdit.Add, 2, station));
            Assert.Equal(ConstructionReasons.StopIncompatible, result.ReasonCode);
        }

        Assert.Equal(version, lists.Version);
        Assert.Equal(2, VehicleDestinations.RowsOf(kit.Simulation, Ref(line)).Length);
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 15, 5, 15, 5));
        Apply(kit, new EditDestinationsCommand(Company.PlayerId, Ref(line), DestinationEdit.Add, 2, kit.StationAt(15, 5)));
        Assert.Equal(3, VehicleDestinations.RowsOf(kit.Simulation, Ref(line)).Length);
    }

    /// <summary>Buys the first vehicle at <paramref name="a"/> and gives it destinations a, b; returns its id.</summary>
    private static int Start(StationKit kit, int a, int b, string model, string cargo)
    {
        Apply(kit, new BuyIntermodalVehicleCommand(Company.PlayerId, a, model, cargo));
        var vehicle = kit.Simulation.Intermodal!.At(0).Id;
        Apply(kit, new EditDestinationsCommand(Company.PlayerId, Ref(vehicle), DestinationEdit.Add, 0, a));
        Assert.Equal(ConstructionReasons.AdjacentDuplicate,
            kit.Run(new EditDestinationsCommand(Company.PlayerId, Ref(vehicle), DestinationEdit.Add, 1, a)).ReasonCode);
        Apply(kit, new EditDestinationsCommand(Company.PlayerId, Ref(vehicle), DestinationEdit.Add, 1, b));
        return vehicle;
    }

    private static VehicleRef Ref(int intermodalId) => new(FleetKind.Intermodal, intermodalId);

    private static (StationKit Kit, int A, int B) Terminals(bool air, int year = 1950)
    {
        var map = new TestMap();
        if (!air)
        {
            for (var x = 5; x <= 25; x++) map.Water(x, 6, 9, 10);
        }

        var data = map.Build();
        var settings = new ScenarioSettings(Seed: 3, StartYear: year, MapSizeTiles: 64, VehicleCount: 0, Map: data.Settings);
        var kit = new StationKit(GameSimulation.Create(settings, data, rules: TestMap.Rules));
        var kind = air ? TerminalKind.SmallAirport : TerminalKind.Dock;
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, kind, 5, 5, 5, 5));
        Apply(kit, new BuildTerminalCommand(Company.PlayerId, kind, 25, 5, 25, 5));
        return (kit, kit.StationAt(5, 5), kit.StationAt(25, 5));
    }

    private static void Apply(StationKit kit, ISimulationCommand command)
    {
        var result = kit.Run(command);
        Assert.True(result.Succeeded, $"{command.TypeName}: {result.ReasonCode}");
    }
}
