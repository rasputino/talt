using Talt.Core.Construction;
using Talt.Core.Determinism;
using Talt.Core.Maps;
using Talt.Core.Saves;
using Talt.Core.Water;

namespace Talt.Core.Intermodal;

/// <summary>One built facility. A lock's tile is its low end and its access tile is its high end.</summary>
public readonly record struct TerminalFacility(TerminalKind Kind, int Owner, int StationId, int Tile,
    int AccessTile, int Width, int Depth)
{
    public int Runways => IntermodalRules.Default.Facility(Kind).Runways;
    public int Gates => IntermodalRules.Default.Facility(Kind).Gates;
}

/// <summary>Construction inventory and indexes for station lookup, picking and occupancy checks.</summary>
public sealed class TerminalRegistry : IStateHashable
{
    private readonly MapData _map;
    private readonly List<TerminalFacility> _facilities = [];
    private readonly Dictionary<int, TerminalFacility> _byTile = [];
    private readonly Dictionary<int, TerminalFacility> _byStation = [];

    internal TerminalRegistry(MapData map)
    {
        _map = map;
        Water = new WaterNetwork(map);
        Rules = IntermodalRules.Default;
    }

    internal IntermodalSystem? Fleet { get; set; }
    public int Version { get; private set; }
    public IntermodalRules Rules { get; }
    public WaterNetwork Water { get; }
    public IReadOnlyList<TerminalFacility> Facilities => _facilities;
    public bool TryGetAt(int tile, out TerminalFacility facility) => _byTile.TryGetValue(tile, out facility);
    public bool TryGetStation(int stationId, out TerminalFacility facility) => _byStation.TryGetValue(stationId, out facility);

    internal void Build(ConstructionState state, BuildTerminalCommand command)
    {
        var area = state.Plan.Area;
        var kind = command.Kind;
        var tile = _map.Index(command.X, command.Z);
        if (kind == TerminalKind.Canal)
        {
            foreach (var change in state.Plan.Changes)
            {
                Water.SetCanal(change.Index, true);
                Register(new TerminalFacility(kind, command.CompanyId, -1, change.Index, change.Index, 1, 1));
            }
        }
        else
        {
            var access = tile;
            var station = -1;
            if (kind == TerminalKind.Lock)
            {
                // The planner accepted the drag in either direction; store the low end as the facility tile.
                TerminalPlanner.TryLockEnds(state, command.X, command.Z, command.EndX, command.EndZ, out tile, out access);
                Water.SetLock(tile, access, true);
            }
            else
            {
                if (kind == TerminalKind.Dock)
                    access = TerminalPlanner.DockAccess(state, tile);
                station = state.Stations!.AddTerminal(command.CompanyId, kind, command.X, command.Z, area.Width, area.Depth);
            }

            Register(new TerminalFacility(kind, command.CompanyId, station, tile, access, area.Width, area.Depth));
        }

        Version++;
        state.Undo.Clear();
    }

    internal void Remove(ConstructionState state, int x, int z)
    {
        var facility = _byTile[_map.Index(x, z)];
        if (facility.StationId >= 0)
        {
            Fleet?.OnTerminalRemoved(facility.StationId);
            state.Stations!.RemovePieceAt(x, z);
            _byStation.Remove(facility.StationId);
        }
        else if (facility.Kind == TerminalKind.Lock)
            Water.SetLock(facility.Tile, facility.AccessTile, false);
        else
            Water.SetCanal(facility.Tile, false);

        // Forget this facility's own tiles only: the plan may hold the tiles of other facilities removed by
        // the same action (the clear tool demolishes several at once).
        var start = facility.Kind == TerminalKind.Lock ? Math.Min(facility.Tile, facility.AccessTile) : facility.Tile;
        for (var dz = 0; dz < facility.Depth; dz++)
            for (var dx = 0; dx < facility.Width; dx++)
                _byTile.Remove(start + (dz * _map.Width) + dx);
        _facilities.Remove(facility);
        Version++;
        state.Undo.Clear();
    }

    private void Register(TerminalFacility facility)
    {
        _facilities.Add(facility);
        if (facility.StationId >= 0)
            _byStation.Add(facility.StationId, facility);
        var start = facility.Kind == TerminalKind.Lock ? Math.Min(facility.Tile, facility.AccessTile) : facility.Tile;
        for (var dz = 0; dz < facility.Depth; dz++)
            for (var dx = 0; dx < facility.Width; dx++)
                _byTile.Add(start + dz * _map.Width + dx, facility);
    }

    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        if (Version == 0)
            return;
        hasher.Append(Rules.Fingerprint);
        hasher.Append(Version);
        foreach (var f in _facilities)
        {
            hasher.Append((int)f.Kind);
            hasher.Append(f.Owner);
            hasher.Append(f.StationId);
            hasher.Append(f.Tile);
            hasher.Append(f.AccessTile);
            hasher.Append(f.Width);
            hasher.Append(f.Depth);
        }

        Water.AppendTo(hasher);
    }

    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(Version);
        writer.WriteInt(_facilities.Count);
        foreach (var f in _facilities)
        {
            writer.WriteByte((byte)f.Kind);
            writer.WriteInt(f.Owner);
            writer.WriteInt(f.StationId);
            writer.WriteInt(f.Tile);
            writer.WriteInt(f.AccessTile);
            writer.WriteInt(f.Width);
            writer.WriteInt(f.Depth);
        }

        Water.WriteState(writer);
    }

    internal void ReadState(SaveReader reader)
    {
        Version = reader.ReadInt(0, int.MaxValue);
        var count = reader.ReadCount(25);
        var lastTile = _map.Width * _map.Depth - 1;
        for (var i = 0; i < count; i++)
        {
            var kind = (TerminalKind)reader.ReadByte();
            var f = new TerminalFacility(kind, reader.ReadInt(0, TileOwner.MaxIndex), reader.ReadInt(-1, int.MaxValue),
                reader.ReadInt(0, lastTile), reader.ReadInt(0, lastTile), reader.ReadInt(1, _map.Width), reader.ReadInt(1, _map.Depth));
            var start = kind == TerminalKind.Lock ? Math.Min(f.Tile, f.AccessTile) : f.Tile;
            if (!Enum.IsDefined(kind) || start % _map.Width + f.Width > _map.Width || start / _map.Width + f.Depth > _map.Depth)
                throw reader.Fail("invalid terminal footprint");
            var isStation = kind is TerminalKind.Dock or TerminalKind.SmallAirport or TerminalKind.LargeAirport;
            if ((f.StationId > 0) != isStation || !isStation && f.StationId != -1 ||
                isStation && _byStation.ContainsKey(f.StationId))
                throw reader.Fail("invalid terminal station id");
            var type = Rules.Facility(kind);
            if (kind == TerminalKind.Lock)
            {
                var dx = Math.Abs(f.Tile % _map.Width - f.AccessTile % _map.Width);
                var dz = Math.Abs(f.Tile / _map.Width - f.AccessTile / _map.Width);
                if (dx + dz != 1 || f.Width != dx + 1 || f.Depth != dz + 1)
                    throw reader.Fail("invalid lock endpoints");
            }
            else if (f.Width != type.Width || f.Depth != type.Depth)
                throw reader.Fail("invalid facility dimensions");
            for (var dz = 0; dz < f.Depth; dz++)
            {
                for (var dx = 0; dx < f.Width; dx++)
                {
                    if (_byTile.ContainsKey(start + dz * _map.Width + dx))
                        throw reader.Fail("overlapping terminal footprints");
                }
            }

            Register(f);
        }

        Water.ReadState(reader);
    }
}
