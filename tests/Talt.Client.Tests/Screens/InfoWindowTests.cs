using Talt.Client.Localization;
using Talt.Client.Picking;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Rails;
using Talt.Core.Stations;
using Talt.Tests.Support;
using Talt.Core.Voxels;

namespace Talt.Client.Tests.Screens;

/// <summary>The graphical info windows: cargo icons, gauges, the load bar by destination and the line's stop strip.</summary>
public class InfoWindowTests
{
    // One seeder per game: each predicts the ids of what it builds from the registries, so they cannot be combined. Seed 2 gets
    // vehicles and trains on an 8-chunk map (some seeds place no connected bays).
    private static readonly Lazy<GameSession> Game = new(() => Start(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 2, SeedVehicles: 4)));

    private static readonly Lazy<GameSession> RailGame = new(() =>
    {
        // Seeded trains wait in their depots: start them so they run on their lines.
        var session = Start(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 3, SeedTrains: 2));
        var trains = session.Simulation.Trains!;
        for (var i = 0; i < trains.Count; i++)
        {
            session.Submit(new StartTrainCommand(session.Construction.Player.Id, trains.TrainAt(i).Id, true));
        }

        for (var i = 0; i < 400; i++)
        {
            session.Simulation.Tick();
        }

        return session;
    });

    private static GameSession Start(NewGameOptions options)
    {
        var session = new GameSession(
            GameSetup.Create(options),
            new SessionOptions(),
            fastForwardUnlocked: true);
        session.Simulation.ProcessPendingCommands();
        for (var i = 0; i < 400; i++)
        {
            session.Simulation.Tick();
        }

        return session;
    }

    [Fact]
    public void EveryCargo_HasAnIcon()
    {
        var content = Game.Value.Simulation.Content;
        for (var c = 0; c < content.CargoCount; c++)
        {
            Assert.True(UiTestKit.Icons.Contains(CargoBadge.IconName(content.Cargo(c).Id)), content.Cargo(c).Id);
        }
    }

    [Fact]
    public void Ramp_GoesFromNegativeThroughWarningToPositive()
    {
        var theme = Theme.Load();
        Assert.Equal(theme.Negative, MeterColors.Ramp(theme, 0f));
        Assert.Equal(theme.Warning, MeterColors.Ramp(theme, 0.5f));
        Assert.Equal(theme.Positive, MeterColors.Ramp(theme, 1f));
        Assert.Equal(theme.Positive, MeterColors.Ramp(theme, 7f));
        Assert.Equal(MeterColors.FromRgb(0x2E77C8), UiColor.FromBytes(0x2E, 0x77, 0xC8, 255));
    }

    [Theory]
    [InlineData(0, 3, true, 0f)]
    [InlineData(2, 3, true, 2f)]
    [InlineData(2, 3, false, 1.5f)]
    [InlineData(0, 3, false, 2.5f)] // Driving back from the last stop to the first.
    [InlineData(4, 3, true, 1f)]
    public void StopStrip_PlacesVehiclesOnOrBetweenStops(int stopIndex, int stops, bool atStop, float expected) =>
        Assert.Equal(expected, StopStrip.Position(stopIndex, stops, atStop));

    [Fact]
    public void HoldSegments_SumsByDestination_LargestFirst()
    {
        var hold = new CargoHold();
        hold.Add(new HeldCargo(0, 5, 0, 0, Destination: 3, 0));
        hold.Add(new HeldCargo(0, 9, 0, 0, Destination: 1, 0));
        hold.Add(new HeldCargo(0, 2, 0, 0, Destination: 3, 0));
        hold.Add(new HeldCargo(0, 4, 0, 0, Destination: -1, 0));
        for (var town = 10; town < 10 + HoldSegments.MaxDestinations; town++)
        {
            hold.Add(new HeldCargo(0, 1, 0, 0, Destination: town, 0));
        }

        var segments = new HoldSegments(() => 1, () => 1, _ => hold, UiColor.White).Refresh();

        Assert.Equal(26, segments.Total);
        Assert.Equal(HoldSegments.MaxDestinations, segments.DestinationCount);
        Assert.Equal((1, 9), (segments.TownAt(0), segments.AmountAt(0)));
        Assert.Equal((3, 7), (segments.TownAt(1), segments.AmountAt(1)));
        Assert.Equal((10, 1), (segments.TownAt(2), segments.AmountAt(2)));
        Assert.Equal(2, segments.OtherAmount); // Towns 14 and 15.
        Assert.Equal(4, segments.UndirectedAmount);
        var sum = 0;
        for (var i = 0; i < segments.SegmentCount; i++)
        {
            sum += segments.Segment(i).Amount;
        }

        Assert.Equal(segments.Total, sum);
        foreach (var language in Strings.SupportedLanguages)
        {
            var text = VehicleGauges.Destinations(Strings.Load(language), null, segments);
            Assert.DoesNotContain("[", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ClippedLabel_DoesNotAllocate()
    {
        // Regression: the ellipsis of a cut text was a span literal that allocated on every frame (the info windows'
        // narrow label column cuts long town names).
        var ui = UiTestKit.CreateContext();
        ui.Screen = new Label(TextRef.Dynamic(() => 0, _ => "A very long town name that does not fit")) { Width = 40 };
        AssertSteady(ui);
    }

    [Fact]
    public void StationAndTownWindows_HaveGauges_AndSteadyFramesDoNotAllocate()
    {
        var session = Game.Value;
        var stations = session.Simulation.Stations!;
        var ui = UiTestKit.CreateContext();
        var station = ObjectInfoWindow.Create(new PickResult(PickKind.Station, 0, 0, 0, VoxelMaterial.Air, -1, -1, default, default, 1, StationId: stations.IdAt(0)), session);
        var town = ObjectInfoWindow.Create(new PickResult(PickKind.Town, 0, 0, 0, VoxelMaterial.Air, -1, -1, default, default, 1, TownId: 0), session);
        ui.Windows.Open(station);
        ui.Windows.Open(town);
        AssertSteady(ui);

        Assert.Single(UiTestKit.Walk(town.Content!).OfType<BarChart>());
        Assert.Single(UiTestKit.Walk(station.Content!).OfType<BarChart>());
        Assert.True(UiTestKit.Walk(town.Content!).OfType<Meter>().Count(m => m.Visible) >= 4); // Passengers, mail, rating, growth.
        Assert.Contains(UiTestKit.Walk(station.Content!), w => w is CargoBadge { Visible: true });
    }

    [Fact]
    public void VehicleTrainAndLineWindows_DrawTheirGauges_WithoutSteadyAllocations()
    {
        var session = Game.Value;
        var fake = new FakeVehicleUi(session);
        var vehicles = session.RoadVehicles!;
        Assert.True(vehicles.Count > 0, $"vehicles {vehicles.Count}, trains {session.Simulation.Trains?.Count}, lines {vehicles.Lines.Count}");
        var vehicleId = vehicles.IdAt(0);
        var lineId = vehicles.LineAt(0);
        Assert.True(lineId >= 0);

        var ui = UiTestKit.CreateContext("es");
        var vehicle = VehicleWindow.Create(fake, vehicleId);
        var line = LineWindow.Create(fake, lineId);
        ui.Windows.Open(vehicle);
        ui.Windows.Open(line);
        AssertSteady(ui);
        Assert.Contains(UiTestKit.Walk(vehicle.Content!), w => w is SegmentBar { Visible: true });
        var strip = Assert.Single(UiTestKit.Walk(line.Content!).OfType<StopStrip>());
        Assert.True(strip.Visible);
        Assert.All(strip.MarkerPositions, p => Assert.InRange(p, 0f, vehicles.Lines.StopCount(lineId)));
    }

    [Fact]
    public void TrainWindowAndItsLine_DrawTheirGauges_WithoutSteadyAllocations()
    {
        var session = RailGame.Value;
        var trains = session.Simulation.Trains!;
        Assert.True(trains.Count > 0);
        var train = trains.TrainAt(0);
        Assert.True(train.Line >= 0);
        var fake = new FakeVehicleUi(session);
        var ui = UiTestKit.CreateContext();
        var window = ui.Windows.Open(TrainWindow.Create(fake, train.Id));
        var line = ui.Windows.Open(LineWindow.Create(fake, train.Line));
        AssertSteady(ui);

        Assert.Contains(UiTestKit.Walk(window.Content!), w => w is SegmentBar { Visible: true });
        var strip = Assert.Single(UiTestKit.Walk(line.Content!).OfType<StopStrip>());
        Assert.True(strip.MarkerPositions.Count > 0, $"{TrainSystem.StatusOf(train)} flags {train.Flags} mode {train.Mode}"); // Trains show on the strip of their line.
        var row = Assert.Single(UiTestKit.Walk(line.Content!).OfType<VirtualTable>()).GetChild(0);
        row.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default);
        row.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        Assert.Equal(train.Id, fake.OpenedTrain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FleetDirectoryActivatesTheVisibleVehicle(bool rail)
    {
        var session = rail ? RailGame.Value : Game.Value;
        var ui = UiTestKit.CreateContext("es");
        (bool Rail, int Id)? clicked = null;
        var window = ui.Windows.Open(LinesWindow.Create(new FakeVehicleUi(session), (mode, id) => clicked = (mode, id)));
        var tabs = Assert.IsType<TabControl>(window.Content);
        tabs.Select(1);
        var filters = UiTestKit.Walk(tabs).OfType<Dropdown>().ToArray();
        filters[0].OnSelected(rail ? 2 : 1);
        AssertSteady(ui);
        var table = Assert.Single(UiTestKit.Walk(tabs).OfType<VirtualTable>());
        var row = table.GetChild(0);
        Assert.True(row.Visible);
        Assert.True(row.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default));
        row.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        var expected = rail ? session.Simulation.Trains!.TrainAt(0).Id : session.RoadVehicles!.IdAt(0);
        Assert.Equal((rail, expected), clicked);
    }

    [Fact]
    public void VirtualTableReachesLastOfFiftyThousandRowsAndRejectsReboundClick()
    {
        const int count = 50_000;
        var ui = UiTestKit.CreateContext();
        var selected = -1L;
        var table = new VirtualTable([160], () => count, i => i, () => 0, (_, id, _) => id, id => selected = id);
        ui.Windows.Open(new UiWindow("test", TextRef.Of("lines.title")) { Content = table });
        AssertSteady(ui);
        Assert.Equal(10, table.ChildCount);
        var first = table.GetChild(0);
        first.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default);
        Assert.True(table.OnScroll(ui, -count));
        ui.Layout();
        first.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        Assert.Equal(-1L, selected);
        Assert.Equal(count - 10, table.FirstRow);
        var last = table.GetChild(9);
        last.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default);
        last.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        Assert.Equal(count - 1L, selected);
        var draw = new UiDrawList();
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            table.OnScroll(ui, 1);
            UiTestKit.Frame(ui, draw);
        }, 20, "scrolling a 50,000-row directory");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FleetRowCentersCameraAndOpensIndividualWindow(bool rail)
    {
        var session = rail ? RailGame.Value : Game.Value;
        var ui = UiTestKit.CreateContext();
        var camera = new Talt.Client.Rendering.OrbitCamera { Target = new System.Numerics.Vector3(-1) };
        var screen = new InGameScreen(new FakeHost(ui), session, camera, _ => false);
        ui.Screen = screen.Root;
        screen.OpenLines();
        var tabs = Assert.IsType<TabControl>(ui.Windows.Front!.Content);
        tabs.Select(1);
        ui.Layout();
        var row = Assert.Single(UiTestKit.Walk(tabs).OfType<VirtualTable>()).GetChild(0);
        row.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default);
        row.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        Assert.Equal(rail ? TrainWindow.Kind : VehicleWindow.Kind, ui.Windows.Front!.Kind);
        Assert.InRange(camera.Target.X, 0, session.Construction.Map.Width);
        Assert.InRange(camera.Target.Z, 0, session.Construction.Map.Depth);
    }

    [Fact]
    public void IntervalClicksWithinOneTickAccumulate()
    {
        var session = Start(new NewGameOptions(ChunksPerSide: 4, VehicleCount: 0, Seed: 2));
        var ui = UiTestKit.CreateContext();
        var lines = session.RoadVehicles!.Lines;
        var line = lines.Create(session.Construction.Player.Id, []);
        var window = ui.Windows.Open(LineWindow.Create(new FakeVehicleUi(session), line));
        var buttons = UiTestKit.Walk(window.Content!).OfType<Button>().ToArray();
        var more = Assert.Single(buttons, b => b.Text?.Key == "line.interval.more");
        var less = Assert.Single(buttons, b => b.Text?.Key == "line.interval.less");

        more.Click();
        more.Click();
        more.Click();
        less.Click();
        session.Simulation.Tick();
        Assert.Equal(2, lines.IntervalDays(line));

        more.Click();
        session.Simulation.Tick();
        Assert.Equal(3, lines.IntervalDays(line));
    }

    [Fact]
    public void LineDirectorySortsProfitAndRetainsEmptyLines()
    {
        var session = Start(new NewGameOptions(ChunksPerSide: 4, VehicleCount: 0, Seed: 2));
        var ui = UiTestKit.CreateContext();
        var owner = session.Construction.Player.Id;
        var lines = session.RoadVehicles!.Lines;
        var profit = lines.Create(owner, []);
        var loss = lines.Create(owner, []);
        lines.RecordProfit(profit, 100);
        lines.RecordProfit(loss, -200);
        var host = new FakeVehicleUi(session);
        var window = ui.Windows.Open(LinesWindow.Create(host, (_, _) => { }));
        var filters = UiTestKit.Walk(window.Content!).OfType<Dropdown>().ToArray();

        void ClickFirst()
        {
            ui.Layout();
            var row = UiTestKit.Walk(window.Content!).OfType<VirtualTable>().Single().GetChild(0);
            Assert.True(row.Visible);
            row.OnMouseDown(ui, Silk.NET.Input.MouseButton.Left, default);
            row.OnMouseUp(ui, Silk.NET.Input.MouseButton.Left, default, true);
        }

        filters[2].OnSelected(2);
        ClickFirst();
        Assert.Equal(loss, host.OpenedLine);
        filters[1].OnSelected(1);
        ClickFirst();
        Assert.Equal(profit, host.OpenedLine);

        filters[0].OnSelected(2);
        ui.Layout();
        var table = UiTestKit.Walk(window.Content!).OfType<VirtualTable>().Single();
        Assert.False(table.GetChild(0).Visible);
    }

    [Fact]
    public void DepotCatalogShowsSelectedVoxelModelWithoutFrameAllocations()
    {
        var session = RailGame.Value;
        session.UseModels(Talt.Client.Rendering.ModelLibrary.LoadShipped());
        var train = session.Simulation.Trains!.TrainAt(0);
        var ui = UiTestKit.CreateContext();
        var window = ui.Windows.Open(RailDepotWindow.Create(new FakeVehicleUi(session), train.HomeDepot));
        AssertSteady(ui);
        var widgets = UiTestKit.Walk(window.Content!).ToList();
        Assert.NotEmpty(widgets.OfType<CatalogTile>());
        var trains = session.Simulation.Trains!;
        var inside = Enumerable.Range(0, trains.Count).Select(trains.TrainAt).Where(t => t.Depot == train.HomeDepot).Sum(t => t.Parts.Count);
        Assert.Equal(inside, widgets.OfType<VehicleImage>().Count(i => i.Angle == Talt.Client.Rendering.ThumbnailAngle.Side));
        Assert.True(VehicleThumbnails.For(ui.Atlas).Count > 0);
    }

    [Fact]
    public void RailDepotGridBuildsATrainShownAsAStripOfPictures()
    {
        var session = Start(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 3, StartYear: 1985, SeedTrains: 1));
        session.UseModels(Talt.Client.Rendering.ModelLibrary.LoadShipped());
        var trains = session.Simulation.Trains!;
        var depot = trains.TrainAt(0).HomeDepot;
        var ui = UiTestKit.CreateContext();
        var window = ui.Windows.Open(RailDepotWindow.Create(new FakeVehicleUi(session), depot));
        UiTestKit.Frame(ui);
        List<VehicleImage> Strip() => UiTestKit.Walk(window.Content!).OfType<VehicleImage>().Where(i => i.Angle == Talt.Client.Rendering.ThumbnailAngle.Side).ToList();
        Button Find(string key) => UiTestKit.Walk(window.Content!).OfType<Button>().First(b => b.Visible && b.Text?.Resolve(ui) == ui.Strings.Get(key));
        void Step()
        {
            session.Simulation.Tick();
            for (var i = 0; i < 25; i++)
            {
                session.Simulation.Tick(); // The depot list refreshes once a simulated second.
            }

            UiTestKit.Frame(ui);
        }

        var before = Strip().Count;

        // Locomotives tab (default): the first tile is selected; "New train" buys it into the depot.
        var locomotives = UiTestKit.Walk(window.Content!).OfType<CatalogTile>().ToList();
        Assert.NotEmpty(locomotives);
        Find("railDepot.newTrain").Click();
        Step();
        Assert.Equal(before + 1, Strip().Count);
        var bought = Enumerable.Range(0, trains.Count).Select(trains.TrainAt).Last(t => t.Depot == depot);

        // Select the new train, then a wagon from the wagons tab is added to it.
        UiTestKit.Walk(window.Content!).OfType<Button>().Single(b => b.Text?.Resolve(ui) == TrainTexts.Name(ui.Strings, trains, bought.Id)).Click();
        Find("railDepot.tab.wagons").Click();
        UiTestKit.Frame(ui);
        UiTestKit.Walk(window.Content!).OfType<CatalogTile>().First().OnClick();
        UiTestKit.Frame(ui);
        Find("railDepot.addToTrain").Click();
        Step();
        Assert.Equal(2, bought.Parts.Count);
        Assert.Equal(before + 2, Strip().Count);

        // Click the wagon's picture, then "Remove vehicle" sells that part.
        Strip().Last().OnClick!();
        UiTestKit.Frame(ui);
        Find("railDepot.removePart").Click();
        Step();
        Assert.Single(bought.Parts);
        Assert.Equal(before + 1, Strip().Count);
        AssertSteady(ui);
    }

    [Fact]
    public void ChoosingClearviewRevealsTimingInTheOpenDepot()
    {
        var session = Start(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 3, StartYear: 1985, SeedTrains: 2));
        var ui = UiTestKit.CreateContext("es");
        var depot = session.Simulation.Trains!.TrainAt(0).HomeDepot;
        var window = ui.Windows.Open(RailDepotWindow.Create(new FakeVehicleUi(session), depot));
        UiTestKit.Frame(ui);
        UiTestKit.Walk(window.Content!).OfType<Button>().Single(b => b.Text?.Resolve(ui) == ui.Strings.Get("railDepot.tab.wagons")).Click();
        UiTestKit.Frame(ui);
        UiTestKit.Walk(window.Content!).OfType<CatalogTile>().Single(t => t.Name.Resolve(ui) == ui.Strings.Get("rail.model.wagon-coach")).OnClick();
        UiTestKit.Frame(ui);
        var target = UiTestKit.Walk(window.Content!).OfType<Dropdown>().Single(d => d.Choices.Any(c => Equals(c.Value, "wagon-clearview")));
        var timing = UiTestKit.Walk(window.Content!).OfType<Checkbox>().Single(c => c.Text.Resolve(ui) == ui.Strings.Get("catalog.defer"));
        Assert.False(timing.Visible);
        target.OnSelected(target.Choices.ToList().FindIndex(c => Equals(c.Value, "wagon-clearview")));
        session.Simulation.Tick();
        UiTestKit.Frame(ui);
        Assert.True(timing.Visible);
        Assert.False(timing.IsChecked());
        timing.OnChanged(true);
        session.Simulation.Tick();
        Assert.True(timing.IsChecked());
        target.OnSelected(0);
        session.Simulation.Tick();
        UiTestKit.Frame(ui);
        Assert.False(timing.Visible);
    }

    [Fact]
    public void PortCatalogBuysFerryWithMailAndOpensTheSelectedVehicle()
    {
        var session = new GameSession(GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: 2)),
            new SessionOptions(), true);
        var state = session.Construction;
        var map = session.Game.Map;
        var quote = new Talt.Core.Construction.ConstructionPlan();
        var tile = -1;
        for (var z = 0; z < map.Depth && tile < 0; z++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                Talt.Core.Intermodal.TerminalPlanner.PlanBuild(state, state.Player.Id, Talt.Core.Intermodal.TerminalKind.Dock, x, z, x, z, quote);
                if (quote.IsValid)
                {
                    tile = map.Index(x, z);
                    break;
                }
            }
        }
        Assert.True(tile >= 0);
        var tool = Talt.Client.Construction.ConstructionTool.All.Single(t => t.Id == "dock");
        var location = (tile % map.Width, tile / map.Width);
        session.Submit(tool.Command(state, state.Player.Id, location, location));
        session.Simulation.Tick();
        var dock = Assert.Single(state.Terminals.Facilities);
        Assert.Equal(Talt.Core.Intermodal.TerminalKind.Dock, dock.Kind);

        session.UseModels(Talt.Client.Rendering.ModelLibrary.LoadShipped());
        var ui = UiTestKit.CreateContext("es");
        var host = new FakeVehicleUi(session);
        var pick = new PickResult(PickKind.Station, location.Item1, location.Item2, 0, VoxelMaterial.Air,
            -1, -1, default, default, 1, StationId: dock.StationId);
        var window = ui.Windows.Open(ObjectInfoWindow.Create(pick, session, host));
        AssertSteady(ui);
        var widgets = UiTestKit.Walk(window.Content!);
        widgets.OfType<CatalogTile>().Single(t => t.Name.Resolve(ui) == ui.Strings.Get("intermodal.model.estuary-ferry")).OnClick();
        UiTestKit.Frame(ui);
        var cargos = UiTestKit.Walk(window.Content!).OfType<Dropdown>().Single(d => d.Choices.Any(c => Equals(c.Value, "mail")));
        cargos.OnSelected(cargos.Choices.ToList().FindIndex(c => Equals(c.Value, "mail")));
        UiTestKit.Walk(window.Content!).OfType<Button>().Single(b => b.Text?.Resolve(ui) == ui.Strings.Get("depot.buyButton")).Click();
        session.Simulation.Tick();

        var fleet = session.Simulation.Intermodal!;
        Assert.Equal(1, fleet.Count);
        var ferry = fleet.At(0);
        Assert.Equal(session.Simulation.Content.CargoIndex("mail"), ferry.Cargo);
        UiTestKit.Frame(ui);
        var name = ui.Strings.Format("vehicle.name", ("model", ui.Strings.Get("intermodal.model.estuary-ferry")),
            ("number", ferry.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        UiTestKit.Walk(window.Content!).OfType<Button>().Single(b => b.Text?.Resolve(ui) == name).Click();
        Assert.Equal(ferry.Id, host.OpenedIntermodal);
        Assert.NotEmpty(UiTestKit.Walk(window.Content!).OfType<CatalogTile>());
        session.BuildInstances();
        var pose = session.IntermodalPoses[0];
        var context = new PickContext { World = session.World, Heightmap = session.Heightmap, Session = session };
        var ray = new Ray(pose.Position + System.Numerics.Vector3.UnitY * 10, -System.Numerics.Vector3.UnitY);
        Assert.True(new IntermodalPickLayer().TryPick(ray, context, out var hit));
        Assert.Equal(ferry.Id, hit.VehicleId);
        Assert.Equal(PickKind.IntermodalVehicle, hit.Kind);
        var picking = new IntermodalPickLayer();
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            session.BuildInstances();
            picking.TryPick(ray, context, out _);
        }, iterationsPerRound: 20, "20 ferry frames with picking");
    }

    [Fact]
    public void SmallAirportShowsLongRunwayRequirementAndDisablesIncompatiblePurchase()
    {
        var session = Start(new NewGameOptions(ChunksPerSide: 2, VehicleCount: 0, Seed: 7, StartYear: 2000));
        var ui = UiTestKit.CreateContext();
        var content = new StackPanel();
        var site = new Talt.Core.Intermodal.TerminalFacility(Talt.Core.Intermodal.TerminalKind.SmallAirport, 0, 1, 1, 1, 5, 3);
        TerminalWindows.AddCatalog(content, new FakeVehicleUi(session), site);
        ui.Windows.Open(new UiWindow("catalog-test", TextRef.Of("depot.buy")) { Content = content });
        UiTestKit.Frame(ui);
        var longRunway = session.Construction.Terminals.Rules.Models.First(m => m.IsAircraft && m.RequiresLongRunway && m.Available(session.Simulation.Date.Year));
        UiTestKit.Walk(content).OfType<CatalogTile>().Single(t => t.Name.Resolve(ui) == ui.Strings.Get(longRunway.NameKey)).OnClick();
        UiTestKit.Frame(ui);
        Assert.Contains(UiTestKit.Walk(content).OfType<Label>(), l => l.Text.Resolve(ui) == ui.Strings.Get("intermodal.incompatible"));
        Assert.DoesNotContain(UiTestKit.Walk(content).OfType<Button>(), b => b.Text?.Resolve(ui) == ui.Strings.Get("depot.buyButton"));
        AssertSteady(ui);
    }

    private static void AssertSteady(UiContext ui)
    {
        var list = new UiDrawList();
        for (var i = 0; i < 5; i++)
        {
            ui.Update(0.016);
            UiTestKit.Frame(ui, list);
        }

        AllocationAssert.NoSteadyStateAllocations(
            () =>
            {
                ui.Update(0.016);
                UiTestKit.Frame(ui, list);
            },
            iterationsPerRound: 20,
            "20 info window frames");
    }

    private sealed class FakeVehicleUi(GameSession session) : ITrainUi, IIntermodalUi
    {
        public GameSession Session { get; } = session;

        public string Money(long amount, Strings s) => amount.ToString("N0", s.Culture);

        public void OpenVehicle(int vehicleId)
        {
        }

        public void OpenDepot(int depotId)
        {
        }

        public int OpenedLine { get; private set; }

        public void OpenLine(int lineId) => OpenedLine = lineId;

        public void StartLineMode(int lineId, int vehicleId)
        {
        }

        public void OpenIntermodalVehicle(int vehicleId) => OpenedIntermodal = vehicleId;

        public void StartIntermodalLine(int vehicleId) => OpenedIntermodal = vehicleId;

        public void StartTrainLine(int trainId) => LineModeTrain = trainId;

        public int LineModeTrain { get; private set; } = -1;

        public int OpenedIntermodal { get; private set; }

        public int OpenedTrain { get; private set; }

        public void OpenTrain(int trainId) => OpenedTrain = trainId;

        public void OpenRailDepot(int depotId)
        {
        }
    }
}
