using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Rails;
using Talt.Core.Tests.Construction;

namespace Talt.Core.Tests.Stations;

/// <summary>Stops and stations touching a dock, corners included, share its cargo without a warehouse (playtest 2026-12-24).</summary>
public sealed class DockGroupTests
{
    private const int DockX = 20;
    private const int DockZ = 19;

    private static StationKit Shore()
    {
        var map = new TestMap();
        for (var x = 5; x <= 40; x++)
        {
            map.Water(x, 20, 9, 10);
        }

        return StationKit.Flat(map);
    }

    private static int Dock(StationKit kit)
    {
        Assert.True(kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, DockX, DockZ, DockX, DockZ)).Succeeded, kit.Last.ReasonCode);
        return kit.StationAt(DockX, DockZ);
    }

    private static int Stop(StationKit kit, int x)
    {
        Assert.True(kit.Build("bus-stop", x, DockZ - 1).Succeeded, kit.Last.ReasonCode);
        return kit.StationAt(x, DockZ - 1);
    }

    private static bool Grouped(StationKit kit, int a, int b) => kit.Stations.GroupOf(a) == kit.Stations.GroupOf(b);

    [Theory]
    [InlineData(true, DockX - 1, true)]
    [InlineData(false, DockX - 1, true)]
    [InlineData(true, DockX, true)]
    [InlineData(true, DockX - 2, false)]
    public void AStop_GroupsWithTheDockItTouches_InEitherOrder(bool dockFirst, int stopX, bool grouped)
    {
        var kit = Shore();
        Assert.True(kit.Road(10, DockZ - 1, 30, DockZ - 1).Succeeded, kit.Last.ReasonCode);
        var dock = dockFirst ? Dock(kit) : -1;
        var stop = Stop(kit, stopX);
        dock = dockFirst ? dock : Dock(kit);

        Assert.NotEqual(dock, stop);
        Assert.Equal(grouped, Grouped(kit, dock, stop));
    }

    [Fact]
    public void AStationThatGrowsUntilItTouchesTheDock_JoinsItsGroup()
    {
        var kit = Shore();
        Assert.True(kit.Road(10, DockZ - 1, 30, DockZ - 1).Succeeded, kit.Last.ReasonCode);
        var dock = Dock(kit);
        var stop = Stop(kit, DockX - 2);
        Assert.False(Grouped(kit, dock, stop));

        Assert.Equal(stop, Stop(kit, DockX - 1));

        Assert.True(Grouped(kit, dock, stop));
    }

    [Fact]
    public void ARailStation_GroupsWithTheDockAtItsCorner_AndSplitsWhenTheDockGoes()
    {
        var kit = Shore();
        var dock = Dock(kit);
        Assert.True(kit.Run(new BuildRailStationCommand(Company.PlayerId, DockX - 4, DockZ - 1, 0, 1, 4)).Succeeded, kit.Last.ReasonCode);
        var rail = kit.StationAt(DockX - 1, DockZ - 1);
        Assert.True(Grouped(kit, dock, rail));

        Assert.True(kit.Run(new ClearAreaCommand(Company.PlayerId, DockX, DockZ, DockX, DockZ)).Succeeded, kit.Last.ReasonCode);

        Assert.Equal(-1, kit.StationAt(DockX, DockZ));
        Assert.Equal(1, kit.Stations.StationsInGroup(kit.Stations.GroupOf(rail)).Length);
    }
}
