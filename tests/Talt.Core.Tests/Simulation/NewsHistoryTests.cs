using Talt.Core.Saves;
using Talt.Core.Simulation;
using Talt.Tests.Support;
using Talt.Core.Tests.Saves;

namespace Talt.Core.Tests.Simulation;

public class NewsHistoryTests
{
    [Fact]
    public void RecordAndFirstArrivalSurviveHistoryEviction()
    {
        var news = new NewsHistory();
        news.FirstArrival(1, station: 3, rail: false);
        news.MonthlyDeliveries(2, 50);
        for (var i = 0; i < NewsHistory.Capacity; i++)
        {
            news.IndustryChanged(i + 3, i, "industry.example", opened: true);
        }

        var total = news.Published;
        news.FirstArrival(100, station: 4, rail: true);
        news.MonthlyDeliveries(100, 50);
        Assert.Equal(total, news.Published);
        Assert.Equal(NewsHistory.Capacity, news.Count);
        Assert.Equal(0, news.At(0).Value);
        news.MonthlyDeliveries(101, 51);
        Assert.Equal(NewsKind.DeliveryRecord, news.At(news.Count - 1).Kind);
        Assert.Equal(51, news.At(news.Count - 1).Value);
    }

    [Fact]
    public void MonthCloseReportsFinalDeliveriesAndYearCloseIntroducesActualModels()
    {
        var sim = GameSimulation.Create(SaveTestGames.Settings with { StartYear = 1951 });
        var news = sim.News!;
        sim.Construction!.Player.Ledger!.AddDelivered(0, 27);
        var nextYear = new DateOnly(1952, 1, 1).DayNumber;
        var ticks = (nextYear - sim.Date.DayNumber) * GameClock.TicksPerDay;
        for (var i = 0; i < ticks; i++)
        {
            sim.Tick(parallel: false);
        }

        var entries = Enumerable.Range(0, news.Count).Select(news.At).ToArray();
        Assert.Contains(entries, e => e.Kind == NewsKind.DeliveryRecord && e.Value == 27
            && e.DayNumber == new DateOnly(1951, 2, 1).DayNumber);
        var model = sim.RoadVehicles!.Rules.Models.First(m => m.FirstYear == 1952);
        Assert.Contains(entries, e => e.Kind == NewsKind.VehicleReleased && e.NameKey == model.NameKey && e.DayNumber == nextYear);
    }

    [Fact]
    public void ScheduledVehicleAnnouncesARealStationArrivalOnlyOnce()
    {
        var sim = SaveTestGames.Rich(ticks: 0);
        var news = sim.News!;
        static bool Arrival(NewsEntry entry) => entry.Kind is NewsKind.FirstRoadArrival or NewsKind.FirstRailArrival;
        SaveTestGames.RunUntil(sim, _ => Enumerable.Range(0, news.Count).Any(i => Arrival(news.At(i))));
        var loaded = RoundTrip.SaveAndLoad(sim);
        RoundTrip.AssertContinuesIdentically(sim, loaded, ticks: 250);
        Assert.Single(Enumerable.Range(0, news.Count).Select(news.At), Arrival);
    }

    [Fact]
    public void LegacyNewsStartsAtResumeAndOnlyReportsTheNextRecordedArrival()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Saves", "Fixtures", "rich-v1.talt");
        var result = SaveGame.Load(path);
        Assert.True(result.Succeeded, result.Problem);
        var sim = result.Simulation!;
        var news = sim.News!;
        Assert.Equal(405, sim.CurrentTick);
        Assert.Equal(0, news.Published);
        while (sim.CurrentTick < 412)
        {
            sim.Tick(parallel: false);
        }

        Assert.Equal(0, news.Published);
        sim.Tick(parallel: false);
        Assert.Equal(1, news.Published);
        Assert.Equal(new NewsEntry(NewsKind.FirstRoadArrival, sim.Date.DayNumber, 5, null), news.At(0));
        RoundTrip.SaveAndLoad(sim);
    }

    [Fact]
    public void NewsSectionKeepsEntriesAndLifetimeMilestones()
    {
        var sim = SaveTestGames.Rich(ticks: 0);
        var news = sim.News!;
        var day = sim.Date.DayNumber;
        news.FirstArrival(day, station: 10, rail: true);
        news.MonthlyDeliveries(day, 100);
        for (var i = 0; i < NewsHistory.Capacity + 1; i++)
        {
            news.IndustryChanged(day, i, "industry.example", opened: true);
        }

        var loaded = RoundTrip.SaveAndLoad(sim);
        var restored = loaded.News!;
        Assert.Equal(news.At(0), restored.At(0));
        Assert.Equal(news.At(news.Count - 1), restored.At(restored.Count - 1));
        restored.FirstArrival(day, station: 2, rail: false);
        restored.MonthlyDeliveries(day, 99);
        Assert.Equal(news.Published, restored.Published);
        RoundTrip.AssertContinuesIdentically(sim, loaded, ticks: 40);
    }

    [Fact]
    public void PublishingAndReadingDoNotAllocate()
    {
        var news = new NewsHistory();
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            news.ModelReleased(1, "vehicle.example");
            _ = news.At(news.Count - 1);
        }, 200, "publishing and reading company news");
    }
}
