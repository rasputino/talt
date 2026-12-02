using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Roads;

namespace Talt.Core.Rails;

/// <summary>
/// Automatic depot access (playtest review): the short level connector that joins a new rail depot to the nearest
/// track of its company, so a depot placed beside a line can be entered at once instead of being left unlinked.
/// </summary>
/// <remarks>
/// A depot has a single link and the switch rule forbids 90° kinks, so a depot beside a through line cannot join the
/// tile its entrance points at. The connector leaves the depot by its entrance and curves into the line (steps of at
/// most 45°) one or two tiles away. The rules are deterministic: the cheapest connector wins, ties go to the lower
/// entrance direction (N, E, S, W) and then to the search order. Both the command (<see cref="BuildRailDepotCommand"/>)
/// and the client tool use this class; the tool asks <see cref="ChooseDirection"/> for the entrance that gives the
/// depot access. A connector is level: track on a slope is left to the player's track tool.
/// When the depot has one free tile between it and the line, that tile becomes a fork (<see cref="TryFindWye"/>) that
/// joins the line diagonally on both sides, so trains enter from either direction at no extra track cost. A depot glued
/// to the line can only serve one direction with a short connector: serving both would need a loop round the shed.
/// </remarks>
public static class RailDepotAccess
{
    /// <summary>Most new track tiles a connector may add; the search also ends on one existing track tile.</summary>
    public const int MaxTiles = 2;

    /// <summary>Length <see cref="TryFind"/> needs for its path buffer (the new tiles and the track joined).</summary>
    public const int PathCapacity = MaxTiles + 1;

    /// <summary>
    /// The entrance direction (N, E, S, W) that gives a depot on (x, z) access to its company's track with the cheapest
    /// connector, preferring one that serves both directions of the line. When no track is within reach it returns the
    /// first direction whose front tile is free, or east.
    /// </summary>
    /// <param name="state">Construction state the depot would be built in.</param>
    /// <param name="companyId">Company that builds and owns the depot.</param>
    /// <param name="x">Tile column of the depot.</param>
    /// <param name="z">Tile row of the depot.</param>
    public static int ChooseDirection(ConstructionState state, int companyId, int x, int z)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Map.Contains(x, z))
        {
            return Dir8.E;
        }

        Span<int> path = stackalloc int[PathCapacity];
        var best = -1;
        var bestCost = long.MaxValue;
        var bestCount = int.MaxValue;
        var bestBothWays = false;
        for (var direction = 0; direction < 8; direction += 2)
        {
            long cost;
            int count;
            var bothWays = TryFindWye(state, companyId, x, z, direction, out var wye);
            if (bothWays)
            {
                cost = wye.Cost;
                count = 1;
            }
            else if (!TryFind(state, companyId, x, z, direction, path, out count, out cost))
            {
                continue;
            }

            if (best < 0 || (bothWays && !bestBothWays) || (bothWays == bestBothWays && (cost < bestCost || (cost == bestCost && count < bestCount))))
            {
                best = direction;
                bestCost = cost;
                bestCount = count;
                bestBothWays = bothWays;
            }
        }

        return best >= 0 ? best : FreeDirection(state, x, z);
    }

    /// <summary>
    /// A connector that serves both directions of the line: the fork tile in front of the depot's entrance and the two
    /// track tiles it joins, one on each side of the depot along the line.
    /// </summary>
    /// <param name="Fork">The new track tile in front of the entrance (one link to the depot, one to each junction).</param>
    /// <param name="FirstJunction">Track tile joined on one side.</param>
    /// <param name="SecondJunction">Track tile joined on the other side.</param>
    /// <param name="Cost">Extra construction cost (the fork tile and its trees).</param>
    public readonly record struct Wye(int Fork, int FirstJunction, int SecondJunction, long Cost);

    /// <summary>
    /// Finds the two-way connector for a depot on (x, z) whose entrance points to <paramref name="direction"/>: the free
    /// tile in front of the entrance forks and joins the company's track diagonally on both sides, so trains reach the
    /// depot from either direction of the line. Costs one track tile, like the one-way connector.
    /// </summary>
    /// <param name="state">Construction state the depot would be built in.</param>
    /// <param name="companyId">Company that builds and owns the depot.</param>
    /// <param name="x">Tile column of the depot.</param>
    /// <param name="z">Tile row of the depot.</param>
    /// <param name="direction">Entrance direction of the depot (a straight direction, 0–7 even).</param>
    /// <param name="wye">The fork and the two track tiles it joins, with its cost.</param>
    public static bool TryFindWye(ConstructionState state, int companyId, int x, int z, int direction, out Wye wye)
    {
        ArgumentNullException.ThrowIfNull(state);
        wye = default;
        if (!state.Map.Contains(x, z) || (uint)direction > 7 || !Dir8.IsStraight(direction))
        {
            return false;
        }

        var depot = state.Map.Index(x, z);
        var height = state.Map.Heights[depot];
        var fork = state.Rails.Neighbour(depot, direction);
        if (fork < 0 || !IsFreeLand(state, fork, height))
        {
            return false;
        }

        var clockwise = Dir8.Rotate(direction, 1);
        var anticlockwise = Dir8.Rotate(direction, 7);
        if (!StepAllows(state, fork, clockwise, height) || !StepAllows(state, fork, anticlockwise, height))
        {
            return false;
        }

        var first = state.Rails.Neighbour(fork, clockwise);
        var second = state.Rails.Neighbour(fork, anticlockwise);
        if (first < 0 || second < 0
            || !CanJoin(state, companyId, first, clockwise, height)
            || !CanJoin(state, companyId, second, anticlockwise, height))
        {
            return false;
        }

        var cost = state.RailRules.Types[0].BuildCost;
        if (Scenery.Kind(state.Map.SceneryData[fork]) != 0)
        {
            cost += state.Rules.ClearTreeCost;
        }

        wye = new Wye(fork, first, second, cost);
        return true;
    }

    /// <summary>
    /// Finds the connector for a depot on (x, z) whose entrance points to <paramref name="direction"/>: writes the
    /// tiles after the depot into <paramref name="path"/> (the last one being the company's track it joins) and
    /// returns true. <paramref name="cost"/> is what the new tiles add to the action (track and cleared trees), so the
    /// caller charges exactly what the search compared.
    /// </summary>
    /// <param name="state">Construction state the depot would be built in.</param>
    /// <param name="companyId">Company that builds and owns the depot.</param>
    /// <param name="x">Tile column of the depot.</param>
    /// <param name="z">Tile row of the depot.</param>
    /// <param name="direction">Entrance direction of the depot (a straight direction, 0–7 even).</param>
    /// <param name="path">Buffer of at least <see cref="PathCapacity"/> entries for the result.</param>
    /// <param name="count">Number of tiles written to <paramref name="path"/>.</param>
    /// <param name="cost">Extra construction cost of the connector.</param>
    public static bool TryFind(ConstructionState state, int companyId, int x, int z, int direction, Span<int> path, out int count, out long cost)
    {
        ArgumentNullException.ThrowIfNull(state);
        count = 0;
        cost = 0;
        if (path.Length < PathCapacity || !state.Map.Contains(x, z) || (uint)direction > 7 || !Dir8.IsStraight(direction))
        {
            return false;
        }

        var depot = state.Map.Index(x, z);
        var height = state.Map.Heights[depot];
        Span<int> current = stackalloc int[PathCapacity];
        var bestCount = 0;
        var bestCost = 0L;
        Explore(state, companyId, depot, height, direction, 0, 0, current, path, ref bestCount, ref bestCost);
        count = bestCount;
        cost = bestCost;
        return bestCount > 0;
    }

    /// <summary>
    /// True when track on <paramref name="tile"/> may take a link from the tile behind it (step direction
    /// <paramref name="heading"/>): the company's plain track or a platform along its axis, level, without a signal or
    /// a long link, and still a valid shape with the new link that is not a sharp corner.
    /// </summary>
    internal static bool CanJoin(ConstructionState state, int companyId, int tile, int heading, int height)
    {
        var piece = state.Rails.PieceAt(tile);
        if (!piece.HasRail || piece.Signal != 0 || piece.LongDir != 0 || state.Map.Heights[tile] != height
            || !state.Objects.OwnerAt(tile).IsCompany(companyId))
        {
            return false;
        }

        var kind = state.Objects.KindAt(tile);
        if (kind == TileObjectKind.Station)
        {
            // A platform is joined along its track, never across it.
            if (!piece.HasLink(heading) && !piece.HasLink(Dir8.Opposite(heading)))
            {
                return false;
            }
        }
        else if (kind != TileObjectKind.Rail)
        {
            return false;
        }

        // The automatic access never makes a sharp corner: it would slow every train without the player choosing it.
        return RailGeometry.IsSmoothShape((byte)(piece.Links | Dir8.Bit(Dir8.Opposite(heading))));
    }

    /// <summary>
    /// Walks one step of the connector from <paramref name="tile"/> towards <paramref name="heading"/>: a free level tile
    /// continues the path (at most <see cref="MaxTiles"/> of them), the company's track ends it.
    /// </summary>
    private static void Explore(
        ConstructionState state, int companyId, int tile, int height, int heading, int depth, long spent,
        Span<int> current, Span<int> best, ref int bestCount, ref long bestCost)
    {
        if (!StepAllows(state, tile, heading, height))
        {
            return; // Off the map, on a slope the player builds by hand, or round a corner that is walled in.
        }

        var next = state.Rails.Neighbour(tile, heading);
        var kind = state.Objects.KindAt(next);
        if (state.Rails.HasRail(next) || kind is TileObjectKind.Rail or TileObjectKind.Station or TileObjectKind.RailDepot)
        {
            if (!CanJoin(state, companyId, next, heading, height))
            {
                return;
            }

            current[depth] = next;
            var total = depth + 1;
            if (bestCount == 0 || spent < bestCost || (spent == bestCost && total < bestCount))
            {
                bestCount = total;
                bestCost = spent;
                current[..total].CopyTo(best);
            }

            return;
        }

        if (!IsFreeLand(state, next, height) || depth + 1 > MaxTiles)
        {
            return;
        }

        var cost = state.RailRules.Types[0].BuildCost;
        if (Scenery.Kind(state.Map.SceneryData[next]) != 0)
        {
            cost += state.Rules.ClearTreeCost;
        }

        current[depth] = next;
        for (var d = 0; d < 8; d++)
        {
            if (RailGeometry.Turn(heading, d) > 1)
            {
                continue;
            }

            Explore(state, companyId, next, height, d, depth + 1, spent + cost, current, best, ref bestCount, ref bestCost);
        }
    }

    /// <summary>
    /// True when the connector may step from <paramref name="tile"/> towards <paramref name="heading"/>: a tile of the
    /// connector's height exists there and, for a diagonal step, the two tiles beside it do not stand above the track nor
    /// carry a crossing diagonal (the track tool's slope and crossing rules).
    /// </summary>
    private static bool StepAllows(ConstructionState state, int tile, int heading, int height)
    {
        var map = state.Map;
        var next = state.Rails.Neighbour(tile, heading);
        if (next < 0 || map.Heights[next] != height)
        {
            return false;
        }

        if (Dir8.IsStraight(heading))
        {
            return true;
        }

        var x = tile % map.Width;
        var z = tile / map.Width;
        var sideA = map.Index(x + Dir8.OffsetX(heading), z);
        var sideB = map.Index(x, z + Dir8.OffsetZ(heading));
        if (Surface(map, sideA) > height || Surface(map, sideB) > height)
        {
            return false;
        }

        var crossing = Dir8.FromOffset(-Dir8.OffsetX(heading), Dir8.OffsetZ(heading));
        return !state.Rails.PieceAt(sideA).HasLink(crossing) && !state.Rails.PieceAt(sideB).HasLink(crossing);
    }

    /// <summary>True when the tile is free, dry, level land without trees-blocking objects, roads or long links.</summary>
    private static bool IsFreeLand(ConstructionState state, int tile, int height)
    {
        if ((uint)tile >= (uint)(state.Map.Width * state.Map.Depth))
        {
            return false;
        }

        var map = state.Map;
        return map.Heights[tile] == height && !map.IsWater(tile)
            && !state.IsIndustry(tile % map.Width, tile / map.Width)
            && !state.Rails.HasRail(tile) && state.Objects.KindAt(tile) == TileObjectKind.None
            && !state.Roads.HasRoad(tile)
            && (state.Rails.FlagsAt(tile) & RailFeatures.Passing) == 0
            && (state.Roads.FlagsAt(tile) & RoadFeatures.Passing) == 0;
    }

    private static int Surface(MapData map, int tile) => Math.Max(map.Heights[tile], map.IsWater(tile) ? map.WaterLevels[tile] : 0);

    /// <summary>The first straight direction whose front tile is free level land, or east.</summary>
    private static int FreeDirection(ConstructionState state, int x, int z)
    {
        var map = state.Map;
        var tile = map.Index(x, z);
        var height = map.Heights[tile];
        for (var direction = 0; direction < 8; direction += 2)
        {
            var next = state.Rails.Neighbour(tile, direction);
            if (next < 0 || map.Heights[next] != height || map.IsWater(next)
                || state.Objects.KindAt(next) != TileObjectKind.None || state.Roads.HasRoad(next))
            {
                continue;
            }

            if (!state.IsIndustry(next % map.Width, next / map.Width))
            {
                return direction;
            }
        }

        return Dir8.E;
    }
}
