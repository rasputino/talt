using Talt.Core.Saves;

namespace Talt.Core.Vehicles;

public sealed partial class DestinationListRegistry
{
    // Lines of a save from before feature 023, by old line id: read with the RVEH section and dropped once every vehicle
    // section has mapped its vehicles (contracts/save-sections.md).
    private Dictionary<int, (int Owner, Destination[] Rows)>? _legacy;

    /// <summary>Written at the end of <c>RVEH</c> version 3 (contracts/save-sections.md).</summary>
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteBool(EverUsed);
        writer.WriteInt(Version);
        writer.WriteInt(_live.Count);
        foreach (var id in _live)
        {
            var list = _byId[id]!;
            writer.WriteInt(list.Id);
            writer.WriteInt(list.Owner);
            writer.WriteByte((byte)list.Mode);
            writer.WriteInt(list.Number);
            writer.WriteInt(list.RefCount);
            writer.WriteInt(list.InService);
            writer.WriteLong(list.LastDeparture);
            writer.WriteLong(list.RoundTripTicks);
            writer.WriteInt(list.Rows.Length);
            foreach (var row in list.Rows)
            {
                writer.WriteInt(row.StationId);
                writer.WriteByte((byte)row.Rule);
            }
        }
    }

    internal void ReadState(SaveReader reader)
    {
        Clear();
        EverUsed = reader.ReadBool();
        Version = reader.ReadInt();
        var count = reader.ReadCount(40);
        Span<Destination> rows = stackalloc Destination[MaxDestinations];
        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadInt(0, int.MaxValue - 1);
            var owner = reader.ReadInt();
            var mode = (ServiceMode)reader.ReadByte();
            if (mode > ServiceMode.Aircraft)
            {
                throw reader.Fail("unknown service mode");
            }

            var number = reader.ReadInt(1, int.MaxValue);
            var refCount = reader.ReadInt(1, int.MaxValue);
            var inService = reader.ReadInt(0, int.MaxValue);
            var lastDeparture = reader.ReadLong();
            var roundTrip = reader.ReadLong();
            var length = reader.ReadInt(1, MaxDestinations);
            for (var r = 0; r < length; r++)
            {
                var station = reader.ReadInt();
                var rule = (StopRule)reader.ReadByte();
                if (rule > StopRule.NoLoading)
                {
                    throw reader.Fail("unknown stop rule");
                }

                rows[r] = new Destination(station, rule);
            }

            if (DestinationSequence.Normalize(rows[..length].ToArray(), length) != length)
            {
                throw reader.Fail("destination list is not normalized");
            }

            if (_live.Count > 0 && id <= _live[^1])
            {
                throw reader.Fail("destination list ids are not ascending");
            }

            while (_byId.Count < id)
            {
                _byId.Add(null);
            }

            var hash = Hash(owner, mode, rows[..length]);
            var list = new DestinationList(id, owner, mode, rows[..length].ToArray(), hash)
            {
                Number = number, RefCount = refCount, InService = inService, LastDeparture = lastDeparture, RoundTripTicks = roundTrip,
            };
            _byId.Add(list);
            _live.Add(id);
            if (_firstByHash.TryGetValue(hash, out var first))
            {
                list.NextSameHash = first;
            }

            _firstByHash[hash] = id;
            if (_numbersByOwner.TryGetValue(owner, out var used) && used.Count > number && used[number])
            {
                throw reader.Fail("duplicate route number");
            }

            MarkNumber(owner, number);
        }
    }

    /// <summary>
    /// Reads the line table of <c>RVEH</c> version 2 (the pre-023 <c>LineRegistry</c> layout) into the legacy table;
    /// vehicles then call <see cref="AcquireLegacy"/>.
    /// </summary>
    internal void ReadLegacyLines(SaveReader reader)
    {
        Clear();
        _legacy = [];
        reader.ReadInt(); // Next line id.
        reader.ReadInt(); // Version.
        var count = reader.ReadCount(20);
        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadInt();
            var owner = reader.ReadInt();
            reader.ReadInt(); // Number.
            reader.ReadInt(); // Colour.
            reader.ReadString(); // Name.
            var stops = reader.ReadCount(8);
            var rows = new Destination[stops];
            for (var s = 0; s < stops; s++)
            {
                var station = reader.ReadInt();
                var rule = (StopRule)reader.ReadByte();
                reader.ReadByte(); // Padding.
                reader.ReadByte(); // Padding.
                reader.ReadByte(); // Padding.
                rows[s] = new Destination(station, rule > StopRule.NoLoading ? StopRule.LoadIfAvailable : rule);
            }

            var kept = DestinationSequence.Normalize(rows, Math.Min(stops, MaxDestinations));
            if (!_legacy.TryAdd(id, (owner, rows[..kept])))
            {
                throw reader.Fail("duplicate line id");
            }
        }

        var ids = reader.ReadCount(4); // Keys of the old id lookup.
        for (var i = 0; i < ids; i++)
        {
            reader.ReadInt();
        }
    }

    /// <summary>Reads and drops the line statistics block of <c>LSTA</c> version 1 (contracts/save-sections.md).</summary>
    internal static void SkipLegacyStatistics(SaveReader reader)
    {
        var count = reader.ReadCount(4);
        for (var i = 0; i < count; i++)
        {
            reader.ReadInt(); // Line id.
            reader.Read<LegacyYear>(); // This year.
            reader.Read<LegacyYear>(); // Last year.
            reader.ReadBool(); // Has last year.
            reader.ReadInt(); // Interval days.
            reader.ReadLong(); // Last road departure.
            reader.ReadLong(); // Last rail departure.
        }
    }

    /// <summary>
    /// The list id for a vehicle of <paramref name="mode"/> that was on old line <paramref name="lineId"/> (−1 when the
    /// line is unknown, belongs to another company or has no stops); takes a reference for the vehicle.
    /// </summary>
    internal int AcquireLegacy(int lineId, int owner, ServiceMode mode)
    {
        if (_legacy is null || lineId < 0 || !_legacy.TryGetValue(lineId, out var line) || line.Owner != owner || line.Rows.Length == 0)
        {
            return -1;
        }

        return Acquire(owner, mode, line.Rows);
    }

    /// <summary>Whether a pre-023 line table is being migrated.</summary>
    internal bool MigratingLegacy => _legacy is not null;

    /// <summary>Ends a migration: the old line table is dropped.</summary>
    internal void EndLegacy() => _legacy = null;

    /// <summary>
    /// After load: checks reference counts against the vehicles' list ids (<paramref name="holders"/>[id] = vehicles
    /// holding it). A stored registry must match exactly; a migrated one was built from the vehicles and so matches too.
    /// </summary>
    internal string? Verify(ReadOnlySpan<int> holders)
    {
        foreach (var id in _live)
        {
            var count = id < holders.Length ? holders[id] : 0;
            if (_byId[id]!.RefCount != count)
            {
                return $"destination list {id} is held by {count} vehicles but counts {_byId[id]!.RefCount}";
            }
        }

        for (var id = 0; id < holders.Length; id++)
        {
            if (holders[id] > 0 && !Exists(id))
            {
                return $"vehicles hold the unknown destination list {id}";
            }
        }

        return null;
    }

    private void Clear()
    {
        _byId.Clear();
        _live.Clear();
        _firstByHash.Clear();
        _numbersByOwner.Clear();
        _legacy = null;
    }

    // Layout of the old per-line year statistics (profit, passengers, freight, occupied and capacity distance).
    private readonly record struct LegacyYear(long Profit, long Passengers, long Freight, long OccupiedDistance, long CapacityDistance);
}
