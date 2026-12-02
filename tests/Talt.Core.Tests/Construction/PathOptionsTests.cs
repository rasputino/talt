using System.Text.Json;
using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Tests.Rails;
using Talt.Core.Tests.Roads;

namespace Talt.Core.Tests.Construction;

/// <summary>Path drag options of the track and road tools (playtest 2026-11-30): snapping, fixed runs, free turns.</summary>
public sealed class PathOptionsTests
{
    [Theory]
    [InlineData(PathDirection.Automatic, 13, 17, 13, 17)]
    [InlineData(PathDirection.NorthSouth, 13, 17, 10, 17)]
    [InlineData(PathDirection.EastWest, 13, 17, 13, 10)]
    [InlineData(PathDirection.NorthWestSouthEast, 14, 17, 16, 16)] // dx 4, dz 7: k = round(11 / 2) = 6.
    [InlineData(PathDirection.NorthWestSouthEast, 4, 6, 5, 5)]
    [InlineData(PathDirection.NorthEastSouthWest, 14, 6, 14, 6)]
    [InlineData(PathDirection.NorthEastSouthWest, 13, 9, 12, 8)] // dx 3, dz −1: k = 2.
    public void EndsSnapOntoTheFixedLine(PathDirection direction, int x, int z, int expectedX, int expectedZ)
    {
        Assert.Equal((expectedX, expectedZ), PathOptions.Snap(direction, (10, 10), (x, z), 64, 64));
        var options = new PathOptions(direction, false);
        Assert.NotEqual(PathOptions.OffTheLine, options.FixedStep((10, 10), (expectedX, expectedZ)));
    }

    [Fact]
    public void SnappedEndsStayOnTheMap()
    {
        Assert.Equal((0, 4), PathOptions.Snap(PathDirection.NorthEastSouthWest, (2, 2), (-5, 9), 64, 64));
        Assert.Equal((63, 61), PathOptions.Snap(PathDirection.NorthWestSouthEast, (60, 58), (90, 90), 64, 64));
        Assert.Equal((5, 63), PathOptions.Snap(PathDirection.NorthSouth, (5, 5), (9, 99), 64, 64));
    }

    [Fact]
    public void FixedStepNamesTheDirectionOrRefusesOffTheLine()
    {
        var ns = new PathOptions(PathDirection.NorthSouth, false);
        Assert.Equal(Dir8.S, ns.FixedStep((5, 5), (5, 9)));
        Assert.Equal(Dir8.N, ns.FixedStep((5, 5), (5, 1)));
        Assert.Equal(PathOptions.OffTheLine, ns.FixedStep((5, 5), (6, 9)));
        Assert.Equal(-1, ns.FixedStep((5, 5), (5, 5)));
        Assert.Equal(Dir8.NE, new PathOptions(PathDirection.NorthEastSouthWest, false).FixedStep((5, 5), (8, 2)));
        Assert.Equal(Dir8.NW, new PathOptions(PathDirection.NorthWestSouthEast, false).FixedStep((5, 5), (3, 3)));
        Assert.Equal(-1, default(PathOptions).FixedStep((5, 5), (9, 1)));
    }

    [Fact]
    public void DefaultOptionsAreNotWritten()
    {
        // Older recorded sessions have no option fields; commands without options write none, so they look the same.
        Assert.DoesNotContain("direction", Json(new BuildRailCommand(0, "normal", 1, 2, 3, 4)), StringComparison.Ordinal);
        Assert.DoesNotContain("freeTurns", Json(new BuildRoadCommand(0, "paved", 1, 2, 3, 4)), StringComparison.Ordinal);
        var written = Json(new BuildRailCommand(0, "normal", 1, 2, 1, 9, new PathOptions(PathDirection.NorthSouth, true)));
        Assert.Contains("\"direction\":\"northSouth\"", written, StringComparison.Ordinal);
        Assert.Contains("\"freeTurns\":true", written, StringComparison.Ordinal);
    }

    private static string Json(ISimulationCommand command)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            CommandSerializer.Write(writer, command);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A cliff of +3 on (15, 10): too steep for track or road, so routes go round it.</summary>
    private static TestMap Cliff() => new TestMap().Height(15, 10, 13);

    [Fact]
    public void FixedTrackDirectionBuildsAStraightRunOrRefuses()
    {
        var kit = new RailKit(new TestMap());
        var straight = new PathOptions(PathDirection.EastWest, false);
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 5, 20, 25, 20, straight)).Succeeded, kit.Last.ReasonCode);
        for (var x = 6; x < 25; x++)
        {
            Assert.Equal((byte)(Dir8.Bit(Dir8.E) | Dir8.Bit(Dir8.W)), kit.Rails.LinksAt(kit.Tile(x, 20)));
        }

        // Diagonal runs too.
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 5, 30, 15, 40, new PathOptions(PathDirection.NorthWestSouthEast, false))).Succeeded,
            kit.Last.ReasonCode);
        Assert.Equal((byte)(Dir8.Bit(Dir8.NW) | Dir8.Bit(Dir8.SE)), kit.Rails.LinksAt(kit.Tile(10, 35)));

        // An end off the fixed line is refused.
        Assert.False(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 30, 5, 34, 9, straight)).Succeeded);
    }

    [Fact]
    public void FixedTrackDirectionStopsAtAnObstacleInsteadOfRoutingRound()
    {
        var automatic = new RailKit(Cliff());
        Assert.True(automatic.Track(10, 10, 20, 10).Succeeded, automatic.Last.ReasonCode);
        Assert.False(automatic.Rails.HasRail(automatic.Tile(15, 10)));

        var kit = new RailKit(Cliff());
        var plan = new ConstructionPlan();
        var result = new BuildRailCommand(Company.PlayerId, "normal", 10, 10, 20, 10, new PathOptions(PathDirection.EastWest, false))
            .Preview(kit.State, new ConstructionPlanner(), plan);
        Assert.False(result.Succeeded);
        Assert.Equal(0, kit.Rails.RailTileCount);
        var problemAtCliff = false;
        foreach (var problem in plan.Problems)
        {
            problemAtCliff |= problem.Index == kit.Tile(15, 10) || problem.Index == kit.Tile(14, 10);
        }

        Assert.True(problemAtCliff, "the refusal names the cliff");
    }

    [Fact]
    public void FreeTurnsMakeAnLShapedTrack()
    {
        var gentle = new RailKit();
        Assert.True(gentle.Track(10, 10, 20, 20).Succeeded);
        Assert.Equal(0, Corners(gentle));

        var kit = new RailKit();
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 10, 10, 20, 20, new PathOptions(PathDirection.Automatic, true))).Succeeded,
            kit.Last.ReasonCode);
        Assert.Equal(1, Corners(kit));
        for (var tile = 0; tile < kit.Rails.Width * kit.Rails.Depth; tile++)
        {
            var links = kit.Rails.LinksAt(tile);
            Assert.Equal(0, links & 0b1010_1010); // No diagonal links: an L along the grid.
        }
    }

    [Fact]
    public void FreeTurnsDoNotMakeCornersWhenTheRulesForbidThem()
    {
        var kit = new RailKit();
        kit.State.RailRules = RailRules.FromJson(RailRules.ReadResource().Replace("\"allowed\": true", "\"allowed\": false", StringComparison.Ordinal),
            Content.GameContent.Default);
        Assert.True(kit.Run(new BuildRailCommand(Company.PlayerId, "normal", 10, 10, 20, 20, new PathOptions(PathDirection.Automatic, true))).Succeeded,
            kit.Last.ReasonCode);
        Assert.Equal(0, Corners(kit));
    }

    private static int Corners(RailKit kit)
    {
        var count = 0;
        for (var tile = 0; tile < kit.Rails.Width * kit.Rails.Depth; tile++)
        {
            count += RailGeometry.IsCorner(kit.Rails.LinksAt(tile)) ? 1 : 0;
        }

        return count;
    }

    [Fact]
    public void FixedRoadDirectionBuildsAStraightRunOrRefuses()
    {
        var automatic = new RoadKit(Cliff());
        Assert.True(automatic.Road(10, 10, 20, 10).Succeeded, automatic.Last.ReasonCode);
        Assert.False(automatic.Piece(15, 10).HasRoad);

        var kit = new RoadKit(Cliff());
        Assert.False(kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", 10, 10, 20, 10, new PathOptions(PathDirection.EastWest, false))).Succeeded);
        Assert.False(kit.Piece(12, 10).HasRoad);
        Assert.True(kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", 10, 20, 20, 30, new PathOptions(PathDirection.NorthWestSouthEast, false))).Succeeded,
            kit.Last.ReasonCode);
        Assert.True(kit.Piece(15, 25).HasLink(Dir8.SE));
    }

    [Fact]
    public void FreeRoadTurnsMakeAnLShapedRoad()
    {
        var kit = new RoadKit();
        Assert.True(kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", 10, 10, 20, 20, new PathOptions(PathDirection.Automatic, true))).Succeeded,
            kit.Last.ReasonCode);
        for (var tile = 0; tile < kit.Roads.Width * kit.Roads.Depth; tile++)
        {
            Assert.Equal(0, kit.Roads.LinksAt(tile) & 0b1010_1010);
        }
    }
}
