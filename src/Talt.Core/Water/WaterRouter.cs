using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Rails;

namespace Talt.Core.Water;

/// <summary>
/// Hierarchical A*: a level, completely flooded sector is one node. Mixed sectors keep exact tile nodes
/// so even a one-tile strait or lock survives compression. Every parent stores the actual crossing edge.
/// </summary>
internal sealed class WaterRouter
{
    private const int Side = 16;
    private const byte Mixed = 1;
    private const byte Open = 2;
    private const int CacheSlots = 256;
    private readonly WaterNetwork _water;
    private readonly MapData _map;
    private readonly int _columns;
    private readonly int _tiles;
    private readonly byte[] _kinds;
    private readonly SearchHeap _heap = new();
    private readonly TileSet _nodes = new();
    private readonly CacheEntry[] _cache;
    private readonly Dictionary<(int From, int To), int> _cached = new(CacheSlots);
    private int _nextCacheSlot;
    private Hop[] _hops = new Hop[1024];
    private int _goal;

    private readonly record struct Hop(int Cost, int Parent, int Exit, int Entry);
    private struct CacheEntry
    {
        public (int From, int To) Key;
        public List<int>? Tiles;
    }

    internal WaterRouter(WaterNetwork water, MapData map, bool useCache)
    {
        _water = water;
        _map = map;
        _columns = (map.Width + Side - 1) / Side;
        _tiles = map.Width * map.Depth;
        _kinds = new byte[_columns * ((map.Depth + Side - 1) / Side)];
        _cache = useCache ? new CacheEntry[CacheSlots] : [];
    }

    internal void Invalidate(int tile)
    {
        _kinds[Sector(tile)] = 0;
        _cached.Clear();
    }

    internal void Reset()
    {
        Array.Clear(_kinds);
        _cached.Clear();
    }

    internal bool Find(int from, int to, List<int> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        steps.Clear();
        if (!_water.CanNavigate(from) || !_water.CanNavigate(to))
        {
            return false;
        }

        var key = (from, to);
        if (_cached.TryGetValue(key, out var hit))
        {
            steps.AddRange(_cache[hit].Tiles!);
            return steps.Count > 0;
        }

        _goal = to;
        var destination = Node(to);
        _nodes.Clear();
        _heap.Clear();
        var start = _nodes.Add(Node(from), out _);
        _hops[start] = new Hop(0, -1, from, from);
        _heap.Push(Distance(from, to), 0, start);
        while (_heap.Count > 0)
        {
            var (cost, slot) = _heap.Pop();
            if (_hops[slot].Cost != cost)
            {
                continue;
            }

            var node = _nodes[slot];
            if (node == destination)
            {
                Reconstruct(slot, steps);
                break;
            }

            if (node >= _tiles)
            {
                ExpandOpen(node - _tiles, slot);
            }
            else
            {
                var x = node % _map.Width;
                if (x > 0) Cross(slot, node, node - 1);
                if (x + 1 < _map.Width) Cross(slot, node, node + 1);
                if (node >= _map.Width) Cross(slot, node, node - _map.Width);
                if (node < _tiles - _map.Width) Cross(slot, node, node + _map.Width);
            }
        }

        if (_cache.Length > 0)
        {
            ref var entry = ref _cache[_nextCacheSlot];
            // An invalidation can leave the same key in an inactive slot. Remove only its current mapping.
            if (_cached.TryGetValue(entry.Key, out var previous) && previous == _nextCacheSlot)
            {
                _cached.Remove(entry.Key);
            }

            entry.Key = key;
            entry.Tiles ??= [];
            entry.Tiles.Clear();
            entry.Tiles.AddRange(steps);
            _cached[key] = _nextCacheSlot;
            _nextCacheSlot = (_nextCacheSlot + 1) % CacheSlots;
        }

        return steps.Count > 0;
    }

    private int Sector(int tile) => ((tile / _map.Width / Side) * _columns) + (tile % _map.Width / Side);

    private int Node(int tile)
    {
        var sector = Sector(tile);
        return Kind(sector) == Open ? _tiles + sector : tile;
    }

    private byte Kind(int sector)
    {
        if (_kinds[sector] != 0)
        {
            return _kinds[sector];
        }

        var x0 = sector % _columns * Side;
        var z0 = sector / _columns * Side;
        var xEnd = Math.Min(x0 + Side, _map.Width);
        var zEnd = Math.Min(z0 + Side, _map.Depth);
        var level = _map.WaterLevels[_map.Index(x0, z0)];
        for (var z = z0; z < zEnd; z++)
        {
            for (var x = x0; x < xEnd; x++)
            {
                var tile = _map.Index(x, z);
                if (!_map.IsWater(tile) || _map.WaterLevels[tile] != level)
                {
                    return _kinds[sector] = Mixed;
                }
            }
        }

        return _kinds[sector] = Open;
    }

    private void ExpandOpen(int sector, int slot)
    {
        var width = _map.Width;
        var x0 = sector % _columns * Side;
        var z0 = sector / _columns * Side;
        var x1 = Math.Min(x0 + Side, width) - 1;
        var z1 = Math.Min(z0 + Side, _map.Depth) - 1;
        var aimX = Math.Clamp(_goal % width, x0, x1);
        var aimZ = Math.Clamp(_goal / width, z0, z1);
        if (x0 > 0)
        {
            CrossSide(slot, _map.Index(x0, z0), z1 - z0 + 1, width, -1, aimZ - z0);
        }
        if (x1 + 1 < width)
        {
            CrossSide(slot, _map.Index(x1, z0), z1 - z0 + 1, width, 1, aimZ - z0);
        }
        if (z0 > 0)
        {
            CrossSide(slot, _map.Index(x0, z0), x1 - x0 + 1, 1, -width, aimX - x0);
        }
        if (z1 + 1 < _map.Depth)
        {
            CrossSide(slot, _map.Index(x0, z1), x1 - x0 + 1, 1, width, aimX - x0);
        }
    }

    private void CrossSide(int slot, int start, int count, int stride, int offset, int aim)
    {
        var exit = start + (aim * stride);
        var next = exit + offset;
        if (Kind(Sector(next)) == Open && _water.CanTraverse(exit, next))
        {
            Relax(slot, exit, next);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            exit = start + (i * stride);
            Cross(slot, exit, exit + offset);
        }
    }

    private void Cross(int slot, int exit, int entry)
    {
        if (_water.CanTraverse(exit, entry))
        {
            Relax(slot, exit, entry);
        }
    }

    private void Relax(int parent, int exit, int entry)
    {
        var slot = _nodes.Add(Node(entry), out var fresh);
        var cost = _hops[parent].Cost + Distance(_hops[parent].Entry, exit) + 1;
        if (!fresh && cost >= _hops[slot].Cost)
        {
            return;
        }

        if (slot == _hops.Length)
        {
            Array.Resize(ref _hops, slot * 2);
        }

        _hops[slot] = new Hop(cost, parent, exit, entry);
        _heap.Push(cost + Distance(entry, _goal), cost, slot);
    }

    private int Distance(int a, int b) => Math.Abs((a % _map.Width) - (b % _map.Width))
        + Math.Abs((a / _map.Width) - (b / _map.Width));

    private void Reconstruct(int slot, List<int> steps)
    {
        var at = _goal;
        steps.Add(at);
        while (slot >= 0)
        {
            var hop = _hops[slot];
            var remainingX = (hop.Entry % _map.Width) - (at % _map.Width);
            var xStep = Math.Sign(remainingX);
            for (var i = 0; i < Math.Abs(remainingX); i++)
            {
                at += xStep;
                steps.Add(at);
            }

            var rowStep = Math.Sign(hop.Entry - at) * _map.Width;
            while (at != hop.Entry)
            {
                at += rowStep;
                steps.Add(at);
            }

            slot = hop.Parent;
            if (slot >= 0)
            {
                at = hop.Exit;
                steps.Add(at);
            }
        }

        steps.Reverse();
    }
}
