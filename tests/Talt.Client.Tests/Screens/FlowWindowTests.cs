using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Core.Content;

namespace Talt.Client.Tests.Screens;

public class FlowWindowTests
{
    [Fact]
    public void FlowAction_OpensTheWindowInAGame()
    {
        var game = GameSetup.Create(new NewGameOptions(ChunksPerSide: 4, VehicleCount: 0, Seed: 3));
        var session = new GameSession(game, new SessionOptions(), fastForwardUnlocked: true);
        var ui = UiTestKit.CreateContext("en");
        var screen = new InGameScreen(new FakeHost(ui), session, new Talt.Client.Rendering.OrbitCamera(), _ => false);

        Assert.True(screen.HandleAction("flow", false));
        Assert.Equal(FlowWindow.Kind, ui.Windows.Front?.Kind);
    }

    [Fact]
    public void FlowWindow_IsASingleProductionFlowWindow()
    {
        var window = FlowWindow.Create(GameContent.Default);

        Assert.Equal("flow", window.Kind);
        Assert.Equal("flow", window.Key);
        Assert.True(window.SingleInstance);
        Assert.Equal("flow.title", window.Title.Key);
        Assert.NotNull(window.Content);
    }

    [Fact]
    public void FlowWindow_DrawsTheDiagramOnEveryFrame()
    {
        var ui = UiTestKit.CreateContext("en");
        var window = FlowWindow.Create(GameContent.Default);
        ui.Windows.Open(window);
        var list = new UiDrawList();

        UiTestKit.Frame(ui, list);
        Assert.True(list.QuadCount > 50, $"only {list.QuadCount} quads");

        UiTestKit.Frame(ui, list);
        Assert.True(list.QuadCount > 50, $"only {list.QuadCount} quads on the second frame");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void FlowWindow_LaysOutInBothLanguages(string language)
    {
        var ui = UiTestKit.CreateContext(language);
        var window = FlowWindow.Create(GameContent.Default);
        ui.Windows.Open(window);

        UiTestKit.Frame(ui);

        Assert.True(window.DesiredSize.X > 0);
        Assert.True(window.DesiredSize.Y > 0);
    }
}
