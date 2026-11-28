using BenchmarkDotNet.Attributes;
using Talt.Core.Maps;
using Talt.Core.Water;

namespace Talt.Benchmarks;

/// <summary>Road-budget comparison on 4096² open water interrupted by three peninsulas and two long islands.</summary>
[MemoryDiagnoser]
public class WaterRouteBenchmarks
{
    private const int Size = 4096;
    private const int QueryCount = 256;
    private readonly (int A, int B)[] _pairs = new (int, int)[QueryCount];
    private readonly List<int> _steps = new(3 * Size);
    private WaterNetwork _cold = null!;
    private WaterNetwork _cached = null!;

    [GlobalSetup]
    public void Setup()
    {
        var count = Size * Size;
        var surface = new byte[count];
        Array.Fill(surface, (byte)10);
        for (var barrier = 0; barrier < 5; barrier++)
        {
            var x = 512 + (barrier * 720);
            var first = barrier % 2 == 0 ? 0 : 2048;
            for (var z = first; z < first + 1536; z++)
            {
                Array.Clear(surface, (z * Size) + x, 48);
            }
        }

        var map = new MapData(new MapSettings(Size, Size, 7), new byte[count], new byte[count], surface,
            new byte[count], new byte[count], [], default);
        _cold = new WaterNetwork(map, useCache: false);
        _cached = new WaterNetwork(map);
        var random = new Random(42);
        for (var i = 0; i < QueryCount; i++)
        {
            int a;
            int b;
            do
            {
                a = random.Next(count);
                b = random.Next(count);
            }
            while (!map.IsWater(a) || !map.IsWater(b)
                || Math.Abs((a % Size) - (b % Size)) + Math.Abs((a / Size) - (b / Size)) < 1024);

            _pairs[i] = (a, b);
            if (!_cached.TryFindRoute(a, b, _steps) || !_cold.TryFindRoute(a, b, _steps))
            {
                throw new InvalidOperationException("Water benchmark endpoints are disconnected.");
            }
        }
    }

    [Benchmark(OperationsPerInvoke = QueryCount)]
    public int DistantRoutes() => FindAll(_cold);

    [Benchmark(OperationsPerInvoke = QueryCount)]
    public int RepeatedRoutes() => FindAll(_cached);

    private int FindAll(WaterNetwork network)
    {
        var steps = 0;
        foreach (var (from, to) in _pairs)
        {
            if (network.TryFindRoute(from, to, _steps))
            {
                steps += _steps.Count;
            }
        }

        return steps;
    }
}
