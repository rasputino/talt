using Talt.Client.Localization;
using Talt.Client.Rendering;
using Talt.Client.Tests.Localization;

namespace Talt.Client.Tests.Rendering;

public class GpuFaultMonitorTests
{
    [Fact]
    public void NoFaultMeansNothingToShow()
    {
        var faults = new GpuFaultMonitor();

        Assert.False(faults.TryTake(out _));
        Assert.False(faults.DeviceLost);
    }

    [Fact]
    public void AFaultIsShownOnceWithItsMessage()
    {
        var faults = new GpuFaultMonitor();

        Assert.True(faults.Report(GpuFaultKind.OutOfMemory, "allocation failed"));

        Assert.True(faults.TryTake(out var fault));
        Assert.Equal(new GpuFault(GpuFaultKind.OutOfMemory, "allocation failed"), fault);
        Assert.False(faults.TryTake(out _));
    }

    [Fact]
    public void RepeatedFaultsOfOneKindAreShownOnlyOnce()
    {
        var faults = new GpuFaultMonitor();

        faults.Report(GpuFaultKind.Validation, "first");
        Assert.False(faults.Report(GpuFaultKind.Validation, "second"));
        faults.Report(GpuFaultKind.Internal, null);

        Assert.True(faults.TryTake(out var first));
        Assert.Equal(new GpuFault(GpuFaultKind.Validation, "first"), first);
        Assert.True(faults.TryTake(out var second));
        Assert.Equal(new GpuFault(GpuFaultKind.Internal, string.Empty), second);
        Assert.False(faults.TryTake(out _));

        Assert.False(faults.Report(GpuFaultKind.Validation, "again after taking"));
        Assert.False(faults.TryTake(out _));
    }

    [Fact]
    public void DeviceLossIsRemembered()
    {
        var faults = new GpuFaultMonitor();

        faults.Report(GpuFaultKind.DeviceLost, "driver reset");

        Assert.True(faults.DeviceLost);
        Assert.True(faults.TryTake(out _));
        Assert.True(faults.DeviceLost);
    }

    [Fact]
    public void BriefSurfaceFailuresAreNotReported()
    {
        var faults = new GpuFaultMonitor();

        for (var i = 0; i < GpuFaultMonitor.SurfaceFailureLimit - 1; i++)
        {
            faults.SurfaceFailed("Outdated");
        }

        faults.SurfaceAcquired();
        for (var i = 0; i < GpuFaultMonitor.SurfaceFailureLimit - 1; i++)
        {
            faults.SurfaceFailed("Outdated");
        }

        Assert.False(faults.TryTake(out _));
    }

    [Fact]
    public void ALongRunOfSurfaceFailuresIsReportedOnce()
    {
        var faults = new GpuFaultMonitor();

        for (var i = 0; i < GpuFaultMonitor.SurfaceFailureLimit * 3; i++)
        {
            faults.SurfaceFailed("Lost");
        }

        Assert.True(faults.TryTake(out var fault));
        Assert.Equal(new GpuFault(GpuFaultKind.SurfaceUnavailable, "Lost"), fault);
        Assert.False(faults.TryTake(out _));
        Assert.False(faults.DeviceLost);
    }

    [Fact]
    public void ReportsFromManyThreadsQueueEachKindOnce()
    {
        var faults = new GpuFaultMonitor();
        var kinds = Enum.GetValues<GpuFaultKind>();

        Parallel.For(0, 1000, i => faults.Report(kinds[i % kinds.Length], "x"));

        var taken = new List<GpuFaultKind>();
        while (faults.TryTake(out var fault))
        {
            taken.Add(fault.Kind);
        }

        Assert.Equal(kinds.Order(), taken.Order());
    }

    [Theory]
    [MemberData(nameof(TestLanguages.All), MemberType = typeof(TestLanguages))]
    public void EveryKindHasAWarningText(string language)
    {
        var table = Strings.LoadTable(language);

        Assert.True(table.ContainsKey("gpu.failed.title"), $"{language}: missing gpu.failed.title");
        foreach (var kind in Enum.GetValues<GpuFaultKind>())
        {
            var key = GpuFaultMonitor.TextKey(kind);
            Assert.True(table.ContainsKey(key), $"{language}: missing {key}");
            Assert.Contains("{details}", table[key]);
        }
    }
}
