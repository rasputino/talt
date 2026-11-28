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
}
