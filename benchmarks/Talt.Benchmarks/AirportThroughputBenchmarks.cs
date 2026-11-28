using BenchmarkDotNet.Attributes;
using Talt.Core.Intermodal;
using Talt.Core.Simulation;

namespace Talt.Benchmarks;

/// <summary>One hundred days under sustained demand with runway occupation, taxi, gate service and departure.</summary>
[MemoryDiagnoser]
public class AirportThroughputBenchmarks
{
    private const int Days = 100;
    private readonly IntermodalRules _rules = IntermodalRules.Default;
    private AirportOperations _airport = null!;
    private RunwayGrant[] _operations = [];
    private int[] _remaining = [];
    private int[] _atGate = [];
    private int[] _turnaround = [];
    private int _nextId;
    private long _tick;
    private int _lastArrivals;
    private int _lastDepartures;

    [Params(1, 2)]
    public int Runways { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var gates = Runways == 1 ? 1 : 4;
        _airport = new AirportOperations(Runways, gates);
        _operations = new RunwayGrant[Runways];
        _remaining = new int[Runways];
        _atGate = new int[gates];
        _turnaround = new int[gates];
        for (var i = 0; i < gates; i++)
        {
            _atGate[i] = ++_nextId;
            _airport.TryOccupyGate(_nextId);
            _airport.Request(_nextId, 0, false);
        }

        for (var i = 0; i < 32; i++) _airport.Request(++_nextId, 0, true);
    }

    [Benchmark]
    public int SaturatedOperations()
    {
        var arrivals = 0;
        var departures = 0;
        for (var i = 0; i < Days * GameClock.TicksPerDay; i++)
        {
            _tick++;
            for (var gate = 0; gate < _turnaround.Length; gate++)
            {
                if (_turnaround[gate] > 0 && --_turnaround[gate] == 0)
                    _airport.Request(_atGate[gate], _tick, false);
            }

            for (var r = 0; r < Runways; r++)
            {
                if (_remaining[r] > 0)
                {
                    if (--_remaining[r] != 0) continue;
                    var finished = _operations[r];
                    _airport.ReleaseRunway(r, finished.Vehicle);
                    if (finished.Landing)
                    {
                        arrivals++;
                        _atGate[finished.Gate] = finished.Vehicle;
                        _turnaround[finished.Gate] = _rules.ServiceTicks + _rules.TaxiTicks;
                    }
                    else
                    {
                        departures++;
                    }
                }

                if (!_airport.TryGrant(r, out var grant)) continue;
                _operations[r] = grant;
                _remaining[r] = grant.Landing ? _rules.LandingTicks : _rules.TakeoffTicks;
                if (grant.Landing)
                {
                    _airport.Request(++_nextId, _tick, true);
                }
                else
                {
                    var gate = Array.IndexOf(_atGate, grant.Vehicle);
                    _airport.ReleaseGate(gate, grant.Vehicle);
                    _atGate[gate] = 0;
                }
            }
        }

        _lastArrivals = arrivals;
        _lastDepartures = departures;
        return arrivals + departures;
    }

    [GlobalCleanup]
    public void ReportCapacity() => Console.WriteLine(
        $"Completed in {Days} simulated days with {Runways} runway(s): {_lastArrivals} arrivals, {_lastDepartures} departures.");
}
