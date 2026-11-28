using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Tests.Stations;

namespace Talt.Core.Tests.Intermodal;

public sealed class TerminalFinanceTests
{
    [Theory]
    [InlineData(TerminalKind.SmallAirport)]
    [InlineData(TerminalKind.LargeAirport)]
    public void AirportValuationUsesOneFacilityPriceAndMaintenanceUsesItsFootprint(TerminalKind kind)
    {
        var kit = StationKit.Flat();
        var company = Company.PlayerId;
        var finance = kit.Simulation.Finance!;
        var asset = kit.State.Terminals.Rules.Facility(kind);
        var baseValue = finance.PropertyValue(company);
        var baseMaintenance = finance.YearlyMaintenance(company);
        kit.Run(new BuildTerminalCommand(company, kind, 6, 6, 6, 6));
        Assert.True(kit.State.Terminals.TryGetAt(kit.Tile(6, 6), out _));
        var type = kit.Stations.Rules.FindPiece("airport");
        Assert.Equal(asset.Width * asset.Depth * finance.Rules.PieceMaintenance[type],
            finance.YearlyMaintenance(company) - baseMaintenance);
        Assert.Equal(asset.Price * finance.Rules.PropertyValuePercent / 100, finance.PropertyValue(company) - baseValue);
        kit.Run(new RemoveTerminalCommand(company, 6, 6));
        Assert.Equal(baseValue, finance.PropertyValue(company));
        Assert.Equal(baseMaintenance, finance.YearlyMaintenance(company));
    }
}
