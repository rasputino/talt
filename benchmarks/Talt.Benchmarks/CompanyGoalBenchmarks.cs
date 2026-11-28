using BenchmarkDotNet.Attributes;
using Talt.Core.Construction;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;
using Talt.Core.Stations;

namespace Talt.Benchmarks;

/// <summary>One qualifying delivery and one month-end evaluation on the shipped passenger scenario.</summary>
[MemoryDiagnoser]
public class CompanyGoalBenchmarks
{
    private CompanyGoals _goals = null!;
    private CargoDelivery _arrival;
    private GameDate _newMonth;

    [GlobalSetup]
    public void Setup()
    {
        var scenario = ScenarioCatalog.Default.Find("town-exchange");
        var simulation = GameSimulation.Create(scenario.CreateSettings());
        var towns = simulation.Towns!;
        var endpoints = Enumerable.Range(0, towns.Count).Where(i => towns.PopulationOf(i) > scenario.Target).Take(2).ToArray();
        _goals = simulation.Goals!;
        _arrival = new CargoDelivery(Company.PlayerId, simulation.Content.CargoIndex(scenario.CargoId), 1,
            0, 1, endpoints[0], 0, 0, DeliveryConsumer.Town, endpoints[1]);
        _newMonth = new GameDate(scenario.StartYear, 2, 1, 0);
    }

    [Benchmark]
    public long EvaluateTownGoal()
    {
        _goals.Observe(_arrival);
        _goals.CloseMonth(_newMonth);
        return _goals.Progress;
    }
}
