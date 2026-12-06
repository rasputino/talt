namespace Talt.Headless.Tests;

/// <summary>Argument rules of the <c>showcase</c> command.</summary>
public class ShowcaseCommandTests
{
    [Fact]
    public void Defaults_AreTheLargestPlayerMap()
    {
        Assert.True(ShowcaseCommand.TryParse(["showcase", "--save", "big.talt"], out var options, out var error), error);
        Assert.Equal(4096, options!.Map.Width);
        Assert.Equal(4096, options.Map.Depth);
        Assert.Equal("big", options.Name);
        Assert.Equal(1985, options.StartYear);
    }

    [Fact]
    public void AllOptions_AreRead()
    {
        Assert.True(ShowcaseCommand.TryParse(
            ["showcase", "--save", "x.talt", "--name", "Demo", "--start-year", "1990", "--days", "30", "--map", "512", "--seed", "7", "--water", "40"],
            out var options,
            out var error), error);
        Assert.Equal("T2-512x512-s7-r50-h28-w40-l7", options!.Map.ToText());
        Assert.Equal("Demo", options.Name);
        Assert.Equal(1990, options.StartYear);
        Assert.Equal(30, options.Days);
    }

    [Theory]
    [InlineData("--days", "-1")]
    [InlineData("--start-year", "abc")]
    [InlineData("--map", "100")]
    [InlineData("--bogus", "1")]
    public void Invalid_IsRejectedWithAMessage(string option, string value)
    {
        Assert.False(ShowcaseCommand.TryParse(["showcase", "--save", "x.talt", option, value], out var options, out var error));
        Assert.Null(options);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void MissingSave_IsRejected()
    {
        Assert.False(ShowcaseCommand.TryParse(["showcase"], out _, out var error));
        Assert.Contains("--save", error, StringComparison.Ordinal);
    }

    [Fact]
    public void SmallMap_BuildsEveryKindOfService()
    {
        var options = new ShowcaseOptions(new Talt.Core.Maps.MapSettings(512, 512, Seed: 2026, WaterAmount: 30), 1985, 0, "unused.talt", "unused");
        var simulation = Talt.Core.Simulation.GameSimulation.Create(new Talt.Core.Scenarios.ScenarioSettings(
            Seed: 2026, StartYear: 1985, MapSizeTiles: 512, VehicleCount: 0, Map: options.Map,
            Finance: new Talt.Core.Finance.FinanceSettings(Sandbox: true, InfiniteMoney: true)));
        new ShowcaseBuilder(simulation, _ => { }).Build();
        Assert.True(simulation.RoadVehicles!.Count > 0);
        Assert.True(simulation.Intermodal!.Count > 0);
        Assert.True(simulation.Stations!.Count > 10);
    }
}
