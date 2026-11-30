using Talt.Core.Construction;
using Talt.Core.Roads;

namespace Talt.Core.Towns;

/// <summary>
/// Street generation and extension on the town's grid (playtest review: towns grow in regular blocks).
/// Streets only run along the town's lattice lines, a new segment always spans a whole block from one
/// crossing to the next, and a segment is laid all at once or not at all, so towns never get 1-tile stubs,
/// doubled or adjacent parallel roads, or tiny loops. Blocks are opened next to streets that already exist,
/// which makes the lattice grow outward as a grid while it follows slopes and water: a block that a lake,
/// a cliff or an industry cuts in two is simply not opened, and the town grows somewhere else. Player-built
/// roads are never replaced: a town street adds its link to such a piece and ends there. Towns never build
/// bridges or tunnels and never terraform.
/// </summary>
public sealed partial class TownRegistry
{
    /// <summary>Tiles beyond the town radius where streets may still be laid (the outer blocks).</summary>
    private const int StreetReach = 8;

    private const int StreetAttempts = 24;
    private const int MaxSegment = 64;

    /// <summary>Scratch buffers of the street segment being planned (no allocation per month).</summary>
    private readonly int[] _segmentTiles = new int[MaxSegment + 4];
    private readonly byte[] _segmentLinks = new byte[MaxSegment + 4];
    private int _segmentCount;
    private bool _networkPending;

    /// <summary>
    /// Lays the streets a new town starts with: the edges of a square patch of blocks around its centre, two blocks
    /// across for a village and more for a town or a city.
    /// </summary>
    /// <remarks>
    /// The middle lines come first, then every other line, and every segment is tried from both ends. A segment always
    /// joins the streets that already exist there and stops at the first one it meets, so the core is one connected
    /// network even where water or a cliff cuts a piece away.
    /// </remarks>
    private void LayFoundingStreets(int town)
    {
        var type = _state.RoadRules.BestOrdinaryType(_state.Year);
        if (type < 0)
        {
            return;
        }

        var grid = GridOf(town);
        var random = _townRandom[town];
        var growth = Rules.Growth;
        var blocks = growth.FoundingBlocks
            + (_targets[town] >= growth.FoundingCityPopulation ? 2 : _targets[town] >= growth.FoundingTownPopulation ? 1 : 0);
        var column = grid.ColumnOf(_centreX[town]) - random.NextInt(blocks - 1);
        var row = grid.RowOf(_centreZ[town]) - random.NextInt(blocks - 1);
        var middleColumn = column + (blocks / 2);
        var middleRow = row + (blocks / 2);

        // The middle lines first, from the middle outwards, then every other line of the patch: every block edge of
        // the patch has a neighbour it can join by the time it is laid.
        for (var r = middleRow; r < row + blocks; r++)
        {
            LayEdge(town, grid, alongX: false, grid.LineX(middleColumn), grid.LineZ(r), grid.LineZ(r + 1), type);
        }

        for (var r = middleRow - 1; r >= row; r--)
        {
            LayEdge(town, grid, alongX: false, grid.LineX(middleColumn), grid.LineZ(r), grid.LineZ(r + 1), type);
        }

        for (var c = middleColumn; c < column + blocks; c++)
        {
            LayEdge(town, grid, alongX: true, grid.LineZ(middleRow), grid.LineX(c), grid.LineX(c + 1), type);
        }

        for (var c = middleColumn - 1; c >= column; c--)
        {
            LayEdge(town, grid, alongX: true, grid.LineZ(middleRow), grid.LineX(c), grid.LineX(c + 1), type);
        }

        for (var c = 0; c <= blocks; c++)
        {
            if (c == middleColumn)
            {
                continue;
            }

            for (var r = 0; r < blocks; r++)
            {
                LayEdge(town, grid, alongX: false, grid.LineX(column + c), grid.LineZ(row + r), grid.LineZ(row + r + 1), type);
            }
        }

        for (var r = 0; r <= blocks; r++)
        {
            if (r == middleRow)
            {
                continue;
            }

            for (var c = 0; c < blocks; c++)
            {
                LayEdge(town, grid, alongX: true, grid.LineZ(row + r), grid.LineX(column + c), grid.LineX(column + c + 1), type);
            }
        }
    }

    /// <summary>Lays the edge of a block from whichever of its two ends already holds a street.</summary>
    private bool LayEdge(int town, in TownGrid grid, bool alongX, int line, int from, int to, int type) =>
        TryLaySegment(town, grid, alongX, line, from, to, type)
        || TryLaySegment(town, grid, alongX, line, to, from, type);

    /// <summary>
    /// Tries to lay one street segment for a town; true when road pieces were added (research R6). Streets grow
    /// from an existing town street along the lattice line it belongs to, one whole block at a time: only the
    /// crossings of the town's lattice can be extended (a street that ends anywhere else ends at a road it
    /// joined), so every candidate is a crossing within reach of the centre.
    /// </summary>
    private bool TryExtendStreet(int town)
    {
        var type = _state.RoadRules.BestOrdinaryType(_state.Year);
        if (type < 0)
        {
            return false;
        }

        var random = _townRandom[town];
        var owner = TileOwner.Town(town);
        var grid = GridOf(town);
        var reach = RadiusOf(town) + StreetReach;
        var columns = (reach / grid.BlockX) + 1;
        var rows = (reach / grid.BlockZ) + 1;
        var centreColumn = grid.ColumnOf(_centreX[town]);
        var centreRow = grid.RowOf(_centreZ[town]);
        var roads = _state.Roads;
        for (var attempt = 0; attempt < StreetAttempts; attempt++)
        {
            var x = grid.LineX(centreColumn + random.NextInt(-columns, columns + 1));
            var z = grid.LineZ(centreRow + random.NextInt(-rows, rows + 1));
            if (!_map.Contains(x, z))
            {
                continue;
            }

            var tile = _map.Index(x, z);
            if (!roads.HasRoad(tile) || _state.Objects.OwnerAt(tile) != owner || !OrdinaryPiece(roads.PieceAt(tile)) || IsStation(tile))
            {
                continue;
            }

            var links = roads.PieceAt(tile).Links;
            var first = random.NextInt(4) * 2;

            // Two passes: first the segments whose far end already holds a street (they close a block and make
            // junctions, which is what keeps the layout a grid), then the ones that extend the lattice outward.
            for (var pass = 0; pass < 2; pass++)
            {
                for (var k = 0; k < 4; k++)
                {
                    var direction = (first + (k * 2)) & 7;
                    if ((links & Dir8.Bit(direction)) != 0)
                    {
                        continue;
                    }

                    var alongX = direction is Dir8.E or Dir8.W;
                    var length = direction switch
                    {
                        Dir8.N => grid.DistanceNorth(z),
                        Dir8.S => grid.DistanceSouth(z),
                        Dir8.E => grid.DistanceEast(x),
                        _ => grid.DistanceWest(x),
                    };
                    var target = (alongX ? x : z) + (length * (direction is Dir8.E or Dir8.S ? 1 : -1));
                    var farX = alongX ? target : x;
                    var farZ = alongX ? z : target;
                    var closes = _map.Contains(farX, farZ) && roads.HasRoad(_map.Index(farX, farZ));
                    if (closes != (pass == 0))
                    {
                        continue;
                    }

                    if (TryLaySegment(town, grid, alongX, alongX ? z : x, alongX ? x : z, target, type))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Plans a straight street segment along one lattice line, from the tile coordinate <paramref name="from"/>
    /// to <paramref name="to"/> (both ends of the block), then writes it in one batch. The tile at
    /// <paramref name="from"/> is the anchor of the segment and is always part of it: it either already holds a
    /// road or is free land. The segment is all or nothing: if any tile on the way is water, a cliff, an
    /// industry, a station, another road's piece that cannot take the link, or an adjacent parallel road,
    /// nothing is written.
    /// </summary>
    private bool TryLaySegment(int town, in TownGrid grid, bool alongX, int line, int from, int to, int type)
    {
        if (from == to)
        {
            return false;
        }

        _segmentCount = 0;
        var step = to > from ? 1 : -1;
        var direction = alongX ? (step > 0 ? Dir8.E : Dir8.W) : (step > 0 ? Dir8.S : Dir8.N);
        var back = Dir8.Opposite(direction);
        var limit = RadiusOf(town) + Math.Max(StreetReach, grid.BlockX + grid.BlockZ);
        var previousHeight = -1;
        var added = 0;
        for (var coordinate = from; ; coordinate += step)
        {
            var x = alongX ? coordinate : line;
            var z = alongX ? line : coordinate;
            if (!_map.Contains(x, z) || Math.Max(Math.Abs(x - _centreX[town]), Math.Abs(z - _centreZ[town])) > limit)
            {
                return false;
            }

            var tile = _map.Index(x, z);
            var height = _map.Heights[tile];
            if (previousHeight >= 0 && Math.Abs(previousHeight - height) > 1)
            {
                return false;
            }

            previousHeight = height;
            var piece = _state.Roads.PieceAt(tile);
            byte links;
            if (piece.HasRoad)
            {
                if (!OrdinaryPiece(piece) || IsStation(tile))
                {
                    return false;
                }

                if (coordinate != from)
                {
                    // Joining an existing road (the town's, the player's or another town's): add the one link
                    // that reaches it and stop there. Two existing roads in a row leave nothing to lay.
                    if (added == 0)
                    {
                        return false;
                    }

                    links = (byte)(piece.Links | Dir8.Bit(back));
                    if (!RoadSeeder.ShapeAllows(_map, tile, links))
                    {
                        return false;
                    }

                    Plan(tile, links);
                    break;
                }

                // The anchor is the street the segment grows from: it takes the link towards the new tiles and
                // the segment goes on past it.
                links = (byte)(piece.Links | Dir8.Bit(direction));
                if (!RoadSeeder.ShapeAllows(_map, tile, links))
                {
                    return false;
                }

                Plan(tile, links);
                if (coordinate == to)
                {
                    break;
                }

                continue;
            }

            if (!StreetTileFree(tile) || !StreetSideClear(grid, tile, alongX))
            {
                return false;
            }

            // A corner keeps one link and a middle tile two, so every piece is straight and both ends of the
            // segment keep the ramp rules of feature 007.
            links = 0;
            if (coordinate != from)
            {
                links |= Dir8.Bit(back);
            }

            if (coordinate != to)
            {
                links |= Dir8.Bit(direction);
            }

            if (!RoadSeeder.ShapeAllows(_map, tile, links))
            {
                return false;
            }

            Plan(tile, links);
            added++;
            if (coordinate == to)
            {
                break;
            }
        }

        if (added == 0)
        {
            return false;
        }

        ApplySegment(town, type);
        return true;
    }

    /// <summary>True when a road piece may be extended or connected to by a town: a plain, non-motorway piece.</summary>
    private bool OrdinaryPiece(in RoadPiece piece) =>
        piece.HasRoad
        && (piece.Flags & (RoadFeatures.LongLinkEnd | RoadFeatures.Connector)) == 0
        && !_state.RoadRules.IsMotorway(piece.TypeIndex);

    /// <summary>Station pieces (feature 010): towns never extend or join their streets through them.</summary>
    private bool IsStation(int tile) => (_state.Stations?.HasPiece(tile) ?? false) || (_state.Depots?.HasDepot(tile) ?? false);

    /// <summary>A tile a new street piece may use: land, nothing on it, nothing passing, no industry.</summary>
    private bool StreetTileFree(int tile)
    {
        var x = tile % _map.Width;
        var z = tile / _map.Width;
        return !_map.IsWater(tile)
            && _state.Objects.KindAt(tile) == TileObjectKind.None
            && (_state.Roads.FlagsAt(tile) & RoadFeatures.Passing) == 0
            && !_state.IsIndustry(x, z);
    }

    /// <summary>
    /// No street is laid next to another parallel one: the sides of a new street tile (the neighbours at right
    /// angles to it) must be free, except at a crossing of the town's lattice, where a side road is the crossing
    /// street itself.
    /// </summary>
    private bool StreetSideClear(in TownGrid grid, int tile, bool alongX)
    {
        var x = tile % _map.Width;
        var z = tile / _map.Width;
        if (alongX ? grid.IsVerticalLine(x) : grid.IsHorizontalLine(z))
        {
            return true;
        }

        var roads = _state.Roads;
        for (var side = 0; side < 8; side += 2)
        {
            if (alongX == (side is Dir8.E or Dir8.W))
            {
                continue;
            }

            var nx = x + Dir8.OffsetX(side);
            var nz = z + Dir8.OffsetZ(side);
            if (_map.Contains(nx, nz) && roads.HasRoad(_map.Index(nx, nz)))
            {
                return false;
            }
        }

        return true;
    }

    private void Plan(int tile, byte links)
    {
        for (var i = 0; i < _segmentCount; i++)
        {
            if (_segmentTiles[i] == tile)
            {
                _segmentLinks[i] = links;
                return;
            }
        }

        _segmentTiles[_segmentCount] = tile;
        _segmentLinks[_segmentCount] = links;
        _segmentCount++;
    }

    /// <summary>Writes the planned links; new pieces belong to the town. Updates the network unless founding.</summary>
    private void ApplySegment(int town, int type)
    {
        var tiles = _segmentTiles.AsSpan(0, _segmentCount);
        if (!_founding)
        {
            _state.Network.BeforeChange(tiles);
        }

        var owner = TileOwner.Town(town);
        for (var i = 0; i < _segmentCount; i++)
        {
            var tile = _segmentTiles[i];
            var piece = _state.Roads.PieceAt(tile);
            var links = _segmentLinks[i];
            var updated = piece with
            {
                Links = links,
                Exits = (byte)(piece.Exits | links),
                Type = piece.HasRoad ? piece.Type : (byte)(type + 1),
            };
            _state.PlaceTownRoad(tile, updated, owner, newPiece: !piece.HasRoad, notify: !_founding);
        }

        if (!_founding)
        {
            // Rebuilt once after the month's growth (AdvanceMonth), not per segment.
            _state.Network.MarkChanged(tiles);
            _networkPending = true;
        }

        Version++;
    }
}
