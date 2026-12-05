using BenchmarkDotNet.Attributes;
using Talt.Core.Rails;
using Talt.Core.Simulation;

namespace Talt.Benchmarks;

/// <summary>
/// Cost of the render-only pose copy the client runs every frame: <see cref="Talt.Core.Vehicles.RoadVehicleSystem.CopyPoses"/>
/// for the road vehicles of the <see cref="RoadVehicleBenchmarks"/> reference game (4096 × 4096, a road every 16 tiles,
/// 20 000 or 50 000 buses after 2 400 ticks), sequential and on all cores (the client's setting), and
/// <see cref="TrainSystem.CopyPoses"/> for 1 000 trains of the <see cref="TrainBenchmarks"/> racetracks. Each pose looks
/// up the bridge surface (ramp or deck) under the vehicle, so this measures that lookup too.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 5, iterationCount: 15)]
public class PoseCopyBenchmarks
{
    private GameSimulation _roads = null!;
    private GameSimulation _trains = null!;
    private VehiclePose[] _poses = [];
    private float[] _heights = [];
    private byte[] _flags = [];
    private TrainPartPose[] _parts = [];

    [Params(20_000, 50_000)]
    public int Vehicles { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _roads = RoadVehicleBenchmarks.Create(Vehicles);
        var count = _roads.RoadVehicles!.Count;
        _poses = new VehiclePose[count];
        _heights = new float[count];
        _flags = new byte[count];
        _trains = TrainBenchmarks.Create(1_000);
        _parts = new TrainPartPose[_trains.Trains!.PartsOnTrack()];
        Console.WriteLine($"// {count} road vehicles, {_parts.Length} train parts on track");
    }

    /// <summary>All road vehicle poses on one core.</summary>
    [Benchmark]
    public void RoadSequential() => _roads.RoadVehicles!.CopyPoses(_poses, _heights, _flags, parallel: false);

    /// <summary>All road vehicle poses on all cores (as <c>GameSession</c> calls it).</summary>
    [Benchmark]
    public void RoadParallel() => _roads.RoadVehicles!.CopyPoses(_poses, _heights, _flags, parallel: true);

    /// <summary>All train part poses (1 000 trains; independent of <see cref="Vehicles"/>).</summary>
    [Benchmark]
    public int Trains() => _trains.Trains!.CopyPoses(_parts);
}
