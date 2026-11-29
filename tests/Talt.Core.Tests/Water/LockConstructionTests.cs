using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Tests.Stations;

namespace Talt.Core.Tests.Water;

public sealed class LockConstructionTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(1, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 1)]
    public void BothEndpointsIdentifyTheSameLockAndOccupiedLocksSurviveDemolition(int dx, int dz)
    {
        var kit = StationKit.Flat();
        var highX = 8 + dx;
        var highZ = 8 + dz;
        var low = kit.Tile(8, 8);
        var high = kit.Tile(highX, highZ);
        var map = kit.State.Map;
        map.SetHeight(high, map.Heights[low] + 1);
        kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, 8, 8, highX, highZ));
        var terminals = kit.State.Terminals;
        Assert.True(terminals.TryGetAt(low, out var left));
        Assert.True(terminals.TryGetAt(high, out var right));
        Assert.Equal(left, right);
        Assert.Equal(low, left.Tile);
        Assert.Equal(high, left.AccessTile);
        var route = new List<int>();
        Assert.True(terminals.Water.TryFindRoute(high, low, route));
        Assert.Equal([high, low], route);
        Assert.False(terminals.Water.TryPassLock(high, low, 4, 100, 8));
        kit.Run(new RemoveTerminalCommand(Company.PlayerId, highX, highZ));
        Assert.True(terminals.Water.HasLock(low, high));
        terminals.Water.CancelPassage(4);
        kit.Run(new RemoveTerminalCommand(Company.PlayerId, highX, highZ));
        Assert.False(terminals.TryGetAt(low, out _));
        Assert.False(terminals.TryGetAt(high, out _));
        Assert.False(terminals.Water.HasLock(high, low));
    }

    [Fact]
    public void ALockDraggedFromItsHighEndStoresTheLowEndFirst()
    {
        var kit = StationKit.Flat();
        var low = kit.Tile(8, 8);
        var high = kit.Tile(9, 8);
        var map = kit.State.Map;
        map.SetHeight(high, map.Heights[low] + 1);
        Assert.True(kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, 9, 8, 8, 8)).Succeeded);
        Assert.True(kit.State.Terminals.TryGetAt(high, out var facility));
        Assert.Equal((low, high), (facility.Tile, facility.AccessTile));
        Assert.True(kit.State.Terminals.Water.HasLock(low, high));
    }

    [Theory]
    [InlineData(8, 8, 10, 8, 1)] // Three tiles.
    [InlineData(8, 8, 9, 8, 0)] // Same level.
    [InlineData(8, 8, 9, 8, 2)] // Two levels.
    public void ALockMustJoinTwoAdjacentTilesOneLevelApart(int x, int z, int endX, int endZ, int rise)
    {
        var kit = StationKit.Flat();
        var map = kit.State.Map;
        map.SetHeight(kit.Tile(endX, endZ), map.Heights[kit.Tile(x, z)] + rise);
        var balance = kit.State.Player.Balance;
        var result = kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Lock, x, z, endX, endZ));
        Assert.Equal(ConstructionReasons.LockOneLevel, result.ReasonCode);
        Assert.Equal(balance, kit.State.Player.Balance);
        Assert.Empty(kit.State.Terminals.Facilities);
    }

    [Fact]
    public void TheCanalTileADockUsesAsAccessCannotBeRemoved()
    {
        var kit = StationKit.Flat();
        Assert.True(kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, 10, 10, 14, 10)).Succeeded);
        Assert.True(kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Dock, 12, 9, 12, 9)).Succeeded);
        Assert.True(kit.State.Terminals.TryGetStation(kit.StationAt(12, 9), out var dock));
        Assert.Equal(kit.Tile(12, 10), dock.AccessTile);
        Assert.Equal(ConstructionReasons.DockAccess, kit.Run(new RemoveTerminalCommand(Company.PlayerId, 12, 10)).ReasonCode);
        Assert.True(kit.State.Terminals.Water.CanNavigate(kit.Tile(12, 10)));
        Assert.True(kit.Run(new RemoveTerminalCommand(Company.PlayerId, 14, 10)).Succeeded);
        Assert.True(kit.Run(new RemoveTerminalCommand(Company.PlayerId, 12, 9)).Succeeded);
        Assert.True(kit.Run(new RemoveTerminalCommand(Company.PlayerId, 12, 10)).Succeeded);
    }
}
