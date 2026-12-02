using Talt.Core.Network;
using Talt.Core.Saves;
using Talt.Core.Stations;

namespace Talt.Core.Vehicles;

public sealed partial class RoadVehicleSystem
{
    /// <summary>
    /// The <c>RVEH</c> section (feature 014, research R1): every vehicle array (hot, next and cold state, holds, routes),
    /// lanes, link tables, junction holders and requests, the budgeted route cache, version stamps, depot regions and
    /// road components, carries and counters, then the depots, per-vehicle statistics and the destination lists (feature 023). The notice feed is interface state and starts
    /// empty; the router's search arrays are scratch.
    /// </summary>
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteULong(_seed);
        writer.WriteInt(Count);
        writer.WriteInt(Version);
        writer.WriteLong(RouteSearches);
        writer.WriteInt(_nextId);
        writer.WriteLong(_tick);
        writer.WriteLong(_deliveries);
        writer.WriteLong(_distance);

        writer.WriteArray(_hot);
        writer.WriteArray(_next);
        writer.WriteArray(_cache);
        writer.WriteArray(_geometry);
        writer.WriteArray(_unpostedDistance);
        writer.WriteArray(_id);
        writer.WriteArray(_owner);
        writer.WriteArray(_model);
        writer.WriteArray(_cargo);
        writer.WriteArray(_homeDepot);
        writer.WriteArray(_list);
        writer.WriteArray(_stopIndex);
        writer.WriteArray(_targetKind);
        writer.WriteArray(_targetId);
        writer.WriteArray(_targetForm);
        writer.WriteArray(_orders);
        writer.WriteInt(_hold.Length);
        foreach (var hold in _hold)
        {
            CargoHold.WriteOptional(writer, hold);
        }

        writer.WriteArray(_loadTimer);
        writer.WriteArray(_loadedThisStep);
        writer.WriteInt(_route.Length);
        foreach (var route in _route)
        {
            writer.WriteArray(route);
        }

        writer.WriteArray(_tailFrom);
        writer.WriteArray(_tailDir);
        writer.WriteArray(_ageDays);
        writer.WriteArray(_reliability);
        writer.WriteArray(_daysSinceService);
        writer.WriteArray(_serviceInterval);
        writer.WriteArray(_depotInside);
        writer.WriteArray(_runningHandle);
        writer.WriteArray(_profitThisYear);
        writer.WriteArray(_profitLastYear);
        writer.WriteArray(_runningCarry);
        writer.WriteArray(_purchaseDay);
        writer.WriteDictionary(_slotById);

        // Drive step and lanes.
        writer.WriteArray(_active);
        writer.WriteInt(_activeCount);
        writer.WriteInt(_noticeTicks);
        writer.WriteArray(_stopTable);
        _laneIndex.WriteState(writer);
        writer.WriteArray(_laneKey);
        writer.WriteArray(_laneHead);
        writer.WriteArray(_laneTail);
        writer.WriteInt(_laneCount);
        writer.WriteArray(_laneOf);
        writer.WriteArray(_ahead);
        writer.WriteArray(_behind);

        // Events: junctions, routes, depots, components.
        writer.WriteDictionary(_holders);
        WriteRequests(writer, _requests);
        writer.WriteDictionary(_routeCache, static (w, cached) =>
        {
            w.WriteArray(cached.Steps);
            w.WriteLong(cached.Length);
            w.WriteInt(cached.Version);
            w.WriteBool(cached.Found);
        });
        writer.WriteList(_nearDepots);
        writer.WriteInt(_searchBudget);
        writer.WriteInt(_staleBudget);
        writer.WriteInt(_stationsVersion);
        writer.WriteInt(_depotsVersion);
        writer.WriteArray(_depotRegionStart);
        writer.WriteArray(_depotRegionSlots);
        writer.WriteInt(_depotRegionsX);
        writer.WriteInt(_depotRegionsZ);
        writer.WriteInt(_depotIndexVersion);
        writer.WriteArray(_component);
        writer.WriteInt(_componentVersion);
        writer.WriteSet(_occupied);
        writer.WriteLong(_occupiedTick);

        // Links (feature 013) and daily carries.
        writer.WriteArray(_lineUnits);
        writer.WriteArray(_lineMinKmh);
        writer.WriteInt(_linkChanges);
        writer.WriteArray(_depotCarry);

        // Feature 023 (RVEH version 3): per-vehicle traffic statistics and spacing, then the destination lists.
        writer.WriteArray(_traffic);
        writer.WriteArray(_trafficLastYear);
        writer.WriteArray(_hasLastYear);
        writer.WriteArray(_lastLoopStart);

        Depots.WriteState(writer);
        Lists.WriteState(writer);
    }

    internal void ReadState(SaveReader reader, int version)
    {
        if (reader.ReadULong() != _seed)
        {
            throw reader.Fail("road vehicle seed differs (the game was not constructed like the saved one)");
        }

        Count = reader.ReadInt();
        Version = reader.ReadInt();
        RouteSearches = reader.ReadLong();
        _nextId = reader.ReadInt();
        _tick = reader.ReadLong();
        _deliveries = reader.ReadLong();
        _distance = reader.ReadLong();

        _hot = reader.ReadRequiredArray<RoadVehicleState>();
        _next = reader.ReadRequiredArray<RoadVehicleState>();
        if (version >= 2)
        {
            _cache = reader.ReadRequiredArray<LaneCache>();
            _geometry = reader.ReadRequiredArray<LaneGeometry>();
            _unpostedDistance = reader.ReadRequiredArray<long>();
        }
        else
        {
            // v1 cached ten integers per lane lookup. Rebuild from the network after restoring lane IDs.
            var slots = reader.ReadInt(0, _hot.Length);
            _cache = new LaneCache[slots];
            for (var slot = 0; slot < slots; slot++)
            {
                for (var field = 0; field < 10; field++)
                {
                    reader.ReadInt();
                }
            }
            _unpostedDistance = new long[_hot.Length];
        }
        _id = reader.ReadRequiredArray<int>();
        _owner = reader.ReadRequiredArray<int>();
        _model = reader.ReadRequiredArray<int>();
        _cargo = reader.ReadRequiredArray<int>();
        _homeDepot = reader.ReadRequiredArray<int>();
        _list = reader.ReadRequiredArray<int>();
        _stopIndex = reader.ReadRequiredArray<int>();
        _targetKind = reader.ReadRequiredArray<VehicleTargetKind>();
        _targetId = reader.ReadRequiredArray<int>();
        _targetForm = reader.ReadRequiredArray<TargetForm>();
        _orders = reader.ReadRequiredArray<VehicleOrders>();
        _hold = new CargoHold[reader.ReadCount(1)];
        for (var i = 0; i < _hold.Length; i++)
        {
            _hold[i] = CargoHold.ReadOptional(reader)!;
        }

        _loadTimer = reader.ReadRequiredArray<int>();
        _loadedThisStep = reader.ReadRequiredArray<int>();
        _route = new RouteStep[reader.ReadCount(4)][];
        for (var i = 0; i < _route.Length; i++)
        {
            _route[i] = reader.ReadArray<RouteStep>()!;
        }

        _tailFrom = reader.ReadRequiredArray<int>();
        _tailDir = reader.ReadRequiredArray<int>();
        _ageDays = reader.ReadRequiredArray<int>();
        _reliability = reader.ReadRequiredArray<int>();
        _daysSinceService = reader.ReadRequiredArray<int>();
        _serviceInterval = reader.ReadRequiredArray<int>();
        _depotInside = reader.ReadRequiredArray<int>();
        _runningHandle = reader.ReadRequiredArray<int>();
        _profitThisYear = reader.ReadRequiredArray<long>();
        _profitLastYear = reader.ReadRequiredArray<long>();
        _runningCarry = reader.ReadRequiredArray<long>();
        _purchaseDay = reader.ReadRequiredArray<int>();
        reader.ReadDictionaryInto(_slotById);
        var capacity = _id.Length;
        if (Count < 0 || Count > capacity || _hot.Length != capacity || _hold.Length != capacity || _route.Length != capacity || _model.Length != capacity)
        {
            throw reader.Fail("road vehicle arrays are inconsistent");
        }

        reader.Content.MapInPlace(ContentTable.Cargo, _cargo.AsSpan(0, Count));
        reader.Content.MapInPlace(ContentTable.RoadVehicleModel, _model.AsSpan(0, Count));

        _active = reader.ReadRequiredArray<int>();
        _leftAcrossLaneEnd = new bool[_active.Length];
        _activeCount = reader.ReadInt(0, _active.Length);
        _noticeTicks = reader.ReadInt();
        _stopTable = reader.ReadRequiredArray<long>();
        _laneIndex.ReadState(reader);
        _laneKey = reader.ReadRequiredArray<int>();
        _laneHead = reader.ReadRequiredArray<int>();
        _laneTail = reader.ReadRequiredArray<int>();
        _laneCount = reader.ReadInt(0, _laneKey.Length);
        _laneOf = reader.ReadRequiredArray<int>();
        _ahead = reader.ReadRequiredArray<int>();
        _behind = reader.ReadRequiredArray<int>();

        if (version == 1)
        {
            _geometry = new LaneGeometry[_laneKey.Length];
            for (var slot = 0; slot < Count; slot++)
            {
                if (_hot[slot].Lane >= 0)
                {
                    CacheLane(slot, _hot[slot].Lane);
                    _cache[slot].Index = _laneOf[slot];
                }
            }
        }

        if (_cache.Length != capacity || _unpostedDistance.Length != capacity || _geometry.Length != _laneKey.Length)
        {
            throw reader.Fail("road geometry or vehicle capacity differs");
        }

        for (var lane = 0; lane < _laneCount; lane++)
        {
            var key = _laneKey[lane];
            var end = version >= 2 ? _geometry[lane].To : _roads.Follow(key >> 3, key & 7);
            Traffic?.RegisterRoadLane(lane, key >> 3, end);
        }

        reader.ReadDictionaryInto(_holders);
        ReadRequests(reader, _requests, _hot.Length);
        var cached = reader.ReadCount(8);
        _routeCache.Clear();
        for (var i = 0; i < cached; i++)
        {
            var key = reader.ReadLong();
            var steps = reader.ReadRequiredArray<RouteStep>();
            var length = reader.ReadLong();
            var routeVersion = reader.ReadInt();
            var found = reader.ReadBool();
            _routeCache.Add(key, new CachedRoute(steps, length, routeVersion, found));
        }

        reader.ReadListInto(_nearDepots);
        _searchBudget = reader.ReadInt();
        _staleBudget = reader.ReadInt();
        _stationsVersion = reader.ReadInt();
        _depotsVersion = reader.ReadInt();
        _depotRegionStart = reader.ReadRequiredArray<int>();
        _depotRegionSlots = reader.ReadRequiredArray<int>();
        _depotRegionsX = reader.ReadInt();
        _depotRegionsZ = reader.ReadInt();
        _depotIndexVersion = reader.ReadInt();
        _component = reader.ReadRequiredArray<int>();
        _componentVersion = reader.ReadInt();
        reader.ReadSetInto(_occupied);
        _occupiedTick = reader.ReadLong();

        _lineUnits = reader.Content.Rows(ContentTable.Cargo, reader.ReadRequiredArray<int>());
        _lineMinKmh = reader.Content.Rows(ContentTable.Cargo, reader.ReadRequiredArray<int>());
        _linkChanges = reader.ReadInt();
        _depotCarry = reader.ReadRequiredArray<long>();

        if (version >= 3)
        {
            _traffic = reader.ReadRequiredArray<VehicleTraffic>();
            _trafficLastYear = reader.ReadRequiredArray<VehicleTraffic>();
            _hasLastYear = reader.ReadRequiredArray<bool>();
            _lastLoopStart = reader.ReadRequiredArray<long>();
            if (_traffic.Length != capacity || _trafficLastYear.Length != capacity || _hasLastYear.Length != capacity || _lastLoopStart.Length != capacity)
            {
                throw reader.Fail("road vehicle statistics arrays are inconsistent");
            }
        }
        else
        {
            // Before feature 023 statistics belonged to lines: traffic figures start at zero (spec FR-016).
            _traffic = new VehicleTraffic[capacity];
            _trafficLastYear = new VehicleTraffic[capacity];
            _hasLastYear = new bool[capacity];
            _lastLoopStart = new long[capacity];
            Array.Fill(_lastLoopStart, -1);
        }

        Depots.ReadState(reader);
        if (version >= 3)
        {
            Lists.ReadState(reader);
        }
        else
        {
            // Each vehicle gets a copy of its former line's stops (spec FR-020, contracts/save-sections.md).
            Lists.ReadLegacyLines(reader);
            for (var slot = 0; slot < Count; slot++)
            {
                _list[slot] = Lists.AcquireLegacy(_list[slot], _owner[slot], ServiceMode.Road);
            }

            for (var slot = Count; slot < capacity; slot++)
            {
                _list[slot] = -1;
            }
        }
    }

    // (long Key, int Slot) has four padding bytes, so the entries are written explicitly and in enumeration order:
    // the simulation enumerates this dictionary when it grants junctions.
    private static void WriteRequests(SaveWriter writer, Dictionary<int, (long Key, int Slot)> requests)
    {
        writer.WriteInt(requests.Count);
        foreach (var (tile, request) in requests)
        {
            writer.WriteInt(tile);
            writer.WriteLong(request.Key);
            writer.WriteInt(request.Slot);
            writer.WriteInt(0); // Padding.
        }
    }

    private static void ReadRequests(SaveReader reader, Dictionary<int, (long Key, int Slot)> requests, int slotCapacity)
    {
        var count = reader.ReadCount(20); // Tile key plus the former 16-byte tuple.
        requests.Clear();
        requests.EnsureCapacity(count);
        for (var i = 0; i < count; i++)
        {
            var tile = reader.ReadInt();
            var key = reader.ReadLong();
            var slot = reader.ReadInt();
            reader.ReadInt(); // Padding.
            // These are last tick's slots. A paused sale can move a vehicle before RunEvents rebuilds the requests.
            if ((uint)slot >= (uint)slotCapacity)
            {
                throw reader.Fail("junction request slot exceeds the fleet buffer");
            }

            if (!requests.TryAdd(tile, (key, slot)))
            {
                throw reader.Fail("duplicate junction request");
            }
        }
    }
}

public sealed partial class DepotRegistry
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(Count);
        writer.WriteInt(Version);
        writer.WriteInt(_nextId);
        writer.WriteArray(_id);
        writer.WriteArray(_owner);
        writer.WriteArray(_tile);
        writer.WriteArray(_direction);
        writer.WriteDictionary(_slotById);
        writer.WriteDictionary(_idByTile);
    }

    internal void ReadState(SaveReader reader)
    {
        var count = reader.ReadInt();
        Version = reader.ReadInt();
        _nextId = reader.ReadInt();
        _id = reader.ReadRequiredArray<int>();
        _owner = reader.ReadRequiredArray<int>();
        _tile = reader.ReadRequiredArray<int>();
        _direction = reader.ReadRequiredArray<byte>();
        if (count < 0 || count > _id.Length || _owner.Length != _id.Length || _tile.Length != _id.Length || _direction.Length != _id.Length)
        {
            throw reader.Fail("depot arrays are inconsistent");
        }

        Count = count;
        reader.ReadDictionaryInto(_slotById);
        reader.ReadDictionaryInto(_idByTile);
    }
}

internal sealed partial class LaneIndexMap
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteArray(_keys);
        writer.WriteArray(_values);
        writer.WriteInt(_shift);
        writer.WriteInt(Count);
    }

    internal void ReadState(SaveReader reader)
    {
        _keys = reader.ReadRequiredArray<int>();
        _values = reader.ReadRequiredArray<int>();
        _shift = reader.ReadInt();
        Count = reader.ReadInt();
        if (_keys.Length != _values.Length || _keys.Length == 0 || (_keys.Length & (_keys.Length - 1)) != 0)
        {
            throw reader.Fail("lane map is inconsistent");
        }
    }
}
