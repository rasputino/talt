using System.Numerics;
using Talt.Client.Construction;
using Talt.Client.Localization;
using Talt.Client.Picking;
using Talt.Client.Rendering;
using Talt.Client.Screens;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Construction;
using Talt.Core.Stations;
using Talt.Core.Voxels;

namespace Talt.Client.Tests.Screens;

/// <summary>Feature 010 client parts: station tools, catchment preview, placeholders, picking and the window.</summary>
public class StationClientTests
{
    private static readonly Lazy<(GameSession Session, int StationId)> Game = new(() =>
    {
        var session = new GameSession(
            GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 7, SeedStations: 4)),
            new SessionOptions(),
            fastForwardUnlocked: true);
        session.Simulation.ProcessPendingCommands();
        var stations = session.Simulation.Stations!;
        Assert.True(stations.Count > 0);
        return (session, stations.IdAt(0));
    });

    [Fact]
    public void StationTools_PlanLikeTheirCommands()
    {
        var (session, _) = Game.Value;
        var state = session.Construction;
        var candidate = FindBayTile(state);
        foreach (var tool in new[] { ConstructionTool.BusStop, ConstructionTool.TruckStop })
        {
            var preview = new ConstructionPlan();
            tool.Plan(new ConstructionPlanner(), state, state.Player.Id, candidate, candidate, preview);
            var command = tool.Command(state, state.Player.Id, candidate, candidate);
            var planned = new ConstructionPlan();
            var result = command.Preview(state, new ConstructionPlanner(), planned);
            Assert.True(result.Succeeded, result.ReasonCode);
            Assert.Equal(preview.Cost, planned.Cost);
            Assert.Equal(preview.Changes.ToArray(), planned.Changes.ToArray());
            Assert.IsType<BuildStationCommand>(command);
        }

        Assert.True(ConstructionTool.All.Count(t => t.IsStation) == 3);
    }

    [Fact]
    public void EveryToolAndOptionButton_HasAnIcon()
    {
        // Regression (hand test 2026-11-25): the station icons were outside the "icons" object and the HUD crashed.
        var icons = Talt.Client.Tests.Ui.UiTestKit.Icons;
        foreach (var tool in ConstructionTool.All)
        {
            Assert.True(icons.Contains(tool.Id), tool.Id);
        }

        Assert.True(icons.Contains("warehouseSize"));
        Assert.True(icons.Contains("roadType"));
    }

    [Fact]
    public void WarehouseSizeOption_CyclesAndTravelsInTheCommand()
    {
        var (session, _) = Game.Value;
        var rules = session.Simulation.Stations!.Rules;
        StationToolOptions.Reset();
        Assert.Equal("small", StationToolOptions.SizeId(rules));
        StationToolOptions.Cycle(rules);
        var command = Assert.IsType<BuildWarehouseCommand>(ConstructionTool.Warehouse.Command(session.Construction, 0, (5, 5), (5, 5)));
        Assert.Equal("medium", command.Size);
        StationToolOptions.Reset();
    }

    [Fact]
    public void CatchmentPreview_CoversTheRadiusAndListsCargo()
    {
        var (session, _) = Game.Value;
        var state = session.Construction;
        var stations = session.Simulation.Stations!;
        var (x, z) = FindBayTile(state);
        var preview = new CatchmentPreview();
        stations.PreviewCatchment(state.Player.Id, warehouse: false, stations.Rules.FindPiece("bus-bay"), x, z, preview);
        Assert.True(preview.Tiles.Count >= 4 * 4);
        Assert.True(preview.Tiles.Count <= 7 * 7 + 200); // 7 × 7 alone, more when it joins a station.
        foreach (var language in Strings.SupportedLanguages)
        {
            var s = Strings.Load(language);
            Assert.DoesNotContain("[", StationWindow.CargoList(s, session.Simulation.Content, preview.Receives | preview.Accepts), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TerminalTools_PreviewTheWholeStationCatchment()
    {
        // Regression: placing a dock showed only its tile, never the area of influence it would cover.
        var (session, _) = Game.Value;
        var state = session.Construction;
        var stations = session.Simulation.Stations!;
        var plan = new ConstructionPlan();
        var preview = new CatchmentPreview();

        plan.Area = new TileRect(60, 60, 60, 60);
        plan.HasArea = true;
        Assert.True(ToolCatchment.TryPreview(ConstructionTool.All.Single(t => t.Id == "dock"), state, stations, plan, preview));
        var dock = stations.Rules.Pieces[stations.Rules.FindPiece(StationPieceKind.Dock, StationPieceForm.Terminal)];
        Assert.Equal((1 + (2 * dock.CatchmentRadius)) * (1 + (2 * dock.CatchmentRadius)), preview.Tiles.Count);
        Assert.Equal(-1, preview.JoinStationId);
        Assert.True(dock.CategoryMask > 0);

        plan.Area = new TileRect(100, 100, 104, 102);
        Assert.True(ToolCatchment.TryPreview(ConstructionTool.All.Single(t => t.Id == "smallAirport"), state, stations, plan, preview));
        var airport = stations.Rules.Pieces[stations.Rules.FindPiece(StationPieceKind.Airport, StationPieceForm.Terminal)];
        Assert.Equal((5 + (2 * airport.CatchmentRadius)) * (3 + (2 * airport.CatchmentRadius)), preview.Tiles.Count);

        // Canals and locks are terminal tools too, but they build no station.
        Assert.False(ConstructionTool.All.Single(t => t.Id == "canal").IsStationTerminal);
        Assert.False(ConstructionTool.All.Single(t => t.Id == "lock").IsStationTerminal);
    }

    [Fact]
    public void Placeholders_HaveBoxesForEveryPiece()
    {
        var (session, _) = Game.Value;
        var stations = session.Simulation.Stations!;
        var boxes = new IndustryInstance[StationPlaceholders.BoxCount(stations)];
        var written = StationPlaceholders.Build(stations, session.Construction, session.Game.Map, boxes, 0);
        Assert.InRange(written, stations.PieceCount, boxes.Length);
        Assert.All(boxes.Take(written), b => Assert.True(b.Extent.X > 0 && b.Extent.Y > 0 && b.Extent.Z > 0));
    }

    [Theory]
    [InlineData(Talt.Core.Roads.Dir8.N, true)]  // Drive-through stop along Z.
    [InlineData(Talt.Core.Roads.Dir8.S, true)]  // Rail platform along Z (axis 1).
    [InlineData(Talt.Core.Roads.Dir8.E, false)]
    public void Placeholders_ShelterAxisFollowsTheTrack(int direction, bool northSouth) =>
        Assert.Equal(northSouth, StationPlaceholders.RunsNorthSouth(direction));

    [Fact]
    public void RayFromAbove_PicksTheStation()
    {
        var (session, id) = Game.Value;
        var stations = session.Simulation.Stations!;
        var tile = stations.TilesAt(stations.SlotOf(id))[0];
        var map = session.Game.Map;
        var x = tile % map.Width;
        var z = tile / map.Width;
        var context = new PickContext { Heightmap = session.Heightmap, World = session.World, Stations = stations, Roads = session.Construction.Roads };
        var ray = new Ray(new Vector3(x + 0.5f, map.HeightAt(x, z) + 30f, z + 0.5f), -Vector3.UnitY);

        var result = new MapPicker().Pick(ray, context);

        Assert.Equal(PickKind.Station, result.Kind);
        Assert.Equal(id, result.StationId);
        Assert.Equal($"station:{id}", result.Key);
    }

    [Fact]
    public void StationWindow_ShowsNameAndFigures_InBothLanguages()
    {
        var (session, id) = Game.Value;
        var stations = session.Simulation.Stations!;
        var pick = new PickResult(PickKind.Station, 0, 0, 0, VoxelMaterial.Air, -1, -1, default, default, 1, StationId: id);
        var window = ObjectInfoWindow.Create(pick, session);
        Assert.Equal($"station:{id}", window.Key);
        Assert.IsType<ScrollArea>(window.Content);
        foreach (var language in Strings.SupportedLanguages)
        {
            var s = Strings.Load(language);
            var name = StationWindow.Name(s, stations, session.Simulation.Towns, id);
            Assert.DoesNotContain("[", name, StringComparison.Ordinal);
            var (town, _, _, _) = stations.NameAt(stations.SlotOf(id));
            if (town >= 0)
            {
                Assert.Contains(session.Simulation.Towns!.NameOf(town), name, StringComparison.Ordinal);
            }

            Assert.DoesNotContain("[", StationWindow.Kind(s, stations, id), StringComparison.Ordinal);
            Assert.DoesNotContain("[", StationWindow.Group(s, stations, id), StringComparison.Ordinal);
            Assert.DoesNotContain("[", StationWindow.CargoTable(s, stations, id), StringComparison.Ordinal);
        }

        session.ToggleCatchment(id);
        Assert.Equal(id, session.CatchmentStationId);
        session.ToggleCatchment(id);
        Assert.Equal(-1, session.CatchmentStationId);
    }

    [Fact]
    public void StationLabels_DrawTheNamesOfTheStationsInView()
    {
        var (session, id) = Game.Value;
        var stations = session.Simulation.Stations!;
        stations.TryGetCentre(id, out var cx, out var cz);
        var labels = new StationLabels(stations, session.Simulation.Towns, session.Heightmap, -1);
        var ui = Talt.Client.Tests.Ui.UiTestKit.CreateContext();
        var viewport = ui.ViewportSize;
        var camera = new OrbitCamera
        {
            Target = new Vector3(cx + 0.5f, session.Heightmap.Get(cx, cz), cz + 0.5f),
            Distance = 80,
        };
        labels.Update(camera.ViewProjection(viewport.X / viewport.Y), viewport, camera.Position, camera.Distance * 2.5f);
        labels.Measure(ui, viewport);
        labels.Arrange(ui, new RectF(0, 0, viewport.X, viewport.Y));
        var draw = new UiDrawList();
        draw.Begin(viewport.X, viewport.Y);
        labels.Draw(ui, draw);
        draw.End();

        Assert.True(labels.PlacedCount > 0);
        Assert.True(draw.QuadCount > 0);

        labels.ShowNames = false;
        labels.ShowCargo = false;
        labels.Measure(ui, viewport);
        labels.Arrange(ui, new RectF(0, 0, viewport.X, viewport.Y));
        draw.Begin(viewport.X, viewport.Y);
        labels.Draw(ui, draw);
        draw.End();
        Assert.Equal(0, labels.PlacedCount);
    }

    [Fact]
    public void StationLabels_ShowOneExistingIconPerStationKind()
    {
        var (session, _) = Game.Value;
        var stations = session.Simulation.Stations!;
        var ui = Talt.Client.Tests.Ui.UiTestKit.CreateContext();
        for (var bit = 0; bit <= Enum.GetValues<StationPieceKind>().Length; bit++)
        {
            Assert.True(ui.Icons.Contains(StationLabels.IconName(bit)), StationLabels.IconName(bit));
        }

        for (var slot = 0; slot < stations.Count; slot++)
        {
            Assert.NotEqual(0, StationLabels.IconKinds(stations, slot));
        }
    }

    [Fact]
    public void StationLabels_SummariseTheCargoWaitingInBothLanguages()
    {
        // The debug service marks the seeded stations served, so town and industry cargo reaches them.
        var session = new GameSession(
            GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 7, SeedStations: 8,
                Stations: new StationSettings(1))),
            new SessionOptions(), fastForwardUnlocked: true);
        session.Simulation.ProcessPendingCommands();
        for (var tick = 0; tick < 15 * Talt.Core.Simulation.GameClock.TicksPerDay; tick++)
        {
            session.Simulation.Tick(false);
        }

        var stations = session.Simulation.Stations!;
        var labels = new StationLabels(stations, session.Simulation.Towns, session.Heightmap, -1);
        foreach (var language in Strings.SupportedLanguages)
        {
            var s = Strings.Load(language);
            var id = -1;
            var cargo = -1;
            for (var slot = 0; slot < stations.Count && id < 0; slot++)
            {
                var candidate = stations.IdAt(slot);
                var group = stations.GroupOf(candidate);
                if (group < 0 || stations.GroupKeyAt(group) != candidate)
                {
                    continue;
                }

                for (var c = 0; c < stations.Content.CargoCount; c++)
                {
                    if (stations.WaitingAt(candidate, c) > 0)
                    {
                        id = candidate;
                        cargo = c;
                        break;
                    }
                }
            }

            Assert.True(id >= 0, "the seeded stations should have waiting cargo");
            var line = labels.CargoLine(s, id);
            Assert.NotNull(line);
            Assert.DoesNotContain("[", line, StringComparison.Ordinal);
            Assert.Contains(s.Get(stations.Content.Cargo(cargo).NameKey), line, StringComparison.Ordinal);
            Assert.Matches("\\d", line);
        }
    }

    private static (int X, int Z) FindBayTile(ConstructionState state)
    {
        var plan = new ConstructionPlan();
        var bay = state.Stations!.Rules.FindPiece("bus-bay");
        for (var z = 0; z < state.Map.Depth; z++)
        {
            for (var x = 0; x < state.Map.Width; x++)
            {
                if (state.Stations.JoinTarget(state.Player.Id, x, z) != -1)
                {
                    continue;
                }

                StationPlanner.PlanPiece(state, state.Player.Id, bay, x, z, plan);
                if (plan.IsValid)
                {
                    return (x, z);
                }
            }
        }

        throw new InvalidOperationException("No free bay tile.");
    }
}
