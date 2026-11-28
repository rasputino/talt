using BenchmarkDotNet.Attributes;
using Talt.Core.Simulation;

namespace Talt.Benchmarks;

/// <summary>Ring append and chronological read after the news archive fills up.</summary>
[MemoryDiagnoser]
public class NewsHistoryBenchmarks
{
    private readonly NewsHistory _news = new();

    [Benchmark]
    public NewsEntry PublishAndRead()
    {
        _news.ModelReleased(1, "vehicle.model.example");
        return _news.At(_news.Count - 1);
    }
}
