using System.Numerics;
using BenchmarkDotNet.Attributes;
using Talt.Client;
using Talt.Client.Picking;
using Talt.Client.Rendering;
using Talt.Core.Construction;
using Talt.Core.Intermodal;

namespace Talt.Benchmarks;

/// <summary>CPU frame preparation for 50,000 mixed ship and aircraft poses, including visibility and mouse picking.</summary>
[MemoryDiagnoser]
public class IntermodalFrameBenchmarks
{
    private GameSession _session = null!;
    private ModelBatch _batch = null!;
    private PickContext _pick = null!;
    private readonly IntermodalPickLayer _layer = new();
    private Matrix4x4 _projection;
    private Vector3 _eye;
    private Ray _ray;

    [GlobalSetup]
    public void Setup()
    {
        var game = GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 2));
        _session = new GameSession(game, new SessionOptions(), false);
        var state = _session.Construction;
        var rules = state.Terminals.Rules;
        var fleet = _session.Simulation.Intermodal!;
        var content = _session.Simulation.Content;
        var map = game.Map;
        var quote = new ConstructionPlan();
        int Build(TerminalKind kind)
        {
            for (var z = 0; z < map.Depth; z++)
            {
                for (var x = 0; x < map.Width; x++)
                {
                    TerminalPlanner.PlanBuild(state, state.Player.Id, kind, x, z, x, z, quote);
                    if (quote.IsValid)
                    {
                        _session.Submit(new BuildTerminalCommand(state.Player.Id, kind, x, z, x, z));
                        _session.Simulation.ProcessPendingCommands();
                        if (state.Terminals.TryGetAt(map.Index(x, z), out var facility))
                        {
                            return facility.StationId;
                        }
                    }
                }
            }
            throw new InvalidOperationException($"Benchmark cannot place {kind}.");
        }

        var port = Build(TerminalKind.Dock);
        var airport = Build(TerminalKind.SmallAirport);
        var ferry = rules.FindModel("estuary-ferry");
        var courier = rules.FindModel("swift-courier");
        var passengers = content.CargoIndex("passengers");
        var random = new Random(21);
        for (var i = 0; i < 50_000; i++)
        {
            bool air = (i & 1) == 0;
            fleet.Buy(state.Player.Id, air ? airport : port, air ? courier : ferry, passengers, 0);
            // Synthetic poses isolate render/pick cost; routing and scheduling have their own benchmarks.
            var x = random.Next(map.Width);
            var z = random.Next(map.Depth);
            ref var motion = ref fleet.MotionAt(i);
            motion.X = x * 65536;
            motion.Z = z * 65536;
            motion.Altitude = (map.SurfaceHeightAt(x, z) + (air ? rules.CruiseHeight : 0)) * 65536;
            motion.Phase = air ? IntermodalPhase.Cruising : IntermodalPhase.Sailing;
        }

        var library = ModelLibrary.LoadShipped();
        _session.UseModels(library);
        _batch = new ModelBatch(library.VariantCount);
        var target = new Vector3(map.Width / 2f, 0, map.Depth / 2f);
        _eye = target + new Vector3(0, 90, 100);
        _projection = Matrix4x4.CreateLookAt(_eye, target, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 16f / 9f, 0.1f, 1500);
        _ray = new Ray(_eye, Vector3.Normalize(target - _eye));
        _pick = new PickContext { Session = _session, Heightmap = game.Heightmap, World = game.World };
        PrepareAndPick();
    }

    [Benchmark]
    public int PrepareAndPick()
    {
        _session.BuildInstances();
        _batch.Begin(_projection, _eye, 90, 200, 400, 1500);
        _session.AppendIntermodalModels(_batch);
        _batch.End();
        _layer.TryPick(_ray, _pick, out var hit);
        return _batch.Count + hit.VehicleId;
    }
}
