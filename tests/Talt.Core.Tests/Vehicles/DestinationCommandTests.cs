using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Tests.Rails;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>
/// <c>editDestinations</c> and <c>copyDestinations</c> (feature 023, T022, T023, T034; contracts/commands.md): every
/// edit changes only its vehicle, refusals carry their reason, repeats merge and copies keep what the target can serve.
/// </summary>
public sealed class DestinationCommandTests
{
    private static VehicleRef Road(int id) => new(FleetKind.Road, id);

    private static EditDestinationsCommand Edit(int id, DestinationEdit op, int index = 0, int station = -1, int to = 0, StopRule rule = StopRule.LoadIfAvailable) =>
        new(Company.PlayerId, Road(id), op, index, station, to, rule);

    /// <summary>A corridor with three bus bays (west, middle, east), a truck bay and two buses sharing west–east.</summary>
    private static (VehicleKit Kit, int West, int Middle, int East, int Truck, int Bus, int Other) Setup()
    {
        var kit = VehicleKit.Flat();
        var (west, east, depot) = kit.Corridor();
        var middle = kit.Stop("bus-bay", 20, 21);
        var truck = kit.Stop("truck-bay", 36, 21);
        var bus = kit.Buy(depot);
        var other = kit.Buy(depot);
        kit.Line([west, east], bus, other);
        return (kit, west, middle, east, truck, bus, other);
    }

    private static Destination[] Rows(VehicleKit kit, int id) => VehicleDestinations.RowsOf(kit.Simulation, Road(id)).ToArray();

    [Fact]
    public void EveryEdit_ChangesOnlyItsVehicle()
    {
        var (kit, west, middle, east, _, bus, other) = Setup();
        var shared = kit.Vehicles.ListAt(kit.Slot(other));
        Assert.Equal(shared, kit.Vehicles.ListAt(kit.Slot(bus)));

        Assert.True(kit.Run(Edit(bus, DestinationEdit.Add, 1, middle)).Succeeded);
        Assert.Equal([new(west, StopRule.LoadIfAvailable), new(middle, StopRule.LoadIfAvailable), new(east, StopRule.LoadIfAvailable)], Rows(kit, bus));
        Assert.Equal(2, Rows(kit, other).Length);
        Assert.Equal(shared, kit.Vehicles.ListAt(kit.Slot(other)));

        Assert.True(kit.Run(Edit(bus, DestinationEdit.Rule, 2, rule: StopRule.FullLoad)).Succeeded);
        Assert.Equal(StopRule.FullLoad, Rows(kit, bus)[2].Rule);
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Move, 2, to: 0)).Succeeded);
        Assert.Equal(east, Rows(kit, bus)[0].StationId);
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Remove, 1)).Succeeded);
        Assert.Equal([east, middle], Rows(kit, bus).Select(r => r.StationId));
        Assert.Equal([west, east], Rows(kit, other).Select(r => r.StationId));
    }

    [Fact]
    public void RemovingAndMovingMergeRepeats_KeepingTheFirstRowsRule()
    {
        var (kit, west, middle, east, _, bus, _) = Setup();
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Clear)).Succeeded);
        foreach (var (index, station) in new[] { (0, west), (1, middle), (2, east), (2, west) })
        {
            Assert.True(kit.Run(Edit(bus, DestinationEdit.Add, index, station)).Succeeded);
        }

        Assert.True(kit.Run(Edit(bus, DestinationEdit.Rule, 0, rule: StopRule.FullLoad)).Succeeded);

        // West, middle, west, east: removing the middle leaves west next to west, merged into the first (full load).
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Remove, 1)).Succeeded);
        Assert.Equal([new(west, StopRule.FullLoad), new(east, StopRule.LoadIfAvailable)], Rows(kit, bus));

        // A single destination is a valid list.
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Remove, 1)).Succeeded);
        Assert.Single(Rows(kit, bus));
    }

    [Fact]
    public void Refusals_CarryTheirReason()
    {
        var (kit, west, middle, east, truck, bus, other) = Setup();
        Assert.Equal(ConstructionReasons.InvalidIndex, kit.Run(Edit(bus, DestinationEdit.Add, 3, middle)).ReasonCode);
        Assert.Equal(ConstructionReasons.InvalidIndex, kit.Run(Edit(bus, DestinationEdit.Remove, 2)).ReasonCode);
        Assert.Equal(ConstructionReasons.InvalidIndex, kit.Run(Edit(bus, DestinationEdit.Move, 0, to: 2)).ReasonCode);
        Assert.Equal(ConstructionReasons.InvalidIndex, kit.Run(Edit(bus, DestinationEdit.Rule, -1)).ReasonCode);
        Assert.Equal(ConstructionReasons.AdjacentDuplicate, kit.Run(Edit(bus, DestinationEdit.Add, 1, west)).ReasonCode);
        Assert.Equal(ConstructionReasons.AdjacentDuplicate, kit.Run(Edit(bus, DestinationEdit.Add, 2, west)).ReasonCode); // Wraps to the first.
        Assert.Equal(ConstructionReasons.StopIncompatible, kit.Run(Edit(bus, DestinationEdit.Add, 1, truck)).ReasonCode);
        Assert.Equal(ConstructionReasons.NoStation, kit.Run(Edit(bus, DestinationEdit.Add, 1, 9999)).ReasonCode);
        Assert.Equal(ConstructionReasons.NoVehicle, kit.Run(Edit(9999, DestinationEdit.Clear)).ReasonCode);

        // 64 rows at most.
        Assert.True(kit.Run(Edit(other, DestinationEdit.Clear)).Succeeded);
        for (var i = 0; i < DestinationListRegistry.MaxDestinations; i++)
        {
            // West first, then middle and east alternately inserted right after it, so no two neighbours are equal.
            var (index, station) = i == 0 ? (0, west) : (1, i % 2 == 0 ? middle : east);
            Assert.True(kit.Run(Edit(other, DestinationEdit.Add, index, station)).Succeeded, $"row {i}: {kit.Last.ReasonCode}");
        }

        Assert.Equal(ConstructionReasons.TooManyStops, kit.Run(Edit(other, DestinationEdit.Add, 1, middle)).ReasonCode);
    }

    [Fact]
    public void ClearingStopsTheVehicleWithNoDestinations_AndAnEmptyListCannotStart()
    {
        var (kit, _, _, _, _, bus, _) = Setup();
        kit.Days(1);
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Clear)).Succeeded);
        Assert.Equal(-1, kit.Vehicles.ListAt(kit.Slot(bus)));
        kit.Ticks(4);
        Assert.Equal(RoadVehicleStatus.NoDestinations, kit.Vehicles.StatusAt(kit.Slot(bus)));

        // A new vehicle has no destinations and cannot start (spec FR-008).
        var fresh = kit.Buy(DepotOf(kit));
        Assert.Equal(-1, kit.Vehicles.ListAt(kit.Slot(fresh)));
        Assert.Equal(ConstructionReasons.NoDestinations, kit.Run(new StartVehicleCommand(Company.PlayerId, fresh, Start: true)).ReasonCode);
    }

    [Fact]
    public void ATrainWithoutDestinationsCannotStart()
    {
        var kit = new RailKit();
        kit.Track(10, 20, 50, 20);
        var depot = kit.Depot(30, 21, 0);
        var train = kit.Train(depot);
        Assert.Equal(-1, kit.Trains.Find(train)!.ListId);
        Assert.Equal(ConstructionReasons.NoDestinations, kit.Run(new StartTrainCommand(Company.PlayerId, train, Start: true)).ReasonCode);
    }

    [Fact]
    public void CopyingSharesTheListOfTheSameMode_ThenEditsDiverge()
    {
        var (kit, west, middle, east, _, bus, other) = Setup();
        Assert.True(kit.Run(Edit(bus, DestinationEdit.Add, 1, middle)).Succeeded);
        Assert.True(kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(other), Road(bus))).Succeeded);
        var list = kit.Vehicles.ListAt(kit.Slot(bus));
        Assert.Equal(list, kit.Vehicles.ListAt(kit.Slot(other)));
        Assert.Equal(2, kit.Vehicles.Lists.RefCountOf(list));

        Assert.True(kit.Run(Edit(other, DestinationEdit.Remove, 1)).Succeeded);
        Assert.Equal([west, middle, east], Rows(kit, bus).Select(r => r.StationId));
        Assert.Equal([west, east], Rows(kit, other).Select(r => r.StationId));

        // Copying onto itself changes nothing; a missing source is refused.
        Assert.True(kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(bus), Road(bus))).Succeeded);
        Assert.Equal(list, kit.Vehicles.ListAt(kit.Slot(bus)));
        Assert.Equal(ConstructionReasons.NoVehicle, kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(bus), Road(9999))).ReasonCode);
    }

    [Fact]
    public void CopyingToAnotherKindKeepsOnlyServableStations()
    {
        var (kit, west, _, east, truckBay, bus, _) = Setup();
        var truck = kit.Buy(DepotOf(kit), "truck-tipper", "grain");

        // The bus list holds bus bays only: nothing a truck can serve.
        Assert.Equal(ConstructionReasons.NothingToCopy, kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(truck), Road(bus))).ReasonCode);

        // A truck bay joined to the west station: the truck keeps west and leaves east out.
        Assert.Equal(west, kit.Stop("truck-bay", 9, 21));
        Assert.True(kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(truck), Road(bus))).Succeeded);
        Assert.Equal([west], Rows(kit, truck).Select(r => r.StationId));
        Assert.Equal(ServiceMode.Road, kit.Vehicles.Lists.ModeOf(kit.Vehicles.ListAt(kit.Slot(truck))));
        Assert.NotEqual(kit.Vehicles.ListAt(kit.Slot(bus)), kit.Vehicles.ListAt(kit.Slot(truck)));

        // And the bus cannot copy a list made only of the lone truck bay.
        Assert.True(kit.Run(Edit(truck, DestinationEdit.Add, 1, truckBay)).Succeeded);
        Assert.True(kit.Run(Edit(truck, DestinationEdit.Remove, 0)).Succeeded);
        Assert.Equal(ConstructionReasons.NothingToCopy, kit.Run(new CopyDestinationsCommand(Company.PlayerId, Road(bus), Road(truck))).ReasonCode);
        Assert.Equal([west, east], Rows(kit, bus).Select(r => r.StationId));
    }

    [Fact]
    public void CloningKeepsTheList()
    {
        var (kit, _, _, _, _, bus, _) = Setup();
        var list = kit.Vehicles.ListAt(kit.Slot(bus));
        Assert.True(kit.Run(new CloneVehicleCommand(Company.PlayerId, bus)).Succeeded);
        var clone = kit.Vehicles.IdAt(kit.Vehicles.Count - 1);
        Assert.Equal(list, kit.Vehicles.ListAt(kit.Slot(clone)));
        Assert.Equal(3, kit.Vehicles.Lists.RefCountOf(list));
    }

    private static int DepotOf(VehicleKit kit) => kit.State.Depots!.IdAt(0);
}
