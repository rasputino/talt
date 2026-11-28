using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Tests.Stations;

namespace Talt.Core.Tests.Intermodal;

public class TerminalConstructionTests
{
    [Fact]
    public void AirportFootprintIsOneStationAndRemovalFromInteriorReleasesEveryTile()
    {
        var kit = StationKit.Flat();
        kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.SmallAirport, 5, 5, 5, 5));
        Assert.True(kit.State.Terminals.TryGetAt(kit.Tile(8, 6), out var airport));
        Assert.Equal(kit.StationAt(5, 5), airport.StationId);
        Assert.Equal(1, airport.Runways);
        Assert.Equal(1, airport.Gates);
        kit.Run(new RemoveTerminalCommand(Company.PlayerId, 8, 6));
        Assert.Empty(kit.State.Terminals.Facilities);
        Assert.Equal(-1, kit.StationAt(5, 5));
        Assert.Equal(TileObjectKind.None, kit.State.Objects.KindAt(kit.Tile(5, 5)));
    }

    [Fact]
    public void OverlappingCanalIsRejectedAsOneAction()
    {
        var kit = StationKit.Flat();
        kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, 5, 5, 8, 5));
        Assert.Equal(4, kit.State.Terminals.Facilities.Count);
        var balance = kit.State.Player.Balance;
        kit.Run(new BuildTerminalCommand(Company.PlayerId, TerminalKind.Canal, 3, 5, 6, 5));
        Assert.Equal(balance, kit.State.Player.Balance);
        Assert.False(kit.State.Terminals.Water.CanNavigate(kit.Tile(3, 5)));
    }
}
