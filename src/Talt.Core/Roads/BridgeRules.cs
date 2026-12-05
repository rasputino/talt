using Talt.Core.Maps;
using Talt.Core.Rails;

namespace Talt.Core.Roads;

/// <summary>
/// What may pass under a bridge (playtest 2026-12-05): a road or track below the deck must cross the
/// bridge at a right angle, and building the bridge over an existing way is checked the same way. Also
/// the bridge surface height (ramp and deck) shared by the vehicle and train pose code.
/// </summary>
public static class BridgeRules
{
    private const RoadFeatures RoadBridges = RoadFeatures.OverBridgeX | RoadFeatures.OverBridgeZ;
    private const RailFeatures RailBridges = RailFeatures.OverBridgeX | RailFeatures.OverBridgeZ;

    /// <summary>True when a bridge passes above the tile in either layer.</summary>
    public static bool HasBridgeAbove(RoadFeatures road, RailFeatures rail) =>
        (road & RoadBridges) != 0 || (rail & RailBridges) != 0;

    /// <summary>
    /// True when a piece with <paramref name="links"/> crossing under the bridge in
    /// <paramref name="bridgeDirection"/> is a single straight movement at a right angle. A tile with no
    /// piece is always allowed (it only carries the bridge's passing flag).
    /// </summary>
    public static bool CrossesUnderBridge(byte links, int bridgeDirection)
    {
        if (links == 0)
        {
            return true;
        }

        var across = Dir8.Rotate(bridgeDirection, 2);
        var pair = (byte)(Dir8.Bit(across) | Dir8.Bit(Dir8.Opposite(across)));
        return links == pair;
    }

    /// <summary>
    /// True when a piece on a tile that already has a bridge above may be built: the bridge axis comes
    /// from the passing flags, and the piece must cross it at a right angle (or there is no piece).
    /// </summary>
    public static bool AllowsUnderBridge(byte links, RoadFeatures road, RailFeatures rail)
    {
        if (!HasBridgeAbove(road, rail))
        {
            return true;
        }

        var alongX = (road & RoadFeatures.OverBridgeX) != 0 || (rail & RailFeatures.OverBridgeX) != 0;
        var alongZ = (road & RoadFeatures.OverBridgeZ) != 0 || (rail & RailFeatures.OverBridgeZ) != 0;
        if (alongX == alongZ)
        {
            return false; // Two bridges crossing above the same tile: no room for a right-angle crossing.
        }

        return CrossesUnderBridge(links, alongX ? Dir8.E : Dir8.N);
    }

    /// <summary>
    /// Bridge surface height at a world point, in tile heights: the ramp of a bridge end tile, or the deck
    /// when <paramref name="deckHeight"/> is given and the point is over the bridge's span. False when the
    /// point is not on a bridge surface. Only the tile's flag byte is read unless the tile carries a bridge, so the
    /// pose copy of tens of thousands of vehicles stays cheap (see the pose copy benchmark in ARCHITECTURE.md).
    /// </summary>
    public static bool TryRoadSurfaceHeight(RoadLayer roads, MapData map, float x, float z, float? deckHeight, out float height)
    {
        var tx = Math.Clamp((int)MathF.Floor(x), 0, map.Width - 1);
        var tz = Math.Clamp((int)MathF.Floor(z), 0, map.Depth - 1);
        var tile = map.Index(tx, tz);
        var flags = roads.FlagsAt(tile);
        if ((flags & RoadFeatures.BridgeEnd) != 0)
        {
            height = RampHeight(map, tile, tx, tz, x, z, roads.PieceAt(tile).LongLinkDirection);
            return true;
        }

        if (deckHeight is { } deck && (flags & RoadBridges) != 0)
        {
            height = deck;
            return true;
        }

        height = 0f;
        return false;
    }

    /// <summary>The rail counterpart of <see cref="TryRoadSurfaceHeight"/>.</summary>
    public static bool TryRailSurfaceHeight(RailLayer rails, MapData map, float x, float z, float? deckHeight, out float height)
    {
        var tx = Math.Clamp((int)MathF.Floor(x), 0, map.Width - 1);
        var tz = Math.Clamp((int)MathF.Floor(z), 0, map.Depth - 1);
        var tile = map.Index(tx, tz);
        var flags = rails.FlagsAt(tile);
        if ((flags & RailFeatures.BridgeEnd) != 0)
        {
            height = RampHeight(map, tile, tx, tz, x, z, rails.PieceAt(tile).LongLinkDirection);
            return true;
        }

        if (deckHeight is { } deck && (flags & RailBridges) != 0)
        {
            height = deck;
            return true;
        }

        height = 0f;
        return false;
    }

    /// <summary>
    /// Height of a bridge end tile's ramp: <c>h</c> at the outer edge, <c>h + 1</c> at the inner edge,
    /// following the tile's long-link direction (which points towards the span).
    /// </summary>
    private static float RampHeight(MapData map, int tile, int tx, int tz, float x, float z, int direction)
    {
        var along = ((x - tx - 0.5f) * Dir8.OffsetX(direction)) + ((z - tz - 0.5f) * Dir8.OffsetZ(direction));
        return map.Heights[tile] + 0.5f + Math.Clamp(along, -0.5f, 0.5f);
    }
}
