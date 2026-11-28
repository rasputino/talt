using Talt.Core.Determinism;
using Talt.Core.Maps;

namespace Talt.Core.Water;

/// <summary>Natural waterways and the company's canal and lock overlay. Tiles use the map's row-major indices.</summary>
public sealed partial class WaterNetwork : IStateHashable
{
    private readonly MapData _map;
    private readonly SortedList<int, bool> _canals = [];
    private readonly SortedList<long, Passage> _locks = [];
    private readonly Dictionary<int, int> _lockEnds = [];
    private readonly WaterRouter _router;
    private readonly record struct WaitingShip(long Arrival, int Id);

    private sealed class Passage
    {
        internal int Owner = -1;
        internal long Finish;
        internal long LastRelease = -1;
        internal readonly List<WaitingShip> Queue = [];
    }

    /// <summary>Constructs the overlay. A cache-free router is available for reference measurements.</summary>
    public WaterNetwork(MapData map, bool useCache = true)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _router = new WaterRouter(this, map, useCache);
    }

    /// <summary>Changes whenever navigable infrastructure changes.</summary>
    public int Version { get; private set; }

    /// <summary>Whether the tile belongs to a built canal.</summary>
    public bool HasCanal(int tile) => _canals.ContainsKey(tile);

    /// <summary>Whether a lock spans the specified edge, in either direction.</summary>
    public bool HasLock(int from, int to) => _locks.Count > 0 && _locks.ContainsKey(Edge(from, to));

    /// <summary>Whether a tile has a natural or built navigable surface.</summary>
    public bool CanNavigate(int tile) => InBounds(tile) && (_map.IsWater(tile) || HasCanal(tile) || _lockEnds.ContainsKey(tile));

    /// <summary>Height of the ship's water surface on a navigable tile.</summary>
    public int SurfaceLevel(int tile) => _map.IsWater(tile) ? _map.WaterLevels[tile] : _map.Heights[tile];

    /// <summary>Whether a cardinal step follows a connected waterway.</summary>
    public bool CanTraverse(int from, int to)
    {
        if (!CanNavigate(from) || !CanNavigate(to) || !Adjacent(from, to))
        {
            return false;
        }

        if (SurfaceLevel(from) == SurfaceLevel(to) || HasLock(from, to))
        {
            return true;
        }

        // Generated rivers follow the natural downhill drainage tree, including changes of level.
        var river = (byte)TileTraits.River;
        return _map.IsWater(from) && _map.IsWater(to) && ((_map.Flags[from] | _map.Flags[to]) & river) != 0;
    }

    /// <summary>Places or removes a canal tile. An absent segment and an already built segment are no-ops.</summary>
    public bool SetCanal(int tile, bool present)
    {
        if (!InBounds(tile) || _map.IsWater(tile) || HasCanal(tile) == present)
        {
            return false;
        }

        if (present)
        {
            _canals.Add(tile, true);
        }
        else
        {
            _canals.Remove(tile);
        }

        Changed(tile);
        return true;
    }

    /// <summary>Places or removes an edge lock. The high endpoint must be exactly one level above the low endpoint.</summary>
    public bool SetLock(int lowTile, int highTile, bool present)
    {
        if (!InBounds(lowTile) || !InBounds(highTile) || !Adjacent(lowTile, highTile))
        {
            return false;
        }

        var edge = Edge(lowTile, highTile);
        if (present)
        {
            if (SurfaceLevel(highTile) != SurfaceLevel(lowTile) + 1 || _locks.ContainsKey(edge))
            {
                return false;
            }

            _locks.Add(edge, new Passage());
            CountEnd(lowTile, 1);
            CountEnd(highTile, 1);
        }
        else
        {
            if (IsLockBusy(lowTile, highTile) || !_locks.Remove(edge))
            {
                return false;
            }

            CountEnd(lowTile, -1);
            CountEnd(highTile, -1);
        }

        _router.Invalidate(highTile);
        Changed(lowTile);
        return true;
    }

    /// <summary>Writes a navigable tile sequence including both endpoints, or clears the output on failure.</summary>
    public bool TryFindRoute(int from, int to, List<int> steps) => _router.Find(from, to, steps);

    /// <summary>Creates a separate route cache and search workspace for a client overlay. Refreshes after waterway edits.</summary>
    public Func<int, int, List<int>, bool> CreateRouteQuery()
    {
        var query = new WaterRouter(this, _map, useCache: true);
        var revision = Version;
        return (from, to, steps) =>
        {
            if (revision != Version)
            {
                query.Reset();
                revision = Version;
            }

            return query.Find(from, to, steps);
        };
    }
    /// <summary>True when the lock has an occupant or a ship waiting for entry.</summary>
    public bool IsLockBusy(int from, int to) => _locks.TryGetValue(Edge(from, to), out var passage)
        && (passage.Owner >= 0 || passage.Queue.Count > 0);

    /// <summary>
    /// Polls a lock before moving across its edge. Requests become eligible the following tick, after every
    /// same-tick arrival is known. The ship may cross when this returns true. Ordinary edges have no wait.
    /// </summary>
    public bool TryPassLock(int from, int to, int shipId, long tick, int durationTicks) =>
        TryPassLock(from, to, shipId, tick, durationTicks, out _);

    internal bool TryPassLock(int from, int to, int shipId, long tick, int durationTicks, out int elapsed)
    {
        elapsed = 0;
        if (!_locks.TryGetValue(Edge(from, to), out var passage))
        {
            return true;
        }

        ArgumentOutOfRangeException.ThrowIfNegative(shipId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);
        if (passage.Owner == shipId)
        {
            if (tick < passage.Finish)
            {
                elapsed = durationTicks - (int)(passage.Finish - tick);
                return false;
            }

            passage.Owner = -1;
            passage.Finish = 0;
            passage.LastRelease = tick;
            elapsed = durationTicks;
            return true;
        }

        var queue = passage.Queue;
        var insertion = queue.Count;
        for (var i = 0; i < queue.Count; i++)
        {
            var earlier = queue[i];
            if (earlier.Id == shipId)
            {
                if (i == 0 && passage.Owner < 0 && earlier.Arrival < tick && passage.LastRelease < tick)
                {
                    queue.RemoveAt(0);
                    passage.Owner = shipId;
                    passage.Finish = tick + durationTicks;
                }

                return false;
            }

            if (earlier.Arrival == tick && earlier.Id > shipId && insertion == queue.Count)
            {
                insertion = i;
            }
        }

        queue.Insert(insertion, new WaitingShip(tick, shipId));
        return false;
    }

    /// <summary>Releases reservations and queued requests when a ship is removed or reassigned.</summary>
    public void CancelPassage(int shipId)
    {
        for (var p = 0; p < _locks.Count; p++)
        {
            var passage = _locks.Values[p];
            if (passage.Owner == shipId)
            {
                passage.Owner = -1;
                passage.Finish = 0;
            }

            for (var i = passage.Queue.Count - 1; i >= 0; i--)
            {
                if (passage.Queue[i].Id == shipId)
                {
                    passage.Queue.RemoveAt(i);
                }
            }
        }
    }

    private bool InBounds(int tile) => (uint)tile < (uint)_map.Heights.Length;

    private bool Adjacent(int from, int to) => Math.Abs(from / _map.Width - to / _map.Width)
        + Math.Abs(from % _map.Width - to % _map.Width) == 1;

    private static long Edge(int from, int to) => ((long)Math.Min(from, to) << 32) | (uint)Math.Max(from, to);

    private void Changed(int tile)
    {
        Version++;
        _router.Invalidate(tile);
    }

    private void CountEnd(int tile, int delta)
    {
        var count = _lockEnds.GetValueOrDefault(tile) + delta;
        if (count == 0)
        {
            _lockEnds.Remove(tile);
        }
        else
        {
            _lockEnds[tile] = count;
        }
    }
}
