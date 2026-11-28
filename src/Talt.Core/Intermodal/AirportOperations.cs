using Talt.Core.Determinism;
using Talt.Core.Saves;

namespace Talt.Core.Intermodal;

/// <summary>Current runway occupancy and pending requests for the airport window.</summary>
public readonly record struct AirportTraffic(int OccupiedRunways, int Arrivals, int Departures);

/// <summary>A granted runway operation. An arriving aircraft also reserves a free gate.</summary>
internal readonly record struct RunwayGrant(int Vehicle, bool Landing, int Gate);

/// <summary>Runway and gate ownership at one airport. Requests are reconstructed from aircraft state on load.</summary>
internal sealed class AirportOperations
{
    private readonly int[] _runways;
    private readonly bool[] _landingNext;
    private readonly int[] _gates;
    private readonly PriorityQueue<int, (long Tick, int Id)> _arrivals = new();
    private readonly PriorityQueue<int, (long Tick, int Id)> _departures = new();

    internal AirportOperations(int runways, int gates)
    {
        _runways = new int[runways];
        _landingNext = new bool[runways];
        _gates = new int[gates];
        for (var i = 0; i < runways; i++)
        {
            _landingNext[i] = (i & 1) == 0;
        }
    }

    internal int Runways => _runways.Length;

    internal AirportTraffic Traffic
    {
        get
        {
            var occupied = 0;
            foreach (var owner in _runways)
            {
                if (owner != 0) occupied++;
            }

            return new AirportTraffic(occupied, _arrivals.Count, _departures.Count);
        }
    }

    internal void Request(int vehicle, long tick, bool landing) =>
        (landing ? _arrivals : _departures).Enqueue(vehicle, (tick, vehicle));

    internal void CancelDeparture(int vehicle) => _departures.Remove(vehicle, out _, out _);

    internal int TryOccupyGate(int vehicle)
    {
        var slot = Array.IndexOf(_gates, 0);
        if (slot >= 0)
        {
            _gates[slot] = vehicle;
        }

        return slot;
    }

    internal bool TryGrant(int runway, out RunwayGrant grant)
    {
        grant = default;
        if (_runways[runway] != 0 || (_arrivals.Count == 0 && _departures.Count == 0))
        {
            return false;
        }

        var gate = _arrivals.Count > 0 ? Array.IndexOf(_gates, 0) : -1;
        var landing = gate >= 0 && (_landingNext[runway] || _departures.Count == 0);
        if (!(landing ? _arrivals : _departures).TryDequeue(out var vehicle, out _))
        {
            return false;
        }

        _runways[runway] = vehicle;
        _landingNext[runway] = !landing;
        if (landing)
        {
            _gates[gate] = vehicle;
        }

        grant = new RunwayGrant(vehicle, landing, landing ? gate : -1);
        return true;
    }

    internal void ReleaseRunway(int slot, int vehicle) => Release(_runways, slot, vehicle);

    internal void ReleaseGate(int slot, int vehicle) => Release(_gates, slot, vehicle);

    internal void WriteState(SaveWriter writer)
    {
        writer.WriteArray<int>(_runways);
        writer.WriteArray<bool>(_landingNext);
        writer.WriteArray<int>(_gates);
    }

    internal void ReadState(SaveReader reader)
    {
        reader.ReadInto<int>(_runways);
        reader.ReadInto<bool>(_landingNext);
        reader.ReadInto<int>(_gates);
    }

    internal void ValidateOwnership(int station, IntermodalSystem fleet, SaveReader reader)
    {
        for (var slot = 0; slot < _runways.Length; slot++)
        {
            if (_runways[slot] == 0) continue;
            var vehicle = fleet.Find(_runways[slot]);
            if (vehicle is null || vehicle.Runway != slot ||
                !(vehicle.Phase == IntermodalPhase.TakingOff && vehicle.StationId == station ||
                  vehicle.Phase == IntermodalPhase.Landing && vehicle.TargetStationId == station))
                throw reader.Fail("runway reserved by an aircraft outside its maneuver");
        }

        for (var slot = 0; slot < _gates.Length; slot++)
        {
            if (_gates[slot] == 0) continue;
            var vehicle = fleet.Find(_gates[slot]);
            if (vehicle is null || vehicle.Gate != slot || vehicle.GateStation != station)
                throw reader.Fail("gate reserved by an aircraft outside its visit");
        }
    }

    internal bool OwnsGate(int id, int index) => (uint)index < (uint)_gates.Length && _gates[index] == id;

    internal bool OwnsRunway(int id, int index) => (uint)index < (uint)_runways.Length && _runways[index] == id;

    internal void AppendTo(StateHasher hasher)
    {
        hasher.Append<int>(_runways);
        hasher.Append<bool>(_landingNext);
        hasher.Append<int>(_gates);
    }

    private static void Release(int[] owners, int slot, int vehicle)
    {
        if ((uint)slot < (uint)owners.Length && owners[slot] == vehicle)
        {
            owners[slot] = 0;
        }
    }
}
