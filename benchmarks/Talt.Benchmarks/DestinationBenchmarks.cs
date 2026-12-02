using BenchmarkDotNet.Attributes;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Benchmarks;

/// <summary>
/// Destination lists (feature 023, T051): interning an edited list (release, hash, compare, acquire), the route totals
/// the routes window refreshes for 20 000 buses, and the spacing check a vehicle makes at its first destination.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 10)]
public class DestinationBenchmarks
{
    private readonly Destination[] _rows = new Destination[8];
    private DestinationListRegistry _registry = null!;
    private GameSimulation _simulation = null!;
    private RouteSummaries _summaries = null!;
    private int _list;
    private int _flip;

    [GlobalSetup]
    public void Setup()
    {
        // 200 distinct lists of 8 rows held by 100 vehicles each, like a large company's routes.
        _registry = new DestinationListRegistry();
        for (var route = 0; route < 200; route++)
        {
            for (var i = 0; i < _rows.Length; i++)
            {
                _rows[i] = new Destination((route * 16) + (i * 2), StopRule.LoadIfAvailable);
            }

            for (var vehicle = 0; vehicle < 100; vehicle++)
            {
                _list = _registry.Acquire(0, ServiceMode.Road, _rows);
            }
        }

        _simulation = RoadVehicleBenchmarks.Create(20_000, warmupTicks: 400);
        _summaries = new RouteSummaries();
    }

    /// <summary>One vehicle's edit: its list is replaced by one with a changed rule, then back (two interns).</summary>
    [Benchmark]
    public int EditIntern()
    {
        _flip ^= 1;
        _rows[3] = _rows[3] with { Rule = _flip == 0 ? StopRule.LoadIfAvailable : StopRule.FullLoad };
        _list = _registry.Replace(_list, 0, ServiceMode.Road, _rows, 3, out _);
        return _list;
    }

    /// <summary>A copy onto a vehicle of the same mode: shares the existing list (acquire of equal content).</summary>
    [Benchmark]
    public int CopyIntern()
    {
        var id = _registry.Acquire(0, ServiceMode.Road, _registry.RowsOf(_list));
        _registry.Release(id);
        return id;
    }

    /// <summary>Route totals for 20 000 buses (the routes window refreshes at most twice a second).</summary>
    [Benchmark]
    public int RouteSummaries20000()
    {
        _summaries.Refresh(_simulation);
        return _summaries.Length;
    }

    /// <summary>The spacing check of a vehicle ready to leave its first destination.</summary>
    [Benchmark]
    public long SpacingWait() => _registry.SpacingWait(_list, 1_000_000);
}
