using Talt.Client.Screens;
using Talt.Core.Simulation;
using Talt.Tests.Support;

namespace Talt.Client.Tests.Screens;

public class NewsWindowTests
{
    [Fact]
    public void ReadingNewsOnIdleFramesHasNoSteadyStateAllocations()
    {
        var news = new NewsHistory();
        news.FirstArrival(10, 3, rail: true);
        var cursor = news.Published;
        AllocationAssert.NoSteadyStateAllocations(() => NewsWindow.NextNotice(news, 15, ref cursor),
            200, "idle news notification frames");
    }

    [Fact]
    public void EachReaderFiltersIndependentlyAndPrioritizesMilestones()
    {
        var news = new NewsHistory();
        news.FirstArrival(10, 3, rail: true);
        news.ModelReleased(10, "road.example");
        long all = 0, modelsOnly = 0;
        Assert.Equal(NewsKind.FirstRailArrival, NewsWindow.NextNotice(news, 15, ref all)?.Kind);
        Assert.Equal(NewsKind.VehicleReleased, NewsWindow.NextNotice(news, 1, ref modelsOnly)?.Kind);
        Assert.Null(NewsWindow.NextNotice(news, 15, ref modelsOnly));
        Assert.Equal(2, news.Count);
    }
}
