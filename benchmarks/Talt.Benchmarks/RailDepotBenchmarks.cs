using BenchmarkDotNet.Attributes;
using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Rails;

namespace Talt.Benchmarks;

/// <summary>
/// Automatic depot access (playtest review, group D): the client plans a depot preview whenever the cursor reaches a
/// new tile, so choosing the entrance (four tiny connector searches) and planning the depot with its connector must
/// stay far below the 1 ms construction preview budget and allocate nothing.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 10)]
public class RailDepotBenchmarks
{
    private readonly ConstructionPlanner _planner = new();
    private readonly ConstructionPlan _plan = new();
    private ConstructionState _state = null!;
    private int _x;
    private int _z;

    [GlobalSetup]
    public void Setup()
    {
        var simulation = TrainBenchmarks.Flat(2048);
        simulation.Submit(new BuildRailCommand(Company.PlayerId, "normal", 100, 500, 1100, 500));
        simulation.ProcessPendingCommands();
        _state = simulation.Construction!;
        _x = 600;
        _z = 501; // Beside the line, so the depot needs a connector.
        if (!RailDepotAccess.TryFind(_state, Company.PlayerId, _x, _z, Talt.Core.Roads.Dir8.E, stackalloc int[RailDepotAccess.PathCapacity], out var count, out _))
        {
            throw new InvalidOperationException("The benchmark depot has no access to the line.");
        }

        Console.WriteLine($"// connector of {count} tiles beside a {_state.Rails.RailTileCount}-tile line");
    }

    /// <summary>The entrance choice of the depot tool (the preview runs it every time the cursor moves).</summary>
    [Benchmark]
    public int ChooseDirection() => RailDepotAccess.ChooseDirection(_state, Company.PlayerId, _x, _z);

    /// <summary>The depot preview with its connector, as the command would plan it.</summary>
    [Benchmark]
    public long PreviewDepot()
    {
        _planner.Rails.PlanDepot(_state, Company.PlayerId, _x, _z, Talt.Core.Roads.Dir8.E, _plan);
        return _plan.Cost;
    }
}
