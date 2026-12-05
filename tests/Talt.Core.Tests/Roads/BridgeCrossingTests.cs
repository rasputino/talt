using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Tests.Construction;
using Talt.Core.Tests.Rails;

namespace Talt.Core.Tests.Roads;

/// <summary>What may cross under a bridge (playtest 2026-12-05): only at a right angle.</summary>
public sealed class BridgeCrossingTests
{
    [Fact]
    public void RoadBridge_OverAPerpendicularRoad_IsBuilt()
    {
        var kit = new RoadKit();
        kit.Road(20, 2, 20, 30);

        var result = kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10));

        Assert.True(result.Succeeded, result.ReasonCode);
        Assert.Equal(RoadFeatures.OverBridgeX, kit.Piece(20, 10).Flags);
        Assert.True(kit.Route(17, 10, 23, 10) > 0);
        Assert.True(kit.Route(20, 2, 20, 30) > 0);
    }

    [Fact]
    public void RoadBridge_OverADiagonalRoad_IsRefused()
    {
        var kit = new RoadKit();
        kit.Road(10, 20, 30, 0);

        var result = kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10));

        Assert.Equal(ConstructionReasons.BridgeCrossing, result.ReasonCode);
    }

    [Fact]
    public void RoadBridge_OverAParallelRoad_IsRefused()
    {
        var kit = new RoadKit();
        kit.Road(2, 10, 30, 10);

        var result = kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10));

        Assert.Equal(ConstructionReasons.BridgeCrossing, result.ReasonCode);
    }

    [Fact]
    public void RoadBridge_OverARailCrossingAtARightAngle_IsBuilt()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(20, 2, 20, 30).Succeeded, kit.Last.ReasonCode);

        var result = kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10));

        Assert.True(result.Succeeded, result.ReasonCode);
        Assert.Equal(RoadFeatures.OverBridgeX, kit.State.Roads.FlagsAt(kit.Tile(20, 10)));
    }

    [Fact]
    public void RailBridge_OverAPerpendicularRoad_IsBuilt()
    {
        var kit = new RailKit();
        Assert.True(kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", 20, 2, 20, 30)).Succeeded, kit.Last.ReasonCode);

        var result = kit.Run(new BuildRailBridgeCommand(Company.PlayerId, "normal", 17, 10, 23, 10));

        Assert.True(result.Succeeded, result.ReasonCode);
        Assert.Equal(RailFeatures.OverBridgeX, kit.Rails.FlagsAt(kit.Tile(20, 10)));
    }

    [Fact]
    public void RailBridge_OverADiagonalRoad_IsRefused()
    {
        var kit = new RailKit();
        Assert.True(kit.Run(new BuildRoadCommand(Company.PlayerId, "paved", 10, 20, 30, 0)).Succeeded, kit.Last.ReasonCode);

        var result = kit.Run(new BuildRailBridgeCommand(Company.PlayerId, "normal", 17, 10, 23, 10));

        Assert.Equal(ConstructionReasons.BridgeCrossing, result.ReasonCode);
    }

    [Fact]
    public void RoadUnderAnExistingBridge_MustCrossItAtARightAngle()
    {
        var kit = new RoadKit();
        Assert.True(kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10)).Succeeded, kit.Last.ReasonCode);

        Assert.True(kit.Road(20, 2, 20, 30).Succeeded, kit.Last.ReasonCode);
        Assert.Equal(RoadFeatures.OverBridgeX, kit.Piece(20, 10).Flags);
        Assert.True(kit.Route(20, 2, 20, 30) > 0);
    }

    [Fact]
    public void AllowsUnderBridge_OnlyAcceptsARightAngleCrossing()
    {
        var kit = new RoadKit();
        Assert.True(kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 17, 10, 23, 10)).Succeeded, kit.Last.ReasonCode);
        var flags = kit.Piece(20, 10).Flags;

        Assert.True(BridgeRules.AllowsUnderBridge((byte)(Dir8.Bit(Dir8.N) | Dir8.Bit(Dir8.S)), flags, RailFeatures.None));
        Assert.False(BridgeRules.AllowsUnderBridge((byte)(Dir8.Bit(Dir8.E) | Dir8.Bit(Dir8.W)), flags, RailFeatures.None));
        Assert.False(BridgeRules.AllowsUnderBridge((byte)(Dir8.Bit(Dir8.NE) | Dir8.Bit(Dir8.SW)), flags, RailFeatures.None));
    }

    [Fact]
    public void BridgeSurface_RampsFromTheGroundToTheDeckAndBack()
    {
        var kit = new RoadKit();
        Assert.True(kit.Run(new BuildBridgeCommand(Company.PlayerId, "paved", 10, 10, 18, 10)).Succeeded, kit.Last.ReasonCode);
        var map = kit.State.Map;

        // Start end tile (10): the outer edge is at ground level and the inner edge at the deck.
        Assert.True(BridgeRules.TryRoadSurfaceHeight(kit.Roads, map, 10.01f, 10.5f, 11f, out var outer));
        Assert.InRange(outer, 10f, 10.05f);
        Assert.True(BridgeRules.TryRoadSurfaceHeight(kit.Roads, map, 10.99f, 10.5f, 11f, out var inner));
        Assert.InRange(inner, 10.95f, 11f);

        // The span is level at the deck height.
        Assert.True(BridgeRules.TryRoadSurfaceHeight(kit.Roads, map, 14.5f, 10.5f, 11f, out var deck));
        Assert.Equal(11f, deck);

        // Far end tile (18): the inner edge is high and the outer edge back at ground level.
        Assert.True(BridgeRules.TryRoadSurfaceHeight(kit.Roads, map, 18.01f, 10.5f, 11f, out var farInner));
        Assert.InRange(farInner, 10.95f, 11f);
        Assert.True(BridgeRules.TryRoadSurfaceHeight(kit.Roads, map, 18.99f, 10.5f, 11f, out var farOuter));
        Assert.InRange(farOuter, 10f, 10.05f);
    }
}
