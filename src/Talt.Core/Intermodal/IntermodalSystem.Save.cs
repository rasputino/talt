using System.Runtime.InteropServices;
using Talt.Core.Determinism;
using Talt.Core.Saves;
using Talt.Core.Vehicles;

namespace Talt.Core.Intermodal;

public sealed partial class IntermodalSystem
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(_nextId);
        writer.WriteInt(Version);
        writer.WriteInt(_vehicles.Count);
        foreach (var v in _vehicles)
        {
            writer.WriteInt(v.Id);
            writer.WriteInt(v.Owner);
            writer.WriteInt(v.Model);
            writer.WriteInt(v.Cargo);
            writer.WriteLong(v.PurchasePrice);
            writer.WriteLong(v.ProfitThisYear);
            writer.WriteLong(v.ProfitLastYear);
            writer.WriteInt(v.RunningHandle);
            writer.WriteLong(v.RequestTick);
            writer.Write(v.Motion);
            writer.WriteList(v.Route);
            v.Hold.WriteState(writer);
            writer.Write(v.Traffic);
            writer.Write(v.TrafficLastYear);
            writer.WriteBool(v.HasLastYear);
            writer.WriteLong(v.LastLoopStart);
        }

        writer.WriteInt(_airports.Count);
        // Index loops: a SortedList enumerator is a heap object, and capture must not allocate (feature 014).
        for (var i = 0; i < _airports.Count; i++)
        {
            writer.WriteInt(_airports.GetKeyAtIndex(i));
            _airports.GetValueAtIndex(i).WriteState(writer);
        }
    }

    /// <summary>Reads <c>IMFL</c>; version 1 (before feature 023) maps old line ids to destination lists.</summary>
    internal void ReadState(SaveReader reader, int version)
    {
        _nextId = reader.ReadInt(1, int.MaxValue);
        if (EverUsed) _game.Router!.AddSource(this);
        Version = reader.ReadInt();
        var count = reader.ReadInt(0, 100_000);
        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadInt(i == 0 ? 1 : _vehicles[^1].Id + 1, _nextId - 1);
            var owner = reader.ReadInt();
            var model = reader.Content.Map(ContentTable.IntermodalModel, reader.ReadInt());
            if ((uint)model >= (uint)Rules.Models.Count) throw reader.Fail("missing ship or aircraft model");
            var cargo = reader.Content.Map(ContentTable.Cargo, reader.ReadInt());
            var v = Add(id, owner, model, cargo, reader.ReadLong());
            v.ProfitThisYear = reader.ReadLong();
            v.ProfitLastYear = reader.ReadLong();
            v.RunningHandle = reader.ReadInt();
            v.RequestTick = reader.ReadLong();
            v.Motion = reader.Read<IntermodalMotion>();
            reader.ReadListInto(v.Route);
            v.Hold.ReadState(reader);
            if (version >= 2)
            {
                v.Traffic = reader.Read<VehicleTraffic>();
                v.TrafficLastYear = reader.Read<VehicleTraffic>();
                v.HasLastYear = reader.ReadBool();
                v.LastLoopStart = reader.ReadLong();
            }
            else
            {
                v.Motion.List = Lists.AcquireLegacy(v.Motion.List, owner, ModeOf(v));
            }

            if (_game.Construction!.FindCompany(owner) is null)
                throw reader.Fail("ship or aircraft owned by a missing company");
            if (v.ListId >= 0 && (!Lists.Exists(v.ListId) || Lists.OwnerOf(v.ListId) != owner || Lists.ModeOf(v.ListId) != ModeOf(v)))
                throw reader.Fail("ship or aircraft on a missing or foreign destination list");
            if (!Enum.IsDefined(v.Phase) || !Terminals.TryGetStation(v.StationId, out var home) ||
                Rules.Models[model].IsAircraft != (home.Runways > 0) ||
                (v.TargetStationId >= 0 && !Terminals.TryGetStation(v.TargetStationId, out _)) ||
                (uint)v.Motion.Tile >= (uint)(Map.Width * Map.Depth) || v.Motion.RoutePos < 0 || v.Motion.RoutePos > v.Route.Count ||
                (uint)v.Cargo >= (uint)_game.Content.CargoCount)
                throw reader.Fail("invalid ship or aircraft state");
            foreach (var tile in v.Route)
            {
                if ((uint)tile >= (uint)(Map.Width * Map.Depth)) throw reader.Fail("invalid ship route tile");
            }
        }

        var airports = reader.ReadInt(0, Map.Width * Map.Depth);
        for (var i = 0; i < airports; i++)
        {
            var station = reader.ReadInt();
            if (_airports.ContainsKey(station) || !Terminals.TryGetStation(station, out var f) || f.Runways == 0)
                throw reader.Fail("invalid airport in reservation state");
            var airport = EnsureAirport(f);
            airport.ReadState(reader);
            airport.ValidateOwnership(station, this, reader);
        }

        foreach (var v in _vehicles)
        {
            if (Rules.Models[v.Model].IsAircraft)
            {
                if (!_airports.ContainsKey(v.StationId) || v.TargetStationId >= 0 && !_airports.ContainsKey(v.TargetStationId))
                    throw reader.Fail("missing airport for an aircraft");
                var occupiedRunway = v.Phase is IntermodalPhase.Landing or IntermodalPhase.TakingOff;
                var runwayAirport = v.Phase == IntermodalPhase.Landing ? v.TargetStationId : v.StationId;
                if (occupiedRunway && (runwayAirport < 0 || !_airports[runwayAirport].OwnsRunway(v.Id, v.Runway)) ||
                    !occupiedRunway && v.Runway != -1)
                    throw reader.Fail("aircraft and runway reservation disagree");
                if (v.GateStation >= 0 && !_airports[v.GateStation].OwnsGate(v.Id, v.Gate) || v.GateStation < 0 && v.Gate != -1)
                    throw reader.Fail("aircraft and gate reservation disagree");
            }

            if (v.Phase is IntermodalPhase.WaitingForDeparture or IntermodalPhase.WaitingForLanding)
            {
                var landing = v.Phase == IntermodalPhase.WaitingForLanding;
                if (!_airports.TryGetValue(landing ? v.TargetStationId : v.StationId, out var airport)) throw reader.Fail("missing airport queue");
                airport.Request(v.Id, v.RequestTick, landing);
            }
        }

        if (version < 2)
        {
            // The old per-line dispatch clocks: spacing is automatic now (feature 023).
            var clocks = reader.ReadInt(0, int.MaxValue);
            for (var i = 0; i < clocks; i++)
            {
                reader.ReadInt();
                reader.ReadBool();
                reader.ReadLong();
            }
        }
    }

    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        if (!EverUsed) return;
        hasher.Append(_nextId);
        hasher.Append(Version);
        hasher.Append(Count);
        foreach (var v in _vehicles)
        {
            hasher.Append(v.Id);
            hasher.Append(v.Owner);
            hasher.Append(Rules.Models[v.Model].Id);
            hasher.Append(v.Cargo);
            hasher.Append(v.PurchasePrice);
            hasher.Append(v.ProfitThisYear);
            hasher.Append(v.ProfitLastYear);
            hasher.Append(v.RunningHandle);
            hasher.Append(v.RequestTick);
            hasher.Append<IntermodalMotion>(MemoryMarshal.CreateReadOnlySpan(ref v.Motion, 1));
            hasher.Append<int>(CollectionsMarshal.AsSpan(v.Route));
            v.Hold.AppendTo(hasher);
            v.Traffic.AppendTo(hasher);
            v.TrafficLastYear.AppendTo(hasher);
            hasher.Append(v.HasLastYear ? 1 : 0);
            hasher.Append(v.LastLoopStart);
        }

        hasher.Append(_airports.Count);
        for (var i = 0; i < _airports.Count; i++)
        {
            hasher.Append(_airports.GetKeyAtIndex(i));
            _airports.GetValueAtIndex(i).AppendTo(hasher);
        }
    }
}
