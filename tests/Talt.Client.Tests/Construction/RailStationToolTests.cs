using Silk.NET.Input;
using Talt.Client;
using Talt.Client.Construction;
using Talt.Client.Input;
using Talt.Client.Rendering;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Construction;
using Talt.Core.Content;
using Talt.Core.Industries;
using Talt.Core.Maps;
using Talt.Core.Rails;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Towns;
using Button = Talt.Client.Ui.Widgets.Button;

namespace Talt.Client.Tests.Construction;

/// <summary>
/// The rail station options of the playtest review (group C): station type, platforms, platform length and
/// orientation within the data limits, and the rotate-placement key (no GPU, no window).
/// </summary>
[Collection(nameof(RailToolOptions))]
public class RailStationToolTests
{
    /// <summary>A small game for the tool window's coupling (built once, no GPU).</summary>
    private static readonly Lazy<GameSession> ToolSession = new(() => new GameSession(
        GameSetup.Create(new NewGameOptions(ChunksPerSide: 4, VehicleCount: 0, Seed: 5)),
        new SessionOptions(),
        fastForwardUnlocked: true));

    private static ConstructionState FlatState(int year = 1950)
    {
        const int size = 64;
        var count = size * size;
        var heights = new byte[count];
        Array.Fill(heights, (byte)10);
        var flags = new byte[count];
        Array.Fill(flags, (byte)TileTraits.Buildable);
        var map = new MapData(new MapSettings(size, size, 1), heights, new byte[count], new byte[count], flags, new byte[count], [], default);
        var state = new ConstructionState(ConstructionRules.Default with { StartingBalance = 10_000_000 }, map) { Year = year };
        state.AttachStations(StationRegistry.Create(
            state, GameContent.Default, IndustryFleet.CreateEmpty(GameContent.Default, size, size), null, null, new GameDate(year, 1, 1, 0)));
        return state;
    }

    [Fact]
    public void PlatformsAndLength_AreIndependentAndKeptWithinTheDataLimits()
    {
        RailToolOptions.Reset();
        var rules = RailRules.Default;

        RailToolOptions.SetPlatforms(rules, 3);
        RailToolOptions.SetLength(rules, 7);
        Assert.Equal(3, RailToolOptions.Platforms);
        Assert.Equal(7, RailToolOptions.Length);

        RailToolOptions.SetPlatforms(rules, int.MaxValue);
        RailToolOptions.SetLength(rules, 0);
        Assert.Equal(rules.MaxPlatforms, RailToolOptions.Platforms);
        Assert.Equal(1, RailToolOptions.Length);

        // The limits come from rail.json, not from this code.
        Assert.True(rules.MaxPlatforms > 1 && rules.MaxPlatformLength > RailToolOptions.Length);
        RailToolOptions.Reset();
    }

    [Fact]
    public void ChangingAChoice_PlansThePreviewAgainAtOnce()
    {
        RailToolOptions.Reset();
        var state = FlatState();
        var tools = new ToolController();
        tools.Select(ConstructionTool.RailStation);
        tools.Hover((5, 5));
        Assert.True(tools.UpdatePreview(state));

        RailToolOptions.Rotate();
        Assert.True(tools.UpdatePreview(state)); // The options' version is part of the preview key.
        Assert.False(tools.UpdatePreview(state));
        RailToolOptions.Reset();
    }

    [Fact]
    public void Rotate_TurnsTheStation90Degrees_AndBack()
    {
        RailToolOptions.Reset();
        var version = RailToolOptions.Version;
        Assert.Equal(0, RailToolOptions.Axis);

        RailToolOptions.Rotate();
        Assert.Equal(1, RailToolOptions.Axis);
        Assert.True(RailToolOptions.Version > version);

        RailToolOptions.Rotate();
        Assert.Equal(0, RailToolOptions.Axis);

        RailToolOptions.SetAxis(1);
        Assert.Equal(1, RailToolOptions.Axis);
        RailToolOptions.Reset();
        Assert.Equal(0, RailToolOptions.Axis);
    }

    [Fact]
    public void PreviewArea_FollowsTheChosenPlatformsLengthAndAxis()
    {
        RailToolOptions.Reset();
        var state = FlatState();
        var tools = new ToolController();
        tools.Select(ConstructionTool.RailStation);
        RailToolOptions.SetPlatforms(state.RailRules, 3);
        RailToolOptions.SetLength(state.RailRules, 7);

        // Along X: the length runs east-west and the platforms north-south.
        tools.Press((5, 5));
        tools.Hover((5, 5));
        tools.UpdatePreview(state);
        Assert.True(tools.PreviewResult.Succeeded, tools.PreviewResult.ReasonCode);
        Assert.Equal(new TileRect(5, 5, 11, 7), tools.Preview.Area);
        var command = Assert.IsType<BuildRailStationCommand>(tools.Release(state, out var reason));
        Assert.Null(reason);
        Assert.Equal((3, 7, 0), (command.Platforms, command.Length, command.Axis));
        Assert.True(tools.Preview.Cost > 0);

        // Along Z: the axes swap, and the command follows the preview.
        RailToolOptions.Rotate();
        tools.Press((5, 5));
        tools.Hover((5, 5));
        tools.UpdatePreview(state);
        Assert.True(tools.PreviewResult.Succeeded, tools.PreviewResult.ReasonCode);
        Assert.Equal(new TileRect(5, 5, 7, 11), tools.Preview.Area);
        command = Assert.IsType<BuildRailStationCommand>(tools.Release(state, out reason));
        Assert.Null(reason);
        Assert.Equal((3, 7, 1), (command.Platforms, command.Length, command.Axis));
        RailToolOptions.Reset();
    }

    [Fact]
    public void TheWindow_LaysOutAndItsButtonsChangeTheChoice()
    {
        RailToolOptions.Reset();
        var ui = UiTestKit.CreateContext("en");
        var window = RailStationWindow.Create(ui, StationRules.Default, RailRules.Default);
        ui.Windows.Open(window);
        UiTestKit.Frame(ui);

        var buttons = UiTestKit.Walk(window).OfType<Button>().ToArray();
        static Button Find(Button[] buttons, string tooltipKey) =>
            buttons.Single(b => b.Tooltip?.Key == tooltipKey);

        Find(buttons, "railStationOptions.platforms.increase.tooltip").Click();
        Assert.Equal(2, RailToolOptions.Platforms);
        Find(buttons, "railStationOptions.platforms.decrease.tooltip").Click();
        Find(buttons, "railStationOptions.platforms.decrease.tooltip").Click();
        Assert.Equal(1, RailToolOptions.Platforms); // Never below one platform.
        Find(buttons, "railStationOptions.length.increase.tooltip").Click();
        Assert.Equal(5, RailToolOptions.Length);

        Assert.Equal(0, RailToolOptions.Axis);
        Find(buttons, "railStationOptions.rotate.tooltip").Click();
        Assert.Equal(1, RailToolOptions.Axis);
        UiTestKit.Frame(ui); // The axis label and the window draw with the new value.
        RailToolOptions.Reset();
    }

    [Fact]
    public void ClosingTheWindow_PutsTheStationToolAway_AndViceVersa()
    {
        // Regression (playtest review C): the tool's button stayed lit after closing its window, and the window
        // covered the button while open, so pressing it again seemed to do nothing.
        RailToolOptions.Reset();
        var ui = UiTestKit.CreateContext("en");
        var host = new FakeHost(ui);
        var game = new InGameScreen(host, ToolSession.Value, new OrbitCamera(), _ => false);

        Assert.True(game.HandleAction("toolRailStation", false));
        Assert.Equal(ConstructionTool.RailStation, game.Tools.Active);
        Assert.Equal(1, ui.Windows.Count);
        Assert.Equal(RailStationWindow.Kind, ui.Windows[0].Kind);

        Assert.True(game.HandleAction("toolRailStation", false)); // Pressing the button again puts the tool away.
        Assert.Null(game.Tools.Active);
        Assert.Equal(0, ui.Windows.Count);

        Assert.True(game.HandleAction("toolRailStation", false)); // Selecting it opens the window again.
        Assert.Equal(1, ui.Windows.Count);
        ui.Windows.Close(ui.Windows[0]); // Closing the window leaves the tool: its button no longer lights up.
        Assert.Null(game.Tools.Active);
        RailToolOptions.Reset();
    }

    [Fact]
    public void RotatePlacement_IsBoundToAFreeKey()
    {
        var bindings = new KeyBindings(KeyBindings.LoadDefinitions());

        Assert.True(bindings.TryGetAction(Key.P, false, out var action));
        Assert.Equal("rotatePlacement", action);
        Assert.Null(bindings.FindConflict(new KeyChord(Key.P, false), "rotatePlacement"));

        // R stays the road tool (the playtest note).
        Assert.True(bindings.TryGetAction(Key.R, false, out action));
        Assert.Equal("toolRoad", action);
    }
}
