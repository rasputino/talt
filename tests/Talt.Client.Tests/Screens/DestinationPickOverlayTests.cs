using System.Numerics;
using Talt.Client.Rendering;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Core.Vehicles;

namespace Talt.Client.Tests.Screens;

/// <summary>
/// Feature 023 map pick: while adding destinations, the map marks every station a click can add, so invalid stations
/// are not offered as targets.
/// </summary>
public sealed class DestinationPickOverlayTests
{
    [Fact]
    public void AddMode_HighlightsExactlyTheStationsTheVehicleCanServe()
    {
        var session = new GameSession(GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0,
            Seed: 7, SeedStations: 4, SeedVehicles: 2)), new SessionOptions(), true);
        session.Simulation.ProcessPendingCommands();
        var target = new VehicleRef(FleetKind.Road, session.RoadVehicles!.IdAt(0));
        var stations = session.Simulation.Stations!;
        var company = session.Construction.Player.Id;
        var rows = VehicleDestinations.RowsOf(session.Simulation, target);
        var expected = new List<int>();
        for (var slot = 0; slot < stations.Count; slot++)
        {
            var station = stations.IdAt(slot);
            if (stations.OwnerAt(slot) == company
                && VehicleDestinations.StationProblem(session.Simulation, target, station) is null
                && !DestinationSequence.InsertWouldDuplicate(rows, rows.Length, station))
            {
                expected.Add(station);
            }
        }

        Assert.NotEmpty(expected);
        var ui = UiTestKit.CreateContext();
        var camera = new OrbitCamera { Distance = 40 };
        var screen = new InGameScreen(new FakeHost(ui), session, camera, _ => false);
        ui.Screen = screen.Root;
        var overlay = UiTestKit.Walk(screen.Root).OfType<DestinationPickOverlay>().Single();

        screen.ToggleDestinationPick(target, -1);
        screen.UpdatePicking(Vector2.Zero, ui.ViewportSize, cursorOverWorld: false);

        Assert.True(overlay.Visible);
        Assert.Equal(expected.Count, overlay.CandidateCount);
        foreach (var station in expected)
        {
            Assert.True(overlay.IsCandidate(station), $"station {station} should be highlighted");
        }

        screen.ToggleDestinationPick(target, -1);
        screen.UpdatePicking(Vector2.Zero, ui.ViewportSize, cursorOverWorld: false);

        Assert.False(overlay.Visible);
    }

    [Fact]
    public void ClosingTheVehicleWindow_EndsAddingDestinationsToThatVehicle()
    {
        var session = new GameSession(GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0,
            Seed: 7, SeedStations: 4, SeedVehicles: 2)), new SessionOptions(), true);
        session.Simulation.ProcessPendingCommands();
        var vehicles = session.RoadVehicles!;
        var first = vehicles.IdAt(0);
        var second = vehicles.IdAt(1);
        var ui = UiTestKit.CreateContext();
        var screen = new InGameScreen(new FakeHost(ui), session, new OrbitCamera { Distance = 40 }, _ => false);
        ui.Screen = screen.Root;

        screen.OpenVehicle(first);
        screen.OpenVehicle(second);
        var firstWindow = ui.Windows.FindByKey($"vehicle:{first}")!;
        var secondWindow = ui.Windows.FindByKey($"vehicle:{second}")!;

        screen.ToggleDestinationPick(new VehicleRef(FleetKind.Road, first), -1);
        ui.Windows.Close(secondWindow); // Another vehicle's window: the mode stays.
        Assert.True(screen.IsPickingDestinations(new VehicleRef(FleetKind.Road, first)));

        ui.Windows.Close(firstWindow);
        Assert.False(screen.IsPickMode);
    }

    [Fact]
    public void AddMode_DoesNotHighlightStationsTheVehicleCannotServe()
    {
        var session = new GameSession(GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0,
            Seed: 3, SeedStations: 4, SeedVehicles: 2)), new SessionOptions(), true);
        session.Simulation.ProcessPendingCommands();
        var target = new VehicleRef(FleetKind.Road, session.RoadVehicles!.IdAt(0));
        var stations = session.Simulation.Stations!;
        var ui = UiTestKit.CreateContext();
        var screen = new InGameScreen(new FakeHost(ui), session, new OrbitCamera { Distance = 40 }, _ => false);
        ui.Screen = screen.Root;
        var overlay = UiTestKit.Walk(screen.Root).OfType<DestinationPickOverlay>().Single();

        screen.ToggleDestinationPick(target, -1);
        screen.UpdatePicking(Vector2.Zero, ui.ViewportSize, cursorOverWorld: false);

        var rows = VehicleDestinations.RowsOf(session.Simulation, target);
        for (var slot = 0; slot < stations.Count; slot++)
        {
            var station = stations.IdAt(slot);
            var servable = stations.OwnerAt(slot) == session.Construction.Player.Id
                && VehicleDestinations.StationProblem(session.Simulation, target, station) is null
                && !DestinationSequence.InsertWouldDuplicate(rows, rows.Length, station);
            Assert.Equal(servable, overlay.IsCandidate(station));
        }
    }
}
