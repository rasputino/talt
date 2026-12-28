using System.Numerics;
using Talt.Client.Localization;
using Talt.Client.Picking;
using Talt.Client.Rendering;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Rails;
using Talt.Core.Vehicles;

namespace Talt.Client.Tests.Screens;

/// <summary>Name plates of road and rail depots: names, drawing, clicks and the layer toggle.</summary>
public class DepotLabelsTests
{
    private static GameSession Start() => new(
        GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 3, StartYear: 1985, SeedTrains: 1)),
        new SessionOptions(), fastForwardUnlocked: true);

    [Fact]
    public void Names_UseTheNearestTownAndAddTheIdOnlyWhenShared()
    {
        var towns = Start().Simulation.Towns!;
        const int width = 256;
        var (x, z) = towns.CentreOf(0);
        var tile = (z * width) + x;
        var road = new DepotRegistry();
        var rail = new RailDepotRegistry();
        var first = road.Add(1, tile, 0);
        var train = rail.Add(1, tile, 0);
        road.Add(2, tile + 1, 0); // Another company's depot does not count.
        foreach (var language in Strings.SupportedLanguages)
        {
            var s = Strings.Load(language);
            Assert.Equal(s.Format("depot.name", ("town", towns.NameOf(0))), DepotNames.Road(s, road, towns, width, first));
            Assert.Equal(s.Format("railDepot.name", ("town", towns.NameOf(0))), DepotNames.Rail(s, rail, towns, width, train));
        }

        var en = Strings.Load("en");
        var alone = DepotNames.Road(en, road, towns, width, first);
        var second = road.Add(1, tile + 2, 0);
        Assert.Equal($"{alone} {first}", DepotNames.Road(en, road, towns, width, first));
        Assert.Equal($"{alone} {second}", DepotNames.Road(en, road, towns, width, second));

        road.Remove(first);
        Assert.Equal(alone, DepotNames.Road(en, road, towns, width, second));
        Assert.Equal(en.Get("depot.title"), DepotNames.Road(en, road, towns, width, first));
        Assert.Contains(en.Get("station.name.noTown"), DepotNames.Road(en, road, null, width, second), StringComparison.Ordinal);
    }

    [Fact]
    public void Plates_AreDrawnForTheOwnersDepotsAndFoundUnderTheCursor()
    {
        var session = Start();
        var (x, z) = session.Simulation.Towns!.CentreOf(0);
        var map = session.Construction.Map;
        var road = new DepotRegistry();
        var rail = new RailDepotRegistry();
        var roadId = road.Add(1, map.Index(x, z), 0);
        var ui = UiTestKit.CreateContext();
        Assert.True(ui.Icons.Contains("depot"));
        Assert.True(ui.Icons.Contains("railDepot"));

        var labels = new DepotLabels(road, rail, session.Simulation.Towns, session.Heightmap, map.Width, 1);
        Draw(labels, ui, session, x, z);
        Assert.Equal(1, labels.PlacedCount);
        Assert.Equal((false, roadId), Under(labels, ui));

        // A rail depot on the same spot would cover the first plate; alone, it is drawn.
        var railId = rail.Add(1, map.Index(x, z), 0);
        Draw(labels, ui, session, x, z);
        Assert.Equal(1, labels.PlacedCount);
        road.Remove(roadId);
        Draw(labels, ui, session, x, z);
        Assert.Equal((true, railId), Under(labels, ui));

        labels.ShowNames = false;
        Draw(labels, ui, session, x, z);
        Assert.Equal(0, labels.PlacedCount);
        Assert.Null(Under(labels, ui));

        var otherCompany = new DepotLabels(road, rail, session.Simulation.Towns, session.Heightmap, map.Width, 2);
        Draw(otherCompany, ui, session, x, z);
        Assert.Equal(0, otherCompany.PlacedCount);
    }

    [Fact]
    public void Plates_YieldToStationPlates()
    {
        var session = new GameSession(
            GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 7, SeedStations: 4)),
            new SessionOptions(), fastForwardUnlocked: true);
        session.Simulation.ProcessPendingCommands();
        var stations = session.Simulation.Stations!;
        stations.TryGetCentre(stations.IdAt(0), out var x, out var z);
        var map = session.Construction.Map;
        var road = new DepotRegistry();
        road.Add(1, map.Index(x, z), 0);
        var ui = UiTestKit.CreateContext();
        var stationLabels = new StationLabels(stations, session.Simulation.Towns, session.Heightmap, -1);
        var labels = new DepotLabels(road, new RailDepotRegistry(), session.Simulation.Towns, session.Heightmap, map.Width, 1,
            stationLabels: stationLabels);

        Draw(labels, ui, session, x, z);
        Assert.Equal(1, labels.PlacedCount);

        var (camera, viewport) = Look(ui, session, x, z);
        stationLabels.Update(camera.ViewProjection(viewport.X / viewport.Y), viewport, camera.Position, camera.Distance * 2.5f);
        DrawWidget(stationLabels, ui);
        Assert.True(stationLabels.PlacedCount > 0);
        Draw(labels, ui, session, x, z);
        Assert.Equal(0, labels.PlacedCount);
    }

    [Fact]
    public void RailDepotPlate_OpensTheDepotNamedInItsTitle_AndTheLayerButtonHidesNames()
    {
        var session = Start();
        session.Simulation.ProcessPendingCommands();
        for (var i = 0; i < 400; i++)
        {
            session.Simulation.Tick(); // The seeded depot is built by queued commands.
        }

        var depots = session.Construction.RailDepots;
        Assert.True(depots.Count > 0);
        var id = depots.IdAt(0);
        var ui = UiTestKit.CreateContext();
        var screen = new InGameScreen(new FakeHost(ui), session, new OrbitCamera(), _ => false);
        ui.Screen = screen.Root;
        ui.Layout();

        var map = session.Construction.Map;
        screen.Select(new PickResult(PickKind.RailDepot, depots.TileAt(0) % map.Width, depots.TileAt(0) / map.Width, 0,
            Talt.Core.Voxels.VoxelMaterial.Air, -1, -1, default, default, 0f, StationId: id));
        var window = ui.Windows.FindByKey($"railDepot:{id}");
        Assert.NotNull(window);
        Assert.Equal(DepotNames.Rail(ui.Strings, depots, session.Simulation.Towns, map.Width, id), window.Title.Resolve(ui));

        var labels = UiTestKit.Walk(screen.Root).OfType<DepotLabels>().Single();
        Assert.True(labels.ShowNames);
        UiTestKit.Walk(screen.Root).OfType<Button>().Single(b => b.Text?.Key == "map.depots").Click();
        Assert.False(labels.ShowNames);
    }

    private static (bool Rail, int Id)? Under(DepotLabels labels, UiContext ui)
    {
        // The plate stands just above the projected anchor, so scan the column through the middle of the screen.
        for (var y = 0f; y < ui.ViewportSize.Y; y += 4f)
        {
            if (labels.TryGetUnder(new Vector2(ui.ViewportSize.X / 2f, y), out var rail, out var id))
            {
                return (rail, id);
            }
        }

        return null;
    }

    private static (OrbitCamera Camera, Vector2 Viewport) Look(UiContext ui, GameSession session, int x, int z) =>
        (new OrbitCamera { Target = new Vector3(x + 0.5f, session.Heightmap.Get(x, z), z + 0.5f), Distance = 80 }, ui.ViewportSize);

    private static void Draw(DepotLabels labels, UiContext ui, GameSession session, int x, int z)
    {
        var (camera, viewport) = Look(ui, session, x, z);
        labels.Update(camera.ViewProjection(viewport.X / viewport.Y), viewport, camera.Position, camera.Distance * 2.5f);
        DrawWidget(labels, ui);
    }

    private static void DrawWidget(Widget widget, UiContext ui)
    {
        var viewport = ui.ViewportSize;
        widget.Measure(ui, viewport);
        widget.Arrange(ui, new RectF(0, 0, viewport.X, viewport.Y));
        var draw = new UiDrawList();
        draw.Begin(viewport.X, viewport.Y);
        widget.Draw(ui, draw);
        draw.End();
    }
}
