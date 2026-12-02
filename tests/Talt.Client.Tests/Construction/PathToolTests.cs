using Talt.Client.Construction;
using Talt.Client.Localization;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Button = Talt.Client.Ui.Widgets.Button;
using Checkbox = Talt.Client.Ui.Widgets.Checkbox;

namespace Talt.Client.Tests.Construction;

/// <summary>The path options of the track, road and motorway tools (playtest 2026-11-30): snapping, commands, window.</summary>
[Collection(nameof(RailToolOptions))] // Shares the static tool options with the rail and road tool tests.
public class PathToolTests
{
    private static ConstructionState FlatState()
    {
        const int size = 64;
        var count = size * size;
        var heights = new byte[count];
        Array.Fill(heights, (byte)10);
        var flags = new byte[count];
        Array.Fill(flags, (byte)TileTraits.Buildable);
        var map = new MapData(new MapSettings(size, size, 1), heights, new byte[count], new byte[count], flags, new byte[count], [], default);
        return new ConstructionState(ConstructionRules.Default with { StartingBalance = 10_000_000 }, map) { Year = 1950 };
    }

    [Fact]
    public void TheCycleKeyGoesThroughEveryDirectionAndBack()
    {
        PathToolOptions.Reset();
        var seen = new List<PathDirection>();
        for (var i = 0; i < PathToolOptions.Directions.Length; i++)
        {
            seen.Add(PathToolOptions.Direction);
            var version = PathToolOptions.Version;
            PathToolOptions.CycleDirection();
            Assert.NotEqual(version, PathToolOptions.Version);
        }

        Assert.Equal(PathToolOptions.Directions, seen);
        Assert.Equal(PathDirection.Automatic, PathToolOptions.Direction);
        PathToolOptions.ToggleFreeTurns();
        Assert.True(PathToolOptions.Options.FreeTurns);
        PathToolOptions.Reset();
    }

    [Fact]
    public void AFixedDirectionSnapsTheDragAndTravelsInTheCommand()
    {
        PathToolOptions.Reset();
        try
        {
            var state = FlatState();
            var tools = new ToolController();
            tools.Select(ConstructionTool.Rail);
            Assert.Equal(((10, 10), (17, 13)), tools.Shape((10, 10), (17, 13), 64, 64)); // Automatic: the end as dragged.
            PathToolOptions.SetDirection(PathDirection.EastWest);
            Assert.Equal(((10, 10), (17, 10)), tools.Shape((10, 10), (17, 13), 64, 64));

            tools.Press((10, 10));
            tools.Hover((30, 14));
            tools.UpdatePreview(state);
            Assert.True(tools.PreviewResult.Succeeded, tools.PreviewResult.ReasonCode);
            var command = Assert.IsType<BuildRailCommand>(tools.Release(state, out var reason));
            Assert.Null(reason);
            Assert.Equal((10, 10, 30, 10), (command.X0, command.Z0, command.X1, command.Z1));
            Assert.Equal(PathDirection.EastWest, command.Options.Direction);

            // Roads and motorways snap too; other tools keep their own shapes.
            tools.Select(ConstructionTool.Road);
            Assert.Equal(((10, 10), (17, 10)), tools.Shape((10, 10), (17, 13), 64, 64));
            tools.Select(ConstructionTool.Motorway);
            Assert.Equal(((10, 10), (17, 10)), tools.Shape((10, 10), (17, 13), 64, 64));
            tools.Select(ConstructionTool.RailBridge);
            Assert.Equal(((10, 10), (10, 2)), tools.Shape((10, 10), (12, 2), 64, 64)); // Its own line shape, not snapped.
        }
        finally
        {
            PathToolOptions.Reset();
        }
    }

    [Fact]
    public void FreeTurnsPreviewAndCommandAgree()
    {
        PathToolOptions.Reset();
        try
        {
            PathToolOptions.SetFreeTurns(true);
            var state = FlatState();
            var tools = new ToolController();
            tools.Select(ConstructionTool.Road);
            tools.Press((5, 5));
            tools.Hover((20, 20));
            tools.UpdatePreview(state);
            var previewCost = tools.Preview.Cost;
            var command = Assert.IsType<BuildRoadCommand>(tools.Release(state, out _));
            Assert.True(command.Options.FreeTurns);
            var plan = new ConstructionPlan();
            Assert.True(command.Preview(state, new ConstructionPlanner(), plan).Succeeded);
            Assert.Equal(previewCost, plan.Cost);
        }
        finally
        {
            PathToolOptions.Reset();
        }
    }

    [Fact]
    public void TheWindowChangesTheOptionsAndWarnsAboutCorners()
    {
        PathToolOptions.Reset();
        try
        {
            var ui = UiTestKit.CreateContext("en");
            var window = PathToolWindow.Create(ui, rail: true, RailRules.Default);
            ui.Windows.Open(window);
            UiTestKit.Frame(ui);
            var buttons = UiTestKit.Walk(window).OfType<Button>().ToArray();
            buttons.Single(b => b.Tooltip?.Key == "pathOptions.direction.northWestSouthEast.tooltip").Click();
            Assert.Equal(PathDirection.NorthWestSouthEast, PathToolOptions.Direction);
            Assert.Single(UiTestKit.Walk(window).OfType<Checkbox>());

            var en = Strings.Load("en");
            Assert.Contains("40 km/h", PathToolWindow.Warning(en, rail: true, RailRules.Default), StringComparison.Ordinal);
            Assert.Equal(string.Empty, PathToolWindow.Warning(en, rail: false, RailRules.Default));
            PathToolOptions.SetFreeTurns(true);
            Assert.Contains("40 km/h", PathToolWindow.Warning(en, rail: true, RailRules.Default), StringComparison.Ordinal);
            Assert.NotEqual(string.Empty, PathToolWindow.Warning(en, rail: false, RailRules.Default));
        }
        finally
        {
            PathToolOptions.Reset();
        }
    }
}
