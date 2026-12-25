using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Roads;
using Talt.Core.Rails;
using Talt.Core.Stations;
using Talt.Core.Tests.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Construction;

/// <summary>
/// The clear/demolish action takes away every kind of the company's construction (playtest 2026-11-29):
/// roads, track and signals, stations, depots and terminals, each with the rules of its own removal.
/// </summary>
public class ClearDemolishTests
{
    [Fact]
    public void Clear_RemovesTheCompanyRoad_WithItsLinks_AndLeavesOthers()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 14, 10).Succeeded, kit.Last.ReasonCode);
        var state = kit.State;
        var own = state.Map.Index(12, 10);
        var town = state.Map.Index(16, 10);
        state.Objects.Set(town, TileObjectKind.Road, TileOwner.Town(0));
        var cost = state.RoadRules.RemoveCost;

        var plan = new ConstructionPlan();
        var result = new ClearAreaCommand(Company.PlayerId, 12, 9, 13, 11).Preview(state, new ConstructionPlanner(), plan);

        Assert.True(result.Succeeded, result.ReasonCode);
        Assert.Equal(2 * cost, plan.Cost);
        Assert.True(kit.Run(new ClearAreaCommand(Company.PlayerId, 12, 9, 13, 11)).Succeeded, kit.Last.ReasonCode);
        Assert.False(state.Roads.HasRoad(own));
        Assert.True(state.Roads.HasRoad(state.Map.Index(14, 10)));
        Assert.Equal(TileObjectKind.Road, state.Objects.KindAt(town)); // The town keeps its street.
    }

    [Fact]
    public void Clear_RemovesTrackAndItsSignal()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 10, 20, 20, 20)).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Run(new SetSignalCommand(Company.PlayerId, 15, 20, 1, 1)).Succeeded, kit.Last.ReasonCode);
        var state = kit.State;
        var tile = state.Map.Index(15, 20);
        Assert.True(state.Rails.HasRail(tile));

        Assert.True(kit.Run(new ClearAreaCommand(Company.PlayerId, 14, 19, 16, 21)).Succeeded, kit.Last.ReasonCode);

        Assert.False(state.Rails.HasRail(tile));
        Assert.False(state.Rails.HasRail(state.Map.Index(14, 20)));
        Assert.True(state.Rails.HasRail(state.Map.Index(17, 20)));
    }

    [Fact]
    public void Clear_RemovesABusStop_AndItsStation()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-bay", 12, 9).Succeeded, kit.Last.ReasonCode);
        var state = kit.State;
        var tile = state.Map.Index(12, 9);
        Assert.Equal(TileObjectKind.Station, state.Objects.KindAt(tile));

        Assert.True(kit.Run(new ClearAreaCommand(Company.PlayerId, 12, 9, 12, 9)).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(TileObjectKind.None, state.Objects.KindAt(tile));
        Assert.Equal(-1, kit.StationAt(12, 9));
        Assert.False(state.Undo.HasValue); // A station cannot be restored by undo, so it is forgotten.
    }

    [Fact]
    public void Clear_RemovesARoadDepot_AndForgetsTheUndo()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Run(new BuildDepotCommand(Company.PlayerId, 12, 9)).Succeeded, kit.Last.ReasonCode);
        var state = kit.State;
        var tile = state.Map.Index(12, 9);
        Assert.True(state.Depots!.TryGetAt(tile, out var depotId));

        Assert.True(kit.Run(new ClearAreaCommand(Company.PlayerId, 12, 9, 12, 9)).Succeeded, kit.Last.ReasonCode);

        Assert.False(state.Depots.TryGetAt(tile, out _));
        Assert.Equal(-1, state.Depots.SlotOf(depotId));
        Assert.Equal(TileObjectKind.None, state.Objects.KindAt(tile));
    }

    [Fact]
    public void Clear_StillOnlySkipsOthersConstruction_WithANonBlockingProblem()
    {
        var kit = StationKit.Flat(new TestMap());
        var state = kit.State;
        for (var z = 10; z <= 12; z++)
        {
            state.Objects.Set(state.Map.Index(8, z), TileObjectKind.Road, TileOwner.Town(0));
        }

        var plan = new ConstructionPlan();
        var result = new ClearAreaCommand(Company.PlayerId, 8, 10, 8, 12).Preview(state, new ConstructionPlanner(), plan);

        Assert.Equal(ConstructionReasons.OwnedByOther, result.ReasonCode);
        Assert.All(plan.Problems.ToArray(), p => Assert.False(p.Blocking));
    }

    [Fact]
    public void Clear_OfAnEmptyArea_IsStillNothingToDo()
    {
        var kit = StationKit.Flat(new TestMap { });

        var result = new ClearAreaCommand(Company.PlayerId, 40, 40, 42, 42).Validate(kit.Simulation);

        Assert.Equal(ConstructionReasons.NothingToDo, result.ReasonCode);
    }

    /// <summary>A company stop on a town street, as in the play-test save of 2026-12-24.</summary>
    private static StationKit TownStreetWithStop()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-stop", 12, 10).Succeeded, kit.Last.ReasonCode);
        for (var x = 10; x <= 20; x++)
        {
            kit.State.Objects.Set(kit.Tile(x, 10), TileObjectKind.Road, TileOwner.Town(0));
        }

        return kit;
    }

    private static CommandResult Clear(StationKit kit, int x0, int z0, int x1, int z1) =>
        kit.Run(new ClearAreaCommand(Company.PlayerId, x0, z0, x1, z1));

    [Fact]
    public void Clear_OneTile_TakesTheStop_AndLeavesTheTownStreet()
    {
        var kit = TownStreetWithStop();
        var tile = kit.Tile(12, 10);

        Assert.True(Clear(kit, 12, 10, 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(12, 10));
        Assert.True(kit.State.Roads.HasRoad(tile));
        Assert.Equal(TileOwner.Town(0), kit.State.Objects.OwnerAt(tile));
        Assert.False(kit.State.Undo.HasValue);
    }

    [Fact]
    public void Clear_OneTile_TakesTheStopFirst_OnTheCompanyRoad()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-stop", 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.True(Clear(kit, 12, 10, 12, 10).Succeeded, kit.Last.ReasonCode);
        Assert.Equal(-1, kit.StationAt(12, 10));
        Assert.True(kit.State.Roads.HasRoad(kit.Tile(12, 10)));

        Assert.True(Clear(kit, 12, 10, 12, 10).Succeeded, kit.Last.ReasonCode);
        Assert.False(kit.State.Roads.HasRoad(kit.Tile(12, 10)));
    }

    [Fact]
    public void Clear_AnArea_TakesTheRoadAndItsStopTogether()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-stop", 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.True(Clear(kit, 11, 10, 13, 10).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(12, 10));
        Assert.False(kit.State.Roads.HasRoad(kit.Tile(12, 10)));
    }

    [Fact]
    public void Clear_RemovesAStopLeftWithoutItsRoad()
    {
        // Saves made before the fix hold stops whose street was demolished from under them.
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-stop", 12, 10).Succeeded, kit.Last.ReasonCode);
        var tile = kit.Tile(12, 10);
        kit.State.Objects.Set(tile, TileObjectKind.None, TileOwner.None);

        Assert.True(Clear(kit, 12, 10, 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(12, 10));
    }

    [Fact]
    public void Clear_OfTheRoadInFrontOfABay_TakesTheBay()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-bay", 12, 9).Succeeded, kit.Last.ReasonCode);

        Assert.True(Clear(kit, 12, 10, 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(12, 9));
        Assert.Equal(TileObjectKind.None, kit.State.Objects.KindAt(kit.Tile(12, 9)));
        Assert.False(kit.State.Roads.HasRoad(kit.Tile(12, 9)));
    }

    [Fact]
    public void Clear_ABayWithItsRoad_LeavesNothingBehind()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Build("bus-bay", 12, 9).Succeeded, kit.Last.ReasonCode);

        Assert.True(Clear(kit, 12, 9, 12, 10).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(12, 9));
        Assert.Equal(TileObjectKind.None, kit.State.Objects.KindAt(kit.Tile(12, 9)));
        Assert.False(kit.State.Roads.HasRoad(kit.Tile(12, 9)));
    }

    [Fact]
    public void Clear_ARailStation_LeavesNothingBehind()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 10, 20, 24, 20)).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Run(new BuildRailStationCommand(Company.PlayerId, 14, 20, 0, 2, 4)).Succeeded, kit.Last.ReasonCode);

        Assert.True(Clear(kit, 13, 20, 18, 21).Succeeded, kit.Last.ReasonCode);

        for (var z = 20; z <= 21; z++)
        {
            for (var x = 13; x <= 18; x++)
            {
                Assert.Equal(-1, kit.StationAt(x, z));
                Assert.Equal(TileObjectKind.None, kit.State.Objects.KindAt(kit.Tile(x, z)));
                Assert.False(kit.State.Rails.HasRail(kit.Tile(x, z)));
            }
        }

        Assert.Null(kit.State.Rails.Validate());
    }

    [Fact]
    public void Clear_ATownStreetWithATrack_TakesTheTrackAndLeavesTheStreet()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Road(10, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 15, 6, 15, 14)).Succeeded, kit.Last.ReasonCode);
        var tile = kit.Tile(15, 10);
        Assert.True(kit.State.Rails.HasRail(tile) && kit.State.Roads.HasRoad(tile));
        kit.State.Objects.Set(tile, TileObjectKind.Road, TileOwner.Town(0));

        Assert.True(Clear(kit, 15, 10, 15, 10).Succeeded, kit.Last.ReasonCode);

        Assert.False(kit.State.Rails.HasRail(tile));
        Assert.True(kit.State.Roads.HasRoad(tile));
        Assert.Null(kit.State.Rails.Validate());
    }
}
