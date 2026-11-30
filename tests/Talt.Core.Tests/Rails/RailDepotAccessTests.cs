using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;

namespace Talt.Core.Tests.Rails;

/// <summary>
/// Playtest review (group D): a rail depot placed next to existing track builds the connector that lets trains enter
/// it, as part of the same action and its cost.
/// </summary>
public sealed class RailDepotAccessTests
{
    [Fact]
    public void DepotBesideStraightTrack_BuildsTheConnector()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 20, 20).Succeeded, kit.Last.ReasonCode);

        // The entrance cannot point at the through line (a 90° kink): it points east and the connector curves into it.
        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 10, 21);
        Assert.Equal(Dir8.E, direction);
        var before = kit.State.Player.Balance;
        Assert.True(kit.Run(new BuildRailDepotCommand(Company.PlayerId, 10, 21, direction)).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(1, kit.State.RailDepots.Count);
        Assert.True(kit.Rails.PieceAt(kit.Tile(10, 21)).HasLink(Dir8.E));
        Assert.True(kit.Rails.PieceAt(kit.Tile(11, 21)).HasLink(Dir8.W)); // The one new tile...
        Assert.True(kit.Rails.PieceAt(kit.Tile(11, 21)).HasLink(Dir8.NE)); // ...curving 45° into the line.
        Assert.True(kit.Rails.PieceAt(kit.Tile(12, 20)).HasLink(Dir8.SW));
        Assert.Equal(16, CountRailTiles(kit, 20)); // The line itself is unchanged: the connector joins it from beside.
        Assert.Equal(2, CountRailTiles(kit, 21)); // The depot and exactly one new track tile.

        // Depot and connector are one action: the depot's price plus the new tile.
        Assert.Equal(before - (kit.State.RailRules.DepotCost + kit.State.RailRules.Types[0].BuildCost), kit.State.Player.Balance);

        // A train can now route from the line into the depot (approaching from the side the 45° junction favours).
        var router = new RailRouter(kit.State);
        var route = new RailRoute();
        var depot = kit.State.RailDepots.IdAt(0);
        Assert.True(
            router.FindRoute(kit.Tile(20, 20), Dir8.W, RouteGoalKind.Depot, depot, Company.PlayerId, electric: false, owners: null, selfId: 0, occupiedPenalty: 0, budget: 200_000, route, out _, out _),
            kit.Dump(4, 19, 22, 23));
        Assert.True(route.Count > 0);
        Assert.Null(kit.Rails.Validate());
    }

    [Fact]
    public void DepotOneTileFromTheLine_BuildsBothDirections()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 20, 20).Succeeded, kit.Last.ReasonCode);

        // A free tile between the roof and the line lets the entrance face it: that tile forks and joins the line
        // diagonally on both sides, so trains reach the depot from either direction for the price of one tile.
        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 10, 22);
        Assert.Equal(Dir8.N, direction);
        Assert.True(RailDepotAccess.TryFindWye(kit.State, Company.PlayerId, 10, 22, direction, out _));
        var before = kit.State.Player.Balance;
        Assert.True(kit.Run(new BuildRailDepotCommand(Company.PlayerId, 10, 22, direction)).Succeeded, kit.Last.ReasonCode);

        var map = kit.Dump(7, 18, 18, 24);
        Assert.True(kit.Rails.PieceAt(kit.Tile(10, 22)).HasLink(Dir8.N), map);
        Assert.True(kit.Rails.PieceAt(kit.Tile(10, 21)).HasLink(Dir8.S), map); // The fork...
        Assert.True(kit.Rails.PieceAt(kit.Tile(10, 21)).HasLink(Dir8.NE), map); // ...joins the line to the east...
        Assert.True(kit.Rails.PieceAt(kit.Tile(10, 21)).HasLink(Dir8.NW), map); // ...and to the west.
        Assert.True(kit.Rails.PieceAt(kit.Tile(11, 20)).HasLink(Dir8.SW), map);
        Assert.True(kit.Rails.PieceAt(kit.Tile(9, 20)).HasLink(Dir8.SE), map);
        Assert.Equal(before - (kit.State.RailRules.DepotCost + kit.State.RailRules.Types[0].BuildCost), kit.State.Player.Balance);

        // A train reaches the depot from either side of the line.
        var router = new RailRouter(kit.State);
        var route = new RailRoute();
        var depot = kit.State.RailDepots.IdAt(0);
        Assert.True(
            router.FindRoute(kit.Tile(5, 20), Dir8.E, RouteGoalKind.Depot, depot, Company.PlayerId, electric: false, owners: null, selfId: 0, occupiedPenalty: 0, budget: 200_000, route, out _, out _),
            $"eastbound:{System.Environment.NewLine}{map}");
        Assert.True(
            router.FindRoute(kit.Tile(20, 20), Dir8.W, RouteGoalKind.Depot, depot, Company.PlayerId, electric: false, owners: null, selfId: 0, occupiedPenalty: 0, budget: 200_000, route, out _, out _),
            $"westbound:{System.Environment.NewLine}{map}");
        Assert.Null(kit.Rails.Validate());

        // Taking the depot away takes its fork with it: the line keeps its shape and no 90° kink is left behind.
        Assert.True(kit.Run(new RemoveRailDepotCommand(Company.PlayerId, depot)).Succeeded, kit.Last.ReasonCode);
        Assert.False(kit.Rails.HasRail(kit.Tile(10, 21)));
        Assert.False(kit.Rails.PieceAt(kit.Tile(11, 20)).HasLink(Dir8.SW));
        Assert.False(kit.Rails.PieceAt(kit.Tile(9, 20)).HasLink(Dir8.SE));
        Assert.Null(kit.Rails.Validate());
    }

    [Fact]
    public void DepotAtTheEndOfTrack_JoinsWithoutExtraPieces()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(6, 20, 20, 20).Succeeded, kit.Last.ReasonCode);
        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 5, 20);
        Assert.Equal(Dir8.E, direction);
        var before = kit.State.Player.Balance;
        Assert.True(kit.Run(new BuildRailDepotCommand(Company.PlayerId, 5, 20, direction)).Succeeded, kit.Last.ReasonCode);

        Assert.True(kit.Rails.PieceAt(kit.Tile(5, 20)).HasLink(Dir8.E));
        Assert.True(kit.Rails.PieceAt(kit.Tile(6, 20)).HasLink(Dir8.W));
        Assert.False(kit.Rails.HasRail(kit.Tile(5, 19)));
        Assert.False(kit.Rails.HasRail(kit.Tile(5, 21)));
        Assert.Equal(16, CountRailTiles(kit, 20)); // The 15-tile line plus the depot's own tile.
        Assert.Equal(before - kit.State.RailRules.DepotCost, kit.State.Player.Balance);
        Assert.Null(kit.Rails.Validate());
    }

    [Fact]
    public void DepotBesideAJunction_ChoosesASensibleConnection()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 14, 20).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Track(10, 20, 14, 24).Succeeded, kit.Last.ReasonCode);
        Assert.True(Dir8.Count(kit.Rails.LinksAt(kit.Tile(10, 20))) > 2, kit.Dump(8, 18, 18, 26));

        // North points at the through line, which a third link would bend 90°: the depot turns east and reaches the
        // branch one tile away instead of failing to join.
        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 9, 21);
        Assert.Equal(Dir8.E, direction);
        var before = kit.State.Player.Balance;
        Assert.True(kit.Run(new BuildRailDepotCommand(Company.PlayerId, 9, 21, direction)).Succeeded, kit.Last.ReasonCode);

        var map = kit.Dump(7, 18, 18, 27);
        var depot = kit.Rails.LinksAt(kit.Tile(9, 21));
        Assert.Equal(Dir8.Bit(Dir8.E), depot); // One link: the entrance, east.
        Assert.True(kit.Rails.HasRail(kit.Tile(10, 21)), map); // The one new tile, straight into the branch.
        Assert.Equal(2, Dir8.Count(kit.Rails.LinksAt(kit.Tile(10, 21))));

        // The branch, not the through line, is what the connector joins: a train coming down it reaches the depot.
        var router = new RailRouter(kit.State);
        var route = new RailRoute();
        var id = kit.State.RailDepots.IdAt(0);
        Assert.True(
            router.FindRoute(kit.Tile(14, 24), Dir8.NW, RouteGoalKind.Depot, id, Company.PlayerId, electric: false, owners: null, selfId: 0, occupiedPenalty: 0, budget: 200_000, route, out _, out _),
            map);
        Assert.Equal(before - (kit.State.RailRules.DepotCost + kit.State.RailRules.Types[0].BuildCost), kit.State.Player.Balance);
        Assert.Null(kit.Rails.Validate());
    }

    [Fact]
    public void DepotWithNoTrackNearby_AddsNoPieces()
    {
        var kit = new RailKit();
        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 30, 30);
        var before = kit.State.Player.Balance;
        Assert.True(kit.Run(new BuildRailDepotCommand(Company.PlayerId, 30, 30, direction)).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(0, kit.Rails.LinksAt(kit.Tile(30, 30)));
        Assert.Equal(1, kit.Rails.RailTileCount);
        Assert.Equal(before - kit.State.RailRules.DepotCost, kit.State.Player.Balance);
        Assert.Null(kit.Rails.Validate());
    }

    [Fact]
    public void InsufficientMoneyForTheConnector_RefusesTheWholeDepot()
    {
        // Enough for the line and for the depot alone, but not for the connector tile: the action is atomic.
        var kit = new RailKit(balance: 13_260);
        Assert.True(kit.Track(5, 20, 20, 20).Succeeded, kit.Last.ReasonCode);
        var depotCost = kit.State.RailRules.DepotCost;
        var tileCost = kit.State.RailRules.Types[0].BuildCost;
        Assert.InRange(kit.State.Player.Balance, depotCost, depotCost + tileCost - 1);

        var direction = RailDepotAccess.ChooseDirection(kit.State, Company.PlayerId, 10, 21);
        var before = kit.State.Player.Balance;
        var result = kit.Run(new BuildRailDepotCommand(Company.PlayerId, 10, 21, direction));

        Assert.Equal(ConstructionReasons.NotEnoughMoney, result.ReasonCode);
        Assert.Equal(0, kit.State.RailDepots.Count);
        Assert.False(kit.Rails.HasRail(kit.Tile(10, 21)));
        Assert.False(kit.Rails.HasRail(kit.Tile(11, 21)));
        Assert.Equal(before, kit.State.Player.Balance);
    }

    [Fact]
    public void RecordedSession_ReplaysTheAutomaticAccess()
    {
        var settings = new ScenarioSettings(
            Seed: 11, StartYear: 1950, MapSizeTiles: 128, RoadSpacing: 16, RoadRemovalChancePerMille: 0,
            VehicleCount: 0, LineCount: 1,
            Map: new MapSettings(128, 128, Seed: 11, Roughness: 20, MaxHeight: 30, WaterAmount: 10, SeaLevel: 6));
        var simulation = GameSimulation.Create(settings);
        var recorder = new SessionRecorder(new RecordedSession(simulation.Settings));
        simulation.AttachRecorder(recorder);
        var state = simulation.Construction!;
        var (x, z) = FindFlatBlock(state);

        simulation.Submit(new BuildRailCommand(Company.PlayerId, "normal", x, z, x + 6, z));
        simulation.ProcessPendingCommands();
        var direction = RailDepotAccess.ChooseDirection(state, Company.PlayerId, x + 3, z + 1);
        simulation.Submit(new BuildRailDepotCommand(Company.PlayerId, x + 3, z + 1, direction));
        simulation.ProcessPendingCommands();
        Assert.Equal(1, state.RailDepots.Count);
        Assert.Equal(CommandOutcome.Applied, recorder.Session.Entries[^1].Outcome);
        var depotLinks = state.Rails.LinksAt(state.Map.Index(x + 3, z + 1));
        Assert.NotEqual(0, depotLinks);

        for (var t = 0; t < 40; t++)
        {
            simulation.Tick();
        }

        recorder.AddCheckpoint(simulation);
        var session = RecordedSession.FromJson(recorder.Session.ToJson());
        var replay = SessionReplayer.Replay(session);

        Assert.True(replay.Succeeded, replay.FailureReason);
        Assert.All(replay.Checkpoints, c => Assert.True(c.Matches));
        Assert.Equal(simulation.ComputeFingerprint(), replay.Simulation.ComputeFingerprint());
        var replayed = replay.Simulation.Construction!;
        Assert.Equal(1, replayed.RailDepots.Count);
        Assert.Equal(depotLinks, replayed.Rails.LinksAt(replayed.Map.Index(x + 3, z + 1)));
        Assert.True(replayed.Rails.HasRail(replayed.Map.Index(x + 4, z + 1)), replay.Simulation.Construction!.Rails.Validate());
        Assert.Null(replayed.Rails.Validate());
    }

    /// <summary>Rail tiles of the kit's map in one row (failure messages and counts).</summary>
    private static int CountRailTiles(RailKit kit, int z)
    {
        var count = 0;
        for (var x = 0; x < kit.Rails.Width; x++)
        {
            if (kit.Rails.HasRail(kit.Tile(x, z)))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The first 7×2 flat, free, dry block of the generated map (a fixed scan, so the test is deterministic).</summary>
    private static (int X, int Z) FindFlatBlock(ConstructionState state)
    {
        var map = state.Map;
        for (var z = 8; z + 9 < map.Depth; z++)
        {
            for (var x = 8; x + 9 < map.Width; x++)
            {
                var height = map.HeightAt(x, z);
                if (Free(state, x, z, 7, height) && Free(state, x + 2, z + 1, 3, height))
                {
                    return (x, z);
                }
            }
        }

        throw new InvalidOperationException("The test map has no flat free block.");
    }

    /// <summary>True when the tiles of a row are free, dry, buildable land at <paramref name="height"/> without trees.</summary>
    private static bool Free(ConstructionState state, int x, int z, int count, int height)
    {
        var map = state.Map;
        for (var i = 0; i < count; i++)
        {
            var tile = map.Index(x + i, z);
            if (map.HeightAt(x + i, z) != height || !map.IsBuildable(x + i, z) || map.IsWater(tile)
                || state.Objects.KindAt(tile) != TileObjectKind.None || state.Roads.HasRoad(tile)
                || state.IsIndustry(x + i, z) || Scenery.Kind(map.SceneryData[tile]) != 0)
            {
                return false;
            }
        }

        return true;
    }
}
