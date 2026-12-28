using System.Numerics;
using Silk.NET.Input;
using Talt.Client.Audio;
using Talt.Client.Construction;
using Talt.Client.Input;
using Talt.Client.Localization;
using Talt.Client.Picking;
using Talt.Client.Rendering;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Construction;
using Talt.Core.Roads;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;
using Button = Talt.Client.Ui.Widgets.Button;

namespace Talt.Client.Screens;

/// <summary>
/// The game: top bar (money, date, speed controls), toolbar, notifications, pause menu, map picking
/// with hover and selection highlights, object information windows and camera control (US1, US2).
/// </summary>
internal sealed class InGameScreen : IScreen, IWorldInput, ITrainUi, IIntermodalUi
{
    private const float KeyboardPanSpeed = 1.2f;    // Fraction of the camera distance per second.
    private const float KeyboardRotateSpeed = 1.5f; // Radians per second.
    private const float KeyboardZoomSpeed = 1.8f;   // Zoom factor per second.
    private const float MouseRotateSpeed = 0.005f;  // Radians per pixel.
    private const float CameraClearance = 4f;       // Minimum height of the camera above the ground.
    private const double MessageSeconds = 4;
    private const int MaxMessages = 4;

    private readonly IScreenHost _host;
    private readonly GameSession _session;
    private readonly OrbitCamera _camera;
    private readonly Func<Key, bool> _isKeyDown;
    private readonly MapPicker _picker = new();
    private readonly CameraFollow _follow = new();
    private readonly Dictionary<UiWindow, VehicleRef> _vehicleWindows = []; // Open vehicle, train, ship and aircraft windows.
    private readonly Dictionary<UiWindow, HashSet<UiWindow>> _companionRoutes = []; // Route windows opened from vehicle windows, and those windows.
    private readonly PickContext _pickContext;
    private readonly TownLabels? _labels;
    private readonly StationLabels? _stationLabels;
    private readonly DepotLabels _depotLabels;
    private readonly DemandOverlay? _demandOverlay;
    private readonly NetworkOverlay? _networkOverlay;
    private readonly DestinationPickOverlay? _destinationPickOverlay;
    private bool _showLayerControls;
    private bool _showVisualControls;
    private readonly HighlightBox[] _highlights = new HighlightBox[2];
    private readonly StackPanel _messages = new(Orientation.Vertical) { Spacing = 4 };
    private readonly List<double> _messageExpiry = [];
    private readonly Panel _pauseMenu;
    private readonly MoneyTexts _moneyTexts;
    private readonly Panel _gameOver;
    private readonly Panel _confirmInfinite;
    private readonly ToolController _tools = new();
    private readonly PreviewBoxes _previewBoxes = new();

    /// <summary>Open construction column of the toolbar; -1 hides every construction column (playtest 2026-11-29).</summary>
    private int _openColumn = (int)ToolColumn.Terrain;

    /// <summary>The toolbar columns, in the order of their category buttons.</summary>
    private static readonly ToolColumn[] ToolColumns = Enum.GetValues<ToolColumn>();
    private readonly TreeInstances _trees = new();
    private readonly DecorScatter _decor = new();
    private readonly Panel _cursorLabel;
    private readonly Talt.Core.Stations.CatchmentPreview _catchment = new();
    private readonly List<int> _highlightTiles = [];
    private int _uploadedPreviewVersion = -1;
    private int _boxesVersion;
    private (int Station, int Version, int Highlight) _highlightKey = (-1, -1, -1);
    private int _highlightCount;
    private PickResult _selected = PickResult.None;
    private PickResult _hoveredAtPress = PickResult.None;
    private bool _rotating;
    private bool _panning;
    private bool _rightCancelledDrag; // The press already cancelled a drag, so its release does not also put the tool away.
    private bool _pausedByMenu;
    private bool _gameOverShown;
    private UiWindow? _railStationOptions; // Its options window, open exactly while its tool is active (review C).
    private UiWindow? _pathOptions; // The path options window, open while the track, road or motorway tool is active.
    private ConstructionTool? _pathOptionsTool; // The tool the open path options window was made for.

    // Map-pick modes of feature 023: clicked stations are added to a vehicle's destinations, or a clicked vehicle's
    // destinations are copied to the target.
    private long _newsCursor;
    private VehicleRef? _pickDestinationsFor;
    private int _pickInsertAt = -1;
    private VehicleRef? _copyPickFor;

    public InGameScreen(IScreenHost host, GameSession session, OrbitCamera camera, Func<Key, bool> isKeyDown)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _isKeyDown = isKeyDown ?? throw new ArgumentNullException(nameof(isKeyDown));
        _pickContext = new PickContext
        {
            Heightmap = session.Heightmap,
            World = session.World,
            Industries = session.Simulation.Industries,
            Roads = session.Construction.Roads,
            Towns = session.Simulation.Towns,
            Stations = session.Simulation.Stations,
            Session = session,
            Depots = session.Simulation.RoadVehicles?.Depots,
        };
        _newsCursor = session.Simulation.News?.Published ?? 0;
        _session.Message += ShowMessage;
        if (session.Simulation.Towns is { Count: > 0 } towns)
        {
            _labels = new TownLabels(towns, session.Heightmap);
            if (session.Simulation.Destinations is { } destinations)
            {
                // Feature 013: unserved demand between towns, toggled from the HUD.
                _demandOverlay = new DemandOverlay(towns, destinations, session.Heightmap, session.Simulation.Content.CargoIndex("mail"));
            }
        }

        if (session.Simulation.Stations is { } stations)
        {
            _networkOverlay = new NetworkOverlay(session.Simulation);
            _stationLabels = new StationLabels(session.Simulation.Stations, session.Simulation.Towns,
                session.Heightmap, session.Construction.Player.Id, _labels);
            _destinationPickOverlay = new DestinationPickOverlay(session.Simulation, stations, session.Heightmap);
        }

        _depotLabels = new DepotLabels(session.RoadVehicles?.Depots, session.Construction.RailDepots, session.Simulation.Towns,
            session.Heightmap, session.Construction.Map.Width, session.Construction.Player.Id, _labels, _stationLabels);
        _moneyTexts = new MoneyTexts(session.Heightmap);
        _cursorLabel = BuildCursorLabel();
        Root = BuildHud();
        _pauseMenu = BuildPauseMenu();
        _gameOver = BuildGameOver();
        _confirmInfinite = BuildInfiniteMoneyConfirmation();
    }

    public Widget Root { get; }

    public bool ShowsWorld => true;

    /// <summary>The object under the cursor this frame.</summary>
    public PickResult Hovered { get; private set; } = PickResult.None;

    public PickResult Selected => _selected;

    public bool IsPauseMenuOpen => _host.Ui.Overlay == _pauseMenu;

    /// <summary>True once the game-over screen is shown (feature 011, FR-020).</summary>
    public bool IsGameOverShown => _gameOverShown;

    /// <summary>True while the infinite-money confirmation is shown (feature 011, research R17).</summary>
    public bool IsInfiniteMoneyConfirmationOpen => _host.Ui.Overlay == _confirmInfinite;

    /// <summary>Floating money texts on the map (feature 011).</summary>
    internal MoneyTexts MoneyTexts => _moneyTexts;

    /// <summary>Boxes to outline this frame (hover and selection).</summary>
    public ReadOnlySpan<HighlightBox> Highlights => _highlights.AsSpan(0, _highlightCount);

    public GameSession Session => _session;

    /// <summary>The on-screen notifications (for tests).</summary>
    internal StackPanel Messages => _messages;

    /// <summary>The construction tool and its preview (feature 006).</summary>
    internal ToolController Tools => _tools;

    /// <summary>The toolbar construction column open right now, or -1 (playtest 2026-11-29).</summary>
    internal int OpenColumn => _openColumn;

    /// <summary>True while a tool drag is in progress (picking must keep running then).</summary>
    public bool IsToolDragging => _tools.IsDragging;

    /// <summary>
    /// Tiles whose trees are drawn see-through while a construction tool shows its preview, so the
    /// ground under them is visible (render only; the trees themselves are unchanged).
    /// </summary>
    public (int X0, int Z0, int X1, int Z1)? GhostArea { get; private set; }

    /// <summary>Whether the tree at <paramref name="position"/> is in the tool's preview area.</summary>
    public bool GhostsTree(Vector3 position) => GhostArea is { } area
        && (int)position.X >= area.X0 && (int)position.X <= area.X1
        && (int)position.Z >= area.Z0 && (int)position.Z <= area.Z1;

    /// <summary>Ghost preview boxes of the current tool (feature 006).</summary>
    public ReadOnlySpan<BoxInstance> PreviewBoxes => _previewBoxes.Boxes;

    /// <summary>Trees near the camera.</summary>
    public ReadOnlySpan<BoxInstance> TreeBoxes => _trees.Boxes;

    /// <summary>Returns true once each time the preview boxes changed (upload them then).</summary>
    public bool TakePreviewChange()
    {
        if (_uploadedPreviewVersion == _boxesVersion)
        {
            return false;
        }

        _uploadedPreviewVersion = _boxesVersion;
        return true;
    }

    /// <summary>Trees drawn as models (feature 018).</summary>
    public ReadOnlySpan<ModelPlacement> TreeModels => _trees.Placements;

    /// <summary>Bushes and rocks around the camera (feature 018).</summary>
    public ReadOnlySpan<ModelPlacement> DecorModels => _decor.Placements;

    /// <summary>Uses voxel models for trees and decoration.</summary>
    public void UseModels(ModelLibrary? library)
    {
        _trees.UseModels(library);
        _decor.UseModels(library);
    }

    /// <summary>Rebuilds the bushes and rocks around the camera target when needed.</summary>
    public void UpdateDecor(float density) =>
        _decor.Update(_session.Construction.Map, _session.Construction.Objects, _camera.Target, _session.SceneryVersion, density);

    /// <summary>Rebuilds the trees around the camera target when needed; true when they changed.</summary>
    public bool UpdateTrees() => _trees.Update(_session.Construction.Map, _camera.Target, _session.SceneryVersion, _camera.Distance);

    /// <summary>Buttons of the top bar and toolbar (for tests and tooltips checks).</summary>
    internal List<Button> HudButtons { get; } = [];

    /// <summary>Buttons of the visual options panel: trees, buildings and decoration (for tests).</summary>
    internal List<Button> VisualButtons { get; } = [];

    public void Update(double deltaSeconds)
    {
        var dt = (float)deltaSeconds;
        if (!_host.Ui.HasKeyboardFocus && !IsPauseMenuOpen)
        {
            var bindings = _host.Bindings;
            var right = Held(bindings, "panRight") - Held(bindings, "panLeft");
            var forward = Held(bindings, "panForward") - Held(bindings, "panBack");
            var rotate = Held(bindings, "rotateRight") - Held(bindings, "rotateLeft");
            var zoom = Held(bindings, "zoomOut") - Held(bindings, "zoomIn");
            var pan = _camera.Distance * KeyboardPanSpeed * dt;
            if (right != 0 || forward != 0)
            {
                _follow.Stop(); // Moving the view by hand ends following a window's object.
            }

            _camera.Pan(right * pan, forward * pan);
            _camera.Yaw += rotate * KeyboardRotateSpeed * dt;
            if (zoom != 0)
            {
                _camera.Distance *= MathF.Pow(KeyboardZoomSpeed, zoom * dt);
            }
        }

        FollowTerrain(dt);
        DrainMoneyEvents();
        ShowLatestNews();
        DrainVehicleNotices();
        ExpireMessages();
        SyncRailStationOptions(); // Esc, a right click or another tool put the station tool away.
        SyncPathOptions();
    }

    /// <summary>Finds the object under the cursor and prepares the highlight boxes (call after the vehicles are built).</summary>
    public void UpdatePicking(Vector2 cursor, Vector2 viewport, bool cursorOverWorld)
    {
        if (_follow.Target() is { } followed)
        {
            // After this frame's vehicles are interpolated, so a followed vehicle stays still on screen.
            var x = Math.Clamp(followed.X, 0f, _session.Heightmap.Width);
            var z = Math.Clamp(followed.Z, 0f, _session.Heightmap.Depth);
            _camera.Target = new Vector3(x, _session.Heightmap.Get(x, z), z);
        }

        _pickContext.Vehicles = _session.InstanceBuffer;
        _pickContext.VehicleIds = _session.InstanceIdBuffer;
        _pickContext.VehicleCount = _session.Instances.Length;
        Hovered = PickResult.None;
        if (cursorOverWorld && viewport.X >= 1 && viewport.Y >= 1 && !IsPauseMenuOpen)
        {
            var viewProjection = _camera.ViewProjection(viewport.X / viewport.Y);
            var ray = Ray.FromScreen(viewProjection, cursor, viewport);
            Hovered = _picker.Pick(ray, _pickContext);
            var labelTown = _labels?.TownUnder(cursor) ?? -1;
            if (labelTown >= 0)
            {
                Hovered = TownPick(labelTown); // A town's plate is in front of the world.
            }

            var labelStation = _stationLabels?.StationUnder(cursor) ?? -1;
            if (labelStation >= 0)
            {
                Hovered = StationPick(labelStation); // A station plate too.
            }

            // While a click adds a destination or picks a vehicle, depot plates do not hide what is behind them.
            if (!IsPickMode && _depotLabels.TryGetUnder(cursor, out var railDepot, out var labelDepot))
            {
                Hovered = DepotPick(railDepot, labelDepot);
            }
        }

        if (_labels is not null && viewport.X >= 1 && viewport.Y >= 1)
        {
            _labels.Update(_camera.ViewProjection(viewport.X / viewport.Y), viewport, _camera.Position, _camera.Distance * 2.5f);
        }

        if (_stationLabels is not null && viewport.X >= 1 && viewport.Y >= 1)
        {
            _stationLabels.Update(_camera.ViewProjection(viewport.X / viewport.Y), viewport, _camera.Position, _camera.Distance * 2.5f);
        }

        if (viewport.X >= 1 && viewport.Y >= 1)
        {
            _depotLabels.Update(_camera.ViewProjection(viewport.X / viewport.Y), viewport, _camera.Position, _camera.Distance * 2.5f);
        }

        if (_demandOverlay is not null && viewport.X >= 1 && viewport.Y >= 1)
        {
            _demandOverlay.Update(_session.Simulation.CurrentTick / Talt.Core.Simulation.GameClock.TicksPerDay, _camera.ViewProjection(viewport.X / viewport.Y), viewport);
        }

        if (_destinationPickOverlay is not null)
        {
            if (viewport.X >= 1 && viewport.Y >= 1)
            {
                _destinationPickOverlay.Update(_pickDestinationsFor, _pickInsertAt, Hovered.Kind == PickKind.Station ? Hovered.StationId : -1,
                    _camera.ViewProjection(viewport.X / viewport.Y), viewport);
            }
            else
            {
                _destinationPickOverlay.Visible = false;
            }
        }

        if (viewport.X >= 1 && viewport.Y >= 1)
        {
            FocusFrontVehicleRoute();
            _networkOverlay?.Update(_camera.ViewProjection(viewport.X / viewport.Y), viewport);
            _moneyTexts.Update(_camera.ViewProjection(viewport.X / viewport.Y), viewport, _camera.Position, _camera.Distance * 2.5f, (float)_host.Ui.Time);
        }

        UpdateTool(cursor, cursorOverWorld && !IsPauseMenuOpen);
        FollowSelectedVehicle();
        FollowSelectedIndustry();
        FollowSelectedTown();
        _highlightCount = 0;
        var theme = _host.Ui.Theme;
        if (_selected.Kind != PickKind.None)
        {
            _highlights[_highlightCount++] = new HighlightBox(_selected.BoundsMin, _selected.BoundsMax, theme.HighlightSelection);
        }

        if (Hovered.Kind != PickKind.None && !Hovered.SameObject(_selected))
        {
            _highlights[_highlightCount++] = new HighlightBox(Hovered.BoundsMin, Hovered.BoundsMax, theme.HighlightHover);
        }
    }

    public bool HandleAction(string actionId, bool shift)
    {
        var runner = _session.Runner;
        switch (actionId)
        {
            case "back":
                if (IsPickMode)
                {
                    EndPickModes();
                }
                else if (!_tools.Cancel())
                {
                    Back();
                }

                return true;
            case "toolDepot":
            case "toolRail":
            case "toolRailBridge":
            case "toolRailTunnel":
            case "toolElectrify":
            case "toolSignal":
            case "toolRailStation":
            case "toolCanal":
            case "toolLock":
            case "toolDock":
            case "toolSmallAirport":
            case "toolLargeAirport":
            case "toolRailDepot":
                ToggleTool(actionId);
                return true;
            case "railType":
                RailToolOptions.CycleType(_session.Construction);
                return true;
            case "signalKind":
                RailToolOptions.CycleSignal();
                return true;
            case "railStationShape":
                OpenRailStationOptions();
                return true;
            case "rotatePlacement":
                RotatePlacement();
                return true;
            case "pathDirection":
                PathToolOptions.CycleDirection();
                return true;
            case "pathFreeTurns":
                PathToolOptions.ToggleFreeTurns();
                return true;
            case "trains":
                OpenTrains();
                return true;
            case "lines":
                OpenLines();
                return true;
            case "demandOverlay":
                ToggleDemandOverlay();
                return true;
            case "toolRaise":
            case "toolLower":
            case "toolLevel":
            case "toolClear":
            case "toolRoad":
            case "toolBridge":
            case "toolTunnel":
            case "toolOneWay":
            case "toolMotorway":
            case "toolMotorwayExit":
            case "toolMotorwayEntry":
            case "toolBusStop":
            case "toolTruckStop":
            case "toolWarehouse":
                ToggleTool(actionId);
                return true;
            case "warehouseSize":
                StationToolOptions.Cycle(_session.Simulation.Stations?.Rules ?? Talt.Core.Stations.StationRules.Default);
                return true;
            case "roadType":
                RoadToolOptions.Cycle(_session.Construction);
                return true;
            case "undoConstruction":
                _session.Submit(new UndoConstructionCommand(_session.Construction.Player.Id));
                return true;
            case "pause":
                if (IsPauseMenuOpen)
                {
                    ClosePauseMenu();
                }
                else
                {
                    runner.TogglePause();
                }

                return true;
            case "speedNormal":
                SetSpeed(GameSpeed.Normal);
                return true;
            case "speedFast":
                SetSpeed(GameSpeed.Fast);
                return true;
            case "speedVeryFast":
                SetSpeed(GameSpeed.VeryFast);
                return true;
            case "fastForward":
                if (!runner.ToggleFastForward())
                {
                    ShowMessage(TextRef.Of("hud.fastForward.locked"));
                }

                return true;
            case "addVehicle":
                _session.SubmitAddVehicle();
                return true;
            case "removeVehicle":
                _session.SubmitRemoveVehicle();
                return true;
            case "closeAllWindows":
                _host.Ui.Windows.CloseAll();
                return true;
            case "settings":
                _host.OpenSettings();
                return true;
            case "statistics":
                _host.ShowStatistics = !_host.ShowStatistics;
                return true;
            case "finance":
                OpenFinance();
                return true;
            case "flow":
                OpenFlow();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Esc: closes the front window, then clears the selection, then opens or closes the pause menu (FR-006).</summary>
    public void Back()
    {
        var ui = _host.Ui;
        if (IsInfiniteMoneyConfirmationOpen)
        {
            CancelInfiniteMoney();
        }
        else if (ui.Popup is not null)
        {
            ui.ClosePopup();
        }
        else if (ui.Windows.CloseFront())
        {
        }
        else if (_selected.Kind != PickKind.None)
        {
            _selected = PickResult.None;
        }
        else if (IsPauseMenuOpen)
        {
            ClosePauseMenu();
        }
        else
        {
            OpenPauseMenu();
        }
    }

    public void OpenPauseMenu()
    {
        if (IsPauseMenuOpen || _gameOverShown)
        {
            return;
        }

        _pausedByMenu = !_session.Runner.IsPaused;
        if (_pausedByMenu)
        {
            _session.Runner.TogglePause();
        }

        _host.Ui.Overlay = _pauseMenu;
    }

    public void ClosePauseMenu()
    {
        if (!IsPauseMenuOpen)
        {
            return;
        }

        _host.Ui.Overlay = null;
        if (_pausedByMenu && _session.Runner.IsPaused)
        {
            _session.Runner.TogglePause(); // Restores the speed from before the menu.
        }

        _pausedByMenu = false;
    }

    /// <summary>Shows a short on-screen message that disappears after a few seconds (FR-007).</summary>
    public void ShowMessage(TextRef text) => ShowMessage(text, null);

    /// <param name="text">The message.</param>
    /// <param name="onClick">What clicking the message does (open the vehicle it is about), or null for plain text.</param>
    public void ShowMessage(TextRef text, Action? onClick)
    {
        if (_messages.ChildCount >= MaxMessages)
        {
            _messages.Remove(_messages.GetChild(0));
            _messageExpiry.RemoveAt(0);
        }

        // On a panel so the text stays readable over bright terrain (hand test of feature 006).
        var panel = onClick is null ? new Panel() : new ClickablePanel(onClick);
        panel.Style = PanelStyle.Panel;
        panel.HorizontalAlignment = Alignment.Center;
        panel.Padding = new Thickness(10, 4);
        panel.Add(new Label(text) { HorizontalAlignment = Alignment.Center });
        _messages.Add(panel);
        _messageExpiry.Add(_host.Ui.Time + MessageSeconds);
    }

    /// <summary>Opens (or focuses) the information window of an object (FR-010).</summary>
    public void Select(PickResult pick)
    {
        _selected = pick;
        if (pick.Kind == PickKind.None)
        {
            return;
        }

        if (pick.Kind == PickKind.IntermodalVehicle)
        {
            OpenIntermodalVehicle(pick.VehicleId);
            return;
        }

        if (pick.Kind == PickKind.Vehicle && _session.RoadVehicles is not null)
        {
            OpenVehicle(pick.VehicleId); // Feature 012: road vehicles have their own window.
            return;
        }

        if (pick.Kind == PickKind.RailDepot)
        {
            OpenRailDepot(pick.StationId); // Its plate: the depot, even with a train on its tile.
            return;
        }

        // Feature 015: a click on a train's track opens the train; on a rail depot, the depot.
        if (_session.Simulation.Trains is { } trains && _session.Construction.Map.Contains(pick.TileX, pick.TileZ))
        {
            var tile = _session.Construction.Map.Index(pick.TileX, pick.TileZ);
            var owner = trains.OwnerOfTile(tile);
            if (owner != 0)
            {
                OpenTrain(owner);
                return;
            }

            var depot = _session.Construction.RailDepots.IndexAtTile(tile);
            if (depot >= 0)
            {
                OpenRailDepot(_session.Construction.RailDepots.IdAt(depot));
                return;
            }
        }

        if (pick.Kind == PickKind.Depot && _session.RoadVehicles is not null)
        {
            OpenDepot(pick.StationId);
            return;
        }

        var window = ObjectInfoWindow.Create(pick, _session, this);
        var opened = _host.Ui.Windows.Open(window);
        if (opened == window)
        {
            if (pick.Kind == PickKind.Industry)
            {
                var industryId = pick.IndustryId;
                _follow.Attach(window, () => IndustryPosition(industryId));
            }
            else if (pick.Kind == PickKind.Town && _session.Simulation.Towns is { } towns)
            {
                var townId = pick.TownId;
                _follow.Attach(window, () =>
                {
                    var (cx, cz) = towns.CentreOf(townId);
                    return new Vector3(cx + 0.5f, 0f, cz + 0.5f);
                });
            }

            window.Closed += closed =>
            {
                if (_selected.Kind != PickKind.None && _selected.Key == closed.Key)
                {
                    _selected = PickResult.None;
                }
            };
        }
    }

    public void Leave()
    {
        _session.Message -= ShowMessage;
        if (IsPauseMenuOpen)
        {
            _host.Ui.Overlay = null;
        }
    }

    void IWorldInput.MouseDown(MouseButton button, Vector2 position)
    {
        if (button == MouseButton.Left && _tools.Active is not null && !IsPauseMenuOpen)
        {
            // With a tool, a left drag builds instead of rotating (US4); over the sky nothing happens.
            if (_pickContext.Terrain.Kind != PickKind.None)
            {
                _tools.Press((_pickContext.Terrain.TileX, _pickContext.Terrain.TileZ));
            }

            return;
        }

        if (button == MouseButton.Right && _tools.IsDragging)
        {
            _tools.Cancel(); // The right button cancels a drag (FR-012).
            _rightCancelledDrag = true;
            return;
        }

        _rotating |= button == MouseButton.Left;
        _panning |= button == MouseButton.Right;
        if (button == MouseButton.Left)
        {
            // Picking pauses while a button is held (the camera may be dragged), so the click selects
            // what was under the cursor when the button went down. Found in the hand test.
            _hoveredAtPress = Hovered;
        }
    }

    void IWorldInput.Drag(Vector2 position, Vector2 delta)
    {
        if (_rotating)
        {
            _camera.Yaw -= delta.X * MouseRotateSpeed;
            _camera.Pitch += delta.Y * MouseRotateSpeed;
        }
        else if (_panning)
        {
            // Scale with distance so the ground follows the cursor roughly.
            var scale = _camera.Distance * 0.0015f;
            _follow.Stop();
            _camera.Pan(-delta.X * scale, delta.Y * scale);
        }
    }

    void IWorldInput.MouseUp(MouseButton button, Vector2 position, bool isClick)
    {
        if (button == MouseButton.Left && _tools.IsDragging)
        {
            // Releasing confirms (clarified): a valid action is submitted, an invalid one says why.
            var command = _tools.Release(_session.Construction, out var reason);
            if (command is not null)
            {
                _session.Submit(command);
            }
            else if (reason is not null)
            {
                var code = reason;
                ShowMessage(TextRef.Dynamic(() => 0, s => s.Format("command.rejected", ("reason", s.Get($"construction.reason.{code}")))));
            }

            return;
        }

        if (button == MouseButton.Left)
        {
            _rotating = false;
            if (isClick && !IsPauseMenuOpen && _tools.Active is null && IsPickMode)
            {
                PickForMode(_hoveredAtPress);
            }
            else if (isClick && !IsPauseMenuOpen && _tools.Active is null)
            {
                Select(_hoveredAtPress); // A click without movement selects (FR-012a); clicking the sky clears.
            }
        }
        else if (button == MouseButton.Right)
        {
            _panning = false;
            var cancelledDrag = _rightCancelledDrag;
            _rightCancelledDrag = false;
            if (isClick && !IsPauseMenuOpen && !cancelledDrag)
            {
                // A right click without movement (a right drag pans) cancels like Esc: it ends the line-building mode
                // or puts the tool away, but never opens the pause menu. Asked for in the hand test of feature 012.
                if (IsPickMode)
                {
                    EndPickModes();
                }
                else
                {
                    _tools.Cancel();
                }
            }
        }
    }

    void IWorldInput.Scroll(float delta)
    {
        if (!IsPauseMenuOpen)
        {
            _camera.Distance *= MathF.Pow(0.88f, delta);
        }
    }

    private float Held(KeyBindings bindings, string action) =>
        bindings.IsHeld(action, _isKeyDown, _isKeyDown(Key.ShiftLeft) || _isKeyDown(Key.ShiftRight)) ? 1f : 0f;

    private void SetSpeed(GameSpeed speed)
    {
        if (IsPauseMenuOpen)
        {
            ClosePauseMenu();
        }

        _session.Runner.SetStandardSpeed(speed);
    }

    private void ExpireMessages()
    {
        var now = _host.Ui.Time;
        for (var i = _messageExpiry.Count - 1; i >= 0; i--)
        {
            var left = _messageExpiry[i] - now;
            if (left <= 0)
            {
                _messages.Remove(_messages.GetChild(i));
                _messageExpiry.RemoveAt(i);
            }
            else
            {
                ((Label)((Panel)_messages.GetChild(i)).GetChild(0)).Opacity = (float)Math.Min(1, left / 0.75); // The text fades out at the end.
            }
        }
    }

    private void FollowSelectedVehicle()
    {
        if (_selected.Kind == PickKind.IntermodalVehicle)
        {
            foreach (var pose in _session.IntermodalPoses)
            {
                if (pose.Id == _selected.VehicleId)
                {
                    var (min, max) = IntermodalPickLayer.Bounds(_session, pose);
                    _selected = _selected with { BoundsMin = min, BoundsMax = max };
                    return;
                }
            }
            _selected = PickResult.None;
        }
        if (_selected.Kind != PickKind.Vehicle)
        {
            return;
        }

        var ids = _session.InstanceIds;
        var vehicles = _session.Instances;
        for (var v = 0; v < ids.Length; v++)
        {
            if (ids[v] == _selected.VehicleId)
            {
                var (min, max) = VehiclePickLayer.Box(vehicles[v], 1f);
                _selected = _selected with { BoundsMin = min, BoundsMax = max };
                return;
            }
        }

        _selected = PickResult.None; // The vehicle was removed.
    }

    /// <summary>A pick of a whole town (its plate): the highlight covers the town's centre area.</summary>
    private PickResult TownPick(int town)
    {
        var towns = _session.Simulation.Towns!;
        var (cx, cz) = towns.CentreOf(town);
        var radius = Math.Max(2, towns.RadiusOf(town) / 3);
        var ground = _session.Heightmap.Get(cx, cz);
        return new PickResult(PickKind.Town, cx, cz, ground, Talt.Core.Voxels.VoxelMaterial.Air, -1, -1,
            new Vector3(cx - radius, ground, cz - radius), new Vector3(cx + radius + 1, ground + 0.5f, cz + radius + 1), 0f, town);
    }

    /// <summary>A pick of a station from its plate, so clicking the name opens its window.</summary>
    private PickResult StationPick(int stationId)
    {
        _session.Simulation.Stations!.TryGetCentre(stationId, out var cx, out var cz);
        var ground = _session.Heightmap.Get(cx, cz);
        var min = new Vector3(cx, ground, cz);
        return new PickResult(PickKind.Station, cx, cz, ground, Talt.Core.Voxels.VoxelMaterial.Air, -1, -1,
            min, min + new Vector3(1f, 1.3f, 1f), 0f, StationId: stationId);
    }

    /// <summary>The pick of a depot's name plate: the depot's tile, highlighted like the depot itself.</summary>
    private PickResult DepotPick(bool rail, int depotId)
    {
        var railDepots = _session.Construction.RailDepots;
        var tile = -1;
        if (rail)
        {
            tile = railDepots.IndexOf(depotId) is var index and >= 0 ? railDepots.TileAt(index) : -1;
        }
        else if (_session.RoadVehicles?.Depots is { } depots)
        {
            tile = depots.SlotOf(depotId) is var slot and >= 0 ? depots.TileAt(slot) : -1;
        }

        if (tile < 0)
        {
            return PickResult.None; // Demolished since the plates were drawn.
        }

        var width = _session.Construction.Map.Width;
        var (x, z) = (tile % width, tile / width);
        var ground = _session.Heightmap.Get(x, z);
        var min = new Vector3(x, ground, z);
        return new PickResult(rail ? PickKind.RailDepot : PickKind.Depot, x, z, ground, Talt.Core.Voxels.VoxelMaterial.Air, -1, -1,
            min, min + new Vector3(1f, 1.1f, 1f), 0f, StationId: depotId);
    }

    /// <summary>Drops the highlight of a demolished town building (the town window stays open).</summary>
    private void FollowSelectedTown()
    {
        if (_selected.Kind != PickKind.Town || _session.Simulation.Towns is not { } towns)
        {
            return;
        }

        var (cx, cz) = towns.CentreOf(_selected.TownId);
        var isPlate = _selected.TileX == cx && _selected.TileZ == cz && towns.TownAt(cx, cz) != _selected.TownId;
        if (!isPlate && towns.TownAt(_selected.TileX, _selected.TileZ) != _selected.TownId)
        {
            _selected = PickResult.None;
        }
    }

    private void FollowSelectedIndustry()
    {
        if (_selected.Kind != PickKind.Industry)
        {
            return;
        }

        var industries = _session.Simulation.Industries;
        var slot = industries.SlotOf(_selected.IndustryId);
        if (slot < 0)
        {
            _selected = PickResult.None; // The industry closed.
            return;
        }

        if (!industries.FootprintBounds(slot, out var minX, out var minZ, out var maxX, out var maxZ))
        {
            _selected = PickResult.None;
            return;
        }

        var kind = industries.Content.IndustryKind(industries.KindIndexAt(slot));
        var ground = _session.Heightmap.Get(industries.XAt(slot), industries.ZAt(slot));
        _selected = _selected with
        {
            BoundsMin = new Vector3(minX, ground, minZ),
            BoundsMax = new Vector3(maxX, ground + kind.ModelHeight, maxZ),
        };
    }

    /// <summary>
    /// Keeps the camera target on the ground and inside the map, and the camera above the terrain,
    /// so the view never ends up inside a hill.
    /// </summary>
    private void FollowTerrain(float dt)
    {
        var map = _session.Heightmap;
        var target = _camera.Target;
        target.X = Math.Clamp(target.X, 0f, map.Width);
        target.Z = Math.Clamp(target.Z, 0f, map.Depth);
        var ground = map.Get(target.X, target.Z);
        target.Y += (ground - target.Y) * MathF.Min(1f, dt * 6f);
        _camera.Target = target;

        for (var i = 0; i < 40; i++)
        {
            var position = _camera.Position;
            var previousPitch = _camera.Pitch;
            if (position.Y >= map.Get(position.X, position.Z) + CameraClearance)
            {
                break;
            }

            _camera.Pitch += 0.02f;
            if (_camera.Pitch == previousPitch)
            {
                break; // Already looking straight down.
            }
        }
    }

    private Panel BuildHud()
    {
        var theme = _host.Ui.Theme;
        var runner = _session.Runner;
        var simulation = _session.Simulation;
        var root = new Panel { Style = PanelStyle.None };
        if (_networkOverlay is not null)
        {
            root.Add(_networkOverlay);
        }

        if (_labels is not null)
        {
            root.Add(_labels); // Town plates under every other HUD element (feature 008).
        }

        if (_stationLabels is not null)
        {
            root.Add(_stationLabels); // Station names and waiting cargo, after the town plates they avoid.
        }

        root.Add(_depotLabels); // Depot names, after the town and station plates they avoid.

        if (_demandOverlay is not null)
        {
            root.Add(_demandOverlay); // Feature 013: unserved demand lines, under the HUD.
        }

        if (_destinationPickOverlay is not null)
        {
            root.Add(_destinationPickOverlay); // Feature 023: stations a map click can add as destinations.
        }

        root.Add(_moneyTexts); // Floating income texts (feature 011), above the town plates.

        // Top bar: menu, money, date, speed controls (FR-004).
        var topBar = root.Add(new Panel { Style = PanelStyle.Panel, VerticalAlignment = Alignment.Start, Height = theme.TopBarHeight, Padding = new Thickness(6, 3) });
        var bar = topBar.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        HudButtons.Add(bar.Add(new Button(null, OpenPauseMenu, "menu") { Style = ButtonStyle.Flat, Tooltip = TextRef.Of("hud.menu.tooltip"), ShortcutAction = "back" }));
        // Feature 011: the coin opens the finance window; negative cash is red.
        HudButtons.Add(bar.Add(new Button(null, OpenFinance, "coin") { Style = ButtonStyle.Flat, Tooltip = TextRef.Of("hud.money.tooltip"), ShortcutAction = "finance" }));
        var company = _session.Construction.Player;
        bar.Add(new Label(TextRef.Dynamic(
            () => company.Balance ^ ((long)_host.Currency.Code.GetHashCode(StringComparison.Ordinal) << 40) ^ (company.HasInfiniteMoney ? 1L << 62 : 0),
            s => company.HasInfiniteMoney ? s.Get("hud.money.infinite") : _host.Money.Format(company.Balance, _host.Currency, s.Culture)), TextSize.Title)
        {
            MinWidth = 110,
            ColorOf = () => company.HasInfiniteMoney ? TextColor.Accent : company.Balance < 0 ? TextColor.Negative : TextColor.Normal,
            Tooltip = TextRef.Of("hud.money.tooltip"),
        });
        bar.Add(new IconView("calendar") { Margin = new Thickness(12, 0, 0, 0), Tooltip = TextRef.Of("hud.date.tooltip") });
        bar.Add(new Label(TextRef.Dynamic(() => simulation.Date.DayNumber, s => s.FormatDate(simulation.Date)), TextSize.Title)
        {
            MinWidth = 110,
            Tooltip = TextRef.Of("hud.date.tooltip"),
        });
        bar.Add(new Spacer { Fill = true });
        HudButtons.Add(bar.Add(new Button(null, () => ToggleOverlayPanel(layers: false), "eye")
        {
            Style = ButtonStyle.Flat,
            IsSelected = () => _showVisualControls,
            Tooltip = TextRef.Of("visual.options.tooltip"),
        }));
        if (_networkOverlay is { } networkOverlay)
        {
            HudButtons.Add(bar.Add(new Button(TextRef.Of("map.layers"), () => ToggleOverlayPanel(layers: true))
            {
                Icon = "layers",
                IsSelected = () => _showLayerControls,
                Tooltip = TextRef.Of("map.layers.tooltip"),
            }));
        }

        AddLayerControls(root, _networkOverlay);
        bar.Add(new Label(TextRef.Dynamic(() => (long)runner.Speed, s => s.FormatSpeed(runner.Speed))) { Color = TextColor.Muted, Margin = new Thickness(0, 0, 8, 0) });
        HudButtons.Add(bar.Add(new Button(null, () => HandleAction("pause", false), "pause")
        {
            Style = ButtonStyle.Flat,
            IsSelected = () => runner.IsPaused,
            Tooltip = TextRef.Of("hud.pause.tooltip"),
            ShortcutAction = "pause",
        }));
        HudButtons.Add(bar.Add(SpeedButton("speed1", GameSpeed.Normal, "speedNormal", "hud.speedNormal.tooltip")));
        HudButtons.Add(bar.Add(SpeedButton("speed2", GameSpeed.Fast, "speedFast", "hud.speedFast.tooltip")));
        HudButtons.Add(bar.Add(SpeedButton("speed3", GameSpeed.VeryFast, "speedVeryFast", "hud.speedVeryFast.tooltip")));
        var fastForward = bar.Add(new Button(null, () => HandleAction("fastForward", false), "fastForward")
        {
            Style = ButtonStyle.Flat,
            IsSelected = () => runner.Speed == GameSpeed.FastForward,
            Tooltip = TextRef.Of("hud.fastForward.tooltip"),
            ShortcutAction = "fastForward",
        });
        HudButtons.Add(fastForward);
        FastForwardButton = fastForward;

        // Toolbar along the left edge (FR-005).
        var toolbar = root.Add(new Panel
        {
            Style = PanelStyle.Panel,
            HorizontalAlignment = Alignment.Start,
            VerticalAlignment = Alignment.Start,
            Width = theme.ToolbarWidth,
            Margin = new Thickness(6, theme.TopBarHeight + 8, 0, 0),
            Padding = new Thickness(4),
        });
        var tools = toolbar.Add(new StackPanel(Orientation.Vertical) { Spacing = 4 });
        HudButtons.Add(tools.Add(ToolButton("settings", () => _host.OpenSettings(), "toolbar.settings.tooltip", "settings")));
        HudButtons.Add(tools.Add(ToolButton("closeAll", () => _host.Ui.Windows.CloseAll(), "toolbar.closeAll.tooltip", "closeAllWindows")));
        HudButtons.Add(tools.Add(ToolButton("statistics", () => _host.ShowStatistics = !_host.ShowStatistics, "toolbar.statistics.tooltip", "statistics")));
        if (_session.Simulation.Vehicles.LineCount > 0)
        {
            // Prototype traffic exists only in map-less scenarios; games with a map have none until feature 012.
            HudButtons.Add(tools.Add(ToolButton("addVehicle", _session.SubmitAddVehicle, "toolbar.addVehicle.tooltip", "addVehicle")));
            HudButtons.Add(tools.Add(ToolButton("removeVehicle", _session.SubmitRemoveVehicle, "toolbar.removeVehicle.tooltip", "removeVehicle")));
        }

        // Construction tools in one column per category (playtest 2026-11-29): the first column carries a
        // button per category, shows its column and hides whichever column was open, so the five columns no
        // longer take the left edge all the time. Shortcuts keep selecting a tool of a hidden column.
        var columnTools = new StackPanel[ToolColumns.Length];
        var columnArea = root.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        columnArea.HorizontalAlignment = Alignment.Start;
        columnArea.VerticalAlignment = Alignment.Start;
        columnArea.Margin = new Thickness(12 + theme.ToolbarWidth, theme.TopBarHeight + 8, 0, 0);
        for (var i = 0; i < ToolColumns.Length; i++)
        {
            var index = i;
            var panel = columnArea.Add(new Panel
            {
                Style = PanelStyle.Panel,
                VerticalAlignment = Alignment.Start,
                Width = theme.ToolbarWidth,
                Padding = new Thickness(4),
                VisibleWhen = () => _openColumn == index,
            });
            columnTools[i] = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 4 });
        }

        var roadTools = columnTools[(int)ToolColumn.Roads];
        var stationTools = columnTools[(int)ToolColumn.Stations];
        var railTools = columnTools[(int)ToolColumn.Rail];
        var terminalTools = columnTools[(int)ToolColumn.Terminals];
        foreach (var tool in ConstructionTool.All)
        {
            var button = ToolButton(tool.Id, () => ToggleTool(tool.ActionId), $"tool.{tool.Id}.tooltip", tool.ActionId);
            button.IsSelected = () => _tools.Active == tool;
            HudButtons.Add(columnTools[(int)tool.Column].Add(button));
        }

        // The demolition tool also sits in every other construction column, so removing something does
        // not mean opening the terrain column first.
        foreach (var column in ToolColumns)
        {
            if (column == ConstructionTool.Clear.Column)
            {
                continue;
            }

            var clear = ToolButton(ConstructionTool.Clear.Id, () => ToggleTool(ConstructionTool.Clear.ActionId),
                $"tool.{ConstructionTool.Clear.Id}.tooltip", ConstructionTool.Clear.ActionId);
            clear.IsSelected = () => _tools.Active == ConstructionTool.Clear;
            HudButtons.Add(columnTools[(int)column].Add(clear));
        }

        // One button per construction category: it opens its column, or closes it when it is the open one.
        // The icon is named after the column ("groupTerrain", "groupRoads"...).
        foreach (var column in ToolColumns)
        {
            var chosen = column;
            var button = ToolButton($"group{chosen}", () => ToggleColumn(chosen), $"toolbar.column.{ColumnKey(chosen)}.tooltip");
            button.IsSelected = () => _openColumn == (int)chosen;
            HudButtons.Add(tools.Add(button));
        }

        var stationRules = _session.Simulation.Stations?.Rules ?? Talt.Core.Stations.StationRules.Default;
        HudButtons.Add(stationTools.Add(new Button(null, () => HandleAction("warehouseSize", false), "warehouseSize")
        {
            Style = ButtonStyle.Flat,
            Tooltip = TextRef.Dynamic(
                () => StationToolOptions.Version,
                s => s.Format("tool.warehouseSize.tooltip", ("size", s.Get(stationRules.Warehouses[StationToolOptions.SizeIndex(stationRules)].NameKey)))),
            ShortcutAction = "warehouseSize",
            Height = 36,
        }));

        HudButtons.Add(tools.Add(ToolButton("undo", () => HandleAction("undoConstruction", false), "tool.undo.tooltip", "undoConstruction")));
        HudButtons.Add(railTools.Add(OptionButton("railType", () => RailToolOptions.Version,
            s => s.Format("tool.railType.tooltip", ("type", s.Get(_session.Construction.RailRules.Types[RailToolOptions.TypeFor(_session.Construction)].NameKey))))));
        HudButtons.Add(railTools.Add(OptionButton("signalKind", () => RailToolOptions.Version,
            s => s.Format("tool.signalKind.tooltip", ("kind", s.Get($"rail.signal.{RailToolOptions.Signal}"))))));
        HudButtons.Add(railTools.Add(OptionButton("railStationShape", () => RailToolOptions.Version,
            s => s.Format("tool.railStationShape.tooltip",
                ("platforms", RailToolOptions.Platforms.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("length", RailToolOptions.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("axis", s.Get(RailToolOptions.Axis == 0 ? "rail.axis.x" : "rail.axis.z"))))));
        if (_session.Simulation.Trains is not null)
        {
            HudButtons.Add(railTools.Add(ToolButton("trains", OpenTrains, "toolbar.trains.tooltip", "trains")));
        }
        if (_session.RoadVehicles is not null)
        {
            HudButtons.Add(stationTools.Add(ToolButton("lines", OpenLines, "toolbar.lines.tooltip", "lines")));
        }

        if (_demandOverlay is not null)
        {
            var overlayButton = ToolButton("demand", ToggleDemandOverlay, "toolbar.demand.tooltip", "demandOverlay");
            overlayButton.IsSelected = () => _demandOverlay.Visible;
            HudButtons.Add(stationTools.Add(overlayButton));
        }

        // The hint of the map-pick modes (feature 023) above the notifications.
        root.Add(new Panel
        {
            Style = PanelStyle.Panel,
            HorizontalAlignment = Alignment.Center,
            VerticalAlignment = Alignment.Start,
            Margin = new Thickness(0, theme.TopBarHeight + 8, 0, 0),
            Padding = new Thickness(10, 4),
            VisibleWhen = () => IsPickMode,
        }).Add(new Label(TextRef.Dynamic(PickHintVersion, PickHint)) { Wrap = true, Width = 520 });
        var typeButton = new Button(null, () => HandleAction("roadType", false), "roadType")
        {
            Style = ButtonStyle.Flat,
            Tooltip = TextRef.Dynamic(
                () => RoadToolOptions.Version + (_session.Construction.Year * 1000L),
                s => s.Format("tool.roadType.tooltip", ("type", s.Get($"road.type.{_session.Construction.RoadRules.Types[RoadToolOptions.TypeFor(_session.Construction)].Id}")))),
            ShortcutAction = "roadType",
            Height = 36,
        };
        HudButtons.Add(roadTools.Add(typeButton));

        // Notifications at the bottom centre (FR-007).
        _messages.HorizontalAlignment = Alignment.Center;
        _messages.VerticalAlignment = Alignment.End;
        _messages.Margin = new Thickness(0, 0, 0, 24);
        root.Add(_messages);
        root.Add(_cursorLabel);
        return root;
    }

    private void ToggleOverlayPanel(bool layers)
    {
        if (layers)
        {
            _showLayerControls = !_showLayerControls;
        }
        else
        {
            _showVisualControls = !_showVisualControls;
        }
    }

    private void AddLayerControls(Panel root, NetworkOverlay? overlay)
    {
        var panel = root.Add(new Panel
        {
            Style = PanelStyle.Panel, HorizontalAlignment = Alignment.End, VerticalAlignment = Alignment.Start,
            Margin = new Thickness(0, _host.Ui.Theme.TopBarHeight + 8, 8, 0), Padding = new Thickness(8),
            VisibleWhen = () => _showVisualControls || (overlay is not null && (_showLayerControls || overlay.Traffic || overlay.Routes)),
        }).Add(new StackPanel { Spacing = 4 });
        AddVisualControls(panel);
        if (overlay is null)
        {
            return;
        }

        var buttons = panel.Add(new StackPanel { Spacing = 3, VisibleWhen = () => _showLayerControls });
        buttons.Add(new Button(TextRef.Of("map.routes"), () => overlay.Routes = !overlay.Routes) { Icon = "lines", IsSelected = () => overlay.Routes });
        buttons.Add(new Button(TextRef.Of("map.areas"), () => overlay.Areas = !overlay.Areas) { Icon = "catchment", IsSelected = () => overlay.Areas });
        buttons.Add(new Button(TextRef.Of("map.traffic"), () => overlay.Traffic = !overlay.Traffic) { Icon = "heatmap", IsSelected = () => overlay.Traffic });
        if (_stationLabels is { } stationLabels)
        {
            buttons.Add(new Button(TextRef.Of("map.stations"), () => stationLabels.ShowNames = !stationLabels.ShowNames)
            {
                Icon = "label",
                IsSelected = () => stationLabels.ShowNames,
                Tooltip = TextRef.Of("map.stations.tooltip"),
            });
            buttons.Add(new Button(TextRef.Of("map.stationCargo"), () => stationLabels.ShowCargo = !stationLabels.ShowCargo)
            {
                Icon = "cargo.goods",
                IsSelected = () => stationLabels.ShowCargo,
                Tooltip = TextRef.Of("map.stationCargo.tooltip"),
            });
        }

        buttons.Add(new Button(TextRef.Of("map.depots"), () => _depotLabels.ShowNames = !_depotLabels.ShowNames)
        {
            Icon = "depot",
            IsSelected = () => _depotLabels.ShowNames,
            Tooltip = TextRef.Of("map.depots.tooltip"),
        });
        panel.Add(new Label(TextRef.Of("map.routing"), TextSize.Small) { VisibleWhen = () => overlay.Routes && overlay.Routing });
        panel.Add(new Label(TextRef.Of("map.routeGap"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Routes && overlay.HasGaps, Color = TextColor.Negative,
        });
        panel.Add(new Label(TextRef.Of("map.routes.empty"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Routes && !overlay.Routing && !overlay.HasLines,
        });
        panel.Add(new Label(TextRef.Of("map.routes.noPath"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Routes && !overlay.Routing && overlay.HasLines && !overlay.RouteCentre.HasValue,
        });
        panel.Add(new Label(TextRef.Of("map.routes.offscreen"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Routes && !overlay.Routing && overlay.RouteCentre.HasValue && !overlay.RoutesInView,
        });
        panel.Add(new Button(TextRef.Of("map.routes.locate"), () => CentreOnSegment(overlay.RouteCentre))
        {
            Icon = "locate",
            VisibleWhen = () => overlay.Routes && !overlay.Routing && overlay.RouteCentre.HasValue,
        });
        var history = _session.Simulation.Traffic!;
        panel.Add(new Label(TextRef.Dynamic(() => history.Year * 12 + history.Month,
            s => history.Month == 0 ? s.Get("map.traffic.unavailable") :
                s.Format("map.traffic.period", ("month", s.Get($"month.{history.Month}")), ("year", history.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)))), TextSize.Small)
        {
            VisibleWhen = () => overlay.Traffic,
        });
        panel.Add(new Label(TextRef.Of("map.traffic.empty"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Traffic && history.Month > 0 && history.Completed.Count == 0,
        });
        panel.Add(new Label(TextRef.Of("map.traffic.offscreen"), TextSize.Small)
        {
            VisibleWhen = () => overlay.Traffic && overlay.TrafficCentre.HasValue && !overlay.TrafficInView,
        });
        panel.Add(new Button(TextRef.Of("map.traffic.locate"), () => CentreOnSegment(overlay.TrafficCentre))
        {
            Icon = "locate",
            VisibleWhen = () => overlay.Traffic && overlay.TrafficCentre.HasValue,
        });
        var bands = panel.Add(new StackPanel(Orientation.Horizontal)
        {
            Spacing = 4, VisibleWhen = () => overlay.Traffic && history.Completed.Count > 0,
        });
        for (var band = 0; band < NetworkOverlay.HeatColors.Length; band++)
        {
            var swatch = bands.Add(new Meter(() => 1f, MeterColoring.Fixed)
            {
                Width = 12, Height = 9, VerticalAlignment = Alignment.Center, FixedColor = NetworkOverlay.HeatColors[band],
            });
            swatch.Tooltip = TextRef.Of("map.traffic");
            bands.Add(new Label(TextRef.Of($"map.traffic.band{band}"), TextSize.Small));
        }
    }

    /// <summary>The visual options: trees, buildings and decoration, see-through or hidden (saved in the settings).</summary>
    private void AddVisualControls(StackPanel panel)
    {
        var section = panel.Add(new StackPanel { Spacing = 3, VisibleWhen = () => _showVisualControls });
        section.Add(new Label(TextRef.Of("visual.heading"), TextSize.Small));
        VisualButtons.Add(section.Add(ModeButton("visual.trees", () => _host.Settings.Trees, mode => _host.Settings.Trees = mode)));
        VisualButtons.Add(section.Add(ModeButton("visual.buildings", () => _host.Settings.Buildings, mode => _host.Settings.Buildings = mode)));
        VisualButtons.Add(section.Add(ModeButton("visual.decor", () => _host.Settings.Decor, mode => _host.Settings.Decor = mode)));
        section.Add(new Label(TextRef.Of("visual.note"), TextSize.Small) { Wrap = true, Width = 190, Color = TextColor.Muted });
    }

    /// <summary>A button showing the current mode; each click moves to the next one and saves it.</summary>
    private Button ModeButton(string labelKey, Func<SceneryMode> get, Action<SceneryMode> set)
    {
        var tooltipKey = labelKey + ".tooltip";
        return new Button(TextRef.Dynamic(() => (long)get(), s => s.Format(labelKey, ("mode", s.Get(ModeKey(get()))))), () =>
        {
            set(get() switch
            {
                SceneryMode.Normal => SceneryMode.Transparent,
                SceneryMode.Transparent => SceneryMode.Hidden,
                _ => SceneryMode.Normal,
            });
            _host.ApplySettings();
        }, "eye")
        {
            Tooltip = TextRef.Dynamic(() => (long)get(), s => s.Format(tooltipKey, ("mode", s.Get(ModeKey(get()))))),
        };
    }

    private static string ModeKey(SceneryMode mode) => mode switch
    {
        SceneryMode.Transparent => "visual.mode.transparent",
        SceneryMode.Hidden => "visual.mode.hidden",
        _ => "visual.mode.normal",
    };

    /// <summary>Road and rail tools draw their preview as a blue path with a dark edge (play-test review).</summary>
    private static bool IsPathPreview(ConstructionTool? tool) =>
        tool is { Removes: false } && (tool.IsPath || (tool.IsRail && !tool.IsStation && !tool.IsDepot));

    private void CentreOnSegment(Vector3? centre)
    {
        if (centre is { } position)
        {
            _follow.Stop();
            _camera.Target = position;
            _camera.Distance = Math.Min(_camera.Distance, 65f);
        }
    }

    /// <summary>The fast-forward button, shown only when fast forward is unlocked (US1-4).</summary>
    internal Button FastForwardButton { get; private set; } = null!;

    /// <summary>Applies settings that change the HUD (fast-forward unlock).</summary>
    public void ApplySettings(PlayerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _session.Runner.SetFastForwardUnlocked(settings.FastForwardUnlocked);
        FastForwardButton.Visible = settings.FastForwardUnlocked;
    }

    private Button SpeedButton(string icon, GameSpeed speed, string action, string tooltip) =>
        new(null, () => HandleAction(action, false), icon)
        {
            Style = ButtonStyle.Flat,
            IsSelected = () => _session.Runner.Speed == speed,
            Tooltip = TextRef.Of(tooltip),
            ShortcutAction = action,
        };

    /// <summary>Shows or hides the unserved demand overlay (feature 013).</summary>
    private void ToggleDemandOverlay()
    {
        if (_demandOverlay is not null)
        {
            _demandOverlay.Visible = !_demandOverlay.Visible;
        }
    }
    private Button OptionButton(string action, Func<long> version, Func<Strings, string> text) =>
        new(null, () => HandleAction(action, false), action)
        {
            Style = ButtonStyle.Flat,
            Tooltip = TextRef.Dynamic(version, text),
            ShortcutAction = action,
            Height = 36,
        };

    private static Button ToolButton(string icon, Action onClick, string tooltip, string? action = null) =>
        new(null, onClick, icon)
        {
            Style = ButtonStyle.Flat,
            Tooltip = TextRef.Of(tooltip),
            ShortcutAction = action,
            Height = 36,
        };

    /// <summary>The toolbar columns, in the order of the category buttons.</summary>
    private static string ColumnKey(ToolColumn column) => column switch
    {
        ToolColumn.Roads => "roads",
        ToolColumn.Stations => "stations",
        ToolColumn.Rail => "rail",
        ToolColumn.Terminals => "terminals",
        _ => "terrain",
    };

    /// <summary>Shows a construction column, hiding the one that was open; on the open one, hides them all.</summary>
    private void ToggleColumn(ToolColumn column) =>
        _openColumn = _openColumn == (int)column ? -1 : (int)column;

    private void ToggleTool(string actionId)
    {
        ConstructionTool? chosen = null;
        foreach (var tool in ConstructionTool.All)
        {
            if (tool.ActionId == actionId)
            {
                chosen = tool;
            }
        }

        _tools.Select(_tools.Active == chosen ? null : chosen);
        if (_tools.Active is not null)
        {
            _selected = PickResult.None;

            // A shortcut also shows a tool of a hidden column; the demolition tool is in every column, so it
            // keeps whichever column is open.
            if (!(_tools.Active == ConstructionTool.Clear && _openColumn >= 0))
            {
                _openColumn = (int)_tools.Active.Column;
            }
        }

        SyncRailStationOptions();
        SyncPathOptions();
    }

    /// <summary>
    /// Keeps the path options window (playtest 2026-11-30) open exactly while the track, road or motorway tool is active,
    /// remade when the tool changes between rail and road; closing it puts the tool away, like the station options.
    /// </summary>
    private void SyncPathOptions()
    {
        var active = _tools.Active is { UsesPathOptions: true } tool ? tool : null;
        if (_pathOptions is { } open && _host.Ui.Windows.IsOpen(open) && (active is null || active.IsRail != _pathOptionsTool?.IsRail))
        {
            _pathOptionsTool = null; // Not a close by the player: the tool stays.
            _host.Ui.Windows.Close(open);
            _pathOptions = null;
        }

        if (active is null || (_pathOptions is { } current && _host.Ui.Windows.IsOpen(current)))
        {
            return;
        }

        var window = PathToolWindow.Create(_host.Ui, active.IsRail, _session.Construction.RailRules);
        var opened = _host.Ui.Windows.Open(window);
        _pathOptions = opened;
        _pathOptionsTool = active;
        if (opened == window)
        {
            window.Closed += closed =>
            {
                if (_pathOptions != closed)
                {
                    return;
                }

                _pathOptions = null;
                if (_pathOptionsTool is { } owner && _tools.Active == owner)
                {
                    _tools.Select(null); // Closing the options leaves the tool, so its button goes dark.
                }

                _pathOptionsTool = null;
            };
        }
    }

    /// <summary>
    /// Keeps the rail station options window and the station tool together (playtest review C): the window is open
    /// exactly while the tool is active, so putting the tool away (its button, another tool, Esc or a right click)
    /// closes it, and closing it (its X or Esc) puts the tool away instead of leaving its button lit.
    /// </summary>
    private void SyncRailStationOptions()
    {
        if (_tools.Active == ConstructionTool.RailStation)
        {
            OpenRailStationOptions();
        }
        else if (_railStationOptions is { } window && _host.Ui.Windows.IsOpen(window))
        {
            _host.Ui.Windows.Close(window);
        }
    }

    /// <summary>Opens (or focuses) the rail station options window (playtest review C).</summary>
    private void OpenRailStationOptions()
    {
        var stationRules = _session.Simulation.Stations?.Rules ?? Talt.Core.Stations.StationRules.Default;
        var window = RailStationWindow.Create(_host.Ui, stationRules, _session.Construction.RailRules);
        var opened = _host.Ui.Windows.Open(window);
        if (opened == window)
        {
            window.Closed += closed =>
            {
                if (_railStationOptions == closed)
                {
                    _railStationOptions = null;
                }

                if (_tools.Active == ConstructionTool.RailStation)
                {
                    _tools.Select(null); // Closing the options leaves the tool, so its button goes dark.
                }
            };
        }

        _railStationOptions = opened;
    }

    /// <summary>
    /// The "rotate placement" key turns the station the rail station tool would build, and its preview with it.
    /// Other placements take their orientation from the map (a stop sits on its road, depots face their road or
    /// track, docks and airports have no orientation), so there is nothing else to turn yet.
    /// </summary>
    private void RotatePlacement()
    {
        if (_tools.Active == ConstructionTool.RailStation)
        {
            RailToolOptions.Rotate();
        }
    }

    /// <summary>Feeds the tile under the cursor to the tool, plans the preview and places the cost label.</summary>
    private void UpdateTool(Vector2 cursor, bool overWorld)
    {
        var terrain = _pickContext.Terrain;
        _tools.Hover(overWorld && terrain.Kind != PickKind.None ? (terrain.TileX, terrain.TileZ) : null);
        var state = _session.Construction;
        var stations = _session.Simulation.Stations;
        var highlightKey = (_session.CatchmentStationId, stations?.Version ?? 0, _session.CatchmentVersion);
        var toolChanged = _tools.UpdatePreview(state);
        if (toolChanged || (!_tools.HasPreview && highlightKey != _highlightKey))
        {
            UpdateGhostArea();
            _highlightKey = highlightKey;
            _boxesVersion++;
            _catchment.Reset();
            if (_tools.HasPreview)
            {
                _previewBoxes.Build(_tools.Preview, _tools.PreviewResult.Succeeded, state.Map, _host.Ui.Theme,
                    _tools.Active?.Removes == true, IsPathPreview(_tools.Active));
                if (ToolCatchment.TryPreview(_tools.Active, state, stations, _tools.Preview, _catchment))
                {
                    _previewBoxes.AppendArea(_catchment.Tiles, state.Map, _host.Ui.Theme);
                }
            }
            else
            {
                _previewBoxes.Clear();
                if (stations is not null && _session.CatchmentStationId >= 0)
                {
                    _highlightTiles.Clear();
                    stations.CatchmentTiles(_session.CatchmentStationId, _highlightTiles);
                    _previewBoxes.AppendArea(_highlightTiles, state.Map, _host.Ui.Theme);
                }
            }
        }

        _cursorLabel.Visible = _tools.HasPreview && overWorld;
        var scale = _host.Ui.Scale;
        _cursorLabel.Margin = new Thickness((cursor.X / scale) + 18, (cursor.Y / scale) + 18, 0, 0);
    }

    /// <summary>
    /// Marks the tiles under the active tool's preview (plus a small margin) so their trees are drawn
    /// see-through: while building, the ground and the ghost must be visible. The area is the cursor
    /// tile, the dragged area and the bounds of the planned changes.
    /// </summary>
    private void UpdateGhostArea()
    {
        if (_tools.Active is null || !_tools.HasPreview)
        {
            GhostArea = null;
            return;
        }

        int x0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, z1 = int.MinValue;
        if (_tools.HoverTile is { } hover)
        {
            (x0, z0, x1, z1) = (hover.X, hover.Z, hover.X, hover.Z);
        }

        if (_tools.Preview.HasArea)
        {
            var area = _tools.Preview.Area;
            (x0, z0, x1, z1) = (Math.Min(x0, area.X0), Math.Min(z0, area.Z0), Math.Max(x1, area.X1), Math.Max(z1, area.Z1));
        }

        var width = _session.Construction.Map.Width;
        foreach (var change in _tools.Preview.Changes)
        {
            var x = change.Index % width;
            var z = change.Index / width;
            (x0, z0, x1, z1) = (Math.Min(x0, x), Math.Min(z0, z), Math.Max(x1, x), Math.Max(z1, z));
        }

        foreach (var problem in _tools.Preview.Problems)
        {
            var x = problem.Index % width;
            var z = problem.Index / width;
            (x0, z0, x1, z1) = (Math.Min(x0, x), Math.Min(z0, z), Math.Max(x1, x), Math.Max(z1, z));
        }

        if (x0 > x1)
        {
            GhostArea = null;
            return;
        }

        const int Margin = 2;
        GhostArea = (x0 - Margin, z0 - Margin, x1 + Margin, z1 + Margin);
    }

    private Panel BuildCursorLabel()
    {
        var panel = new Panel
        {
            Style = PanelStyle.Panel,
            HorizontalAlignment = Alignment.Start,
            VerticalAlignment = Alignment.Start,
            Padding = new Thickness(6, 3),
            Visible = false,
        };
        panel.Add(new Label(TextRef.Dynamic(
            () => _tools.PreviewVersion ^ ((long)_host.Currency.Code.GetHashCode(StringComparison.Ordinal) << 32),
            ComposeCursorText)));
        return panel;
    }

    /// <summary>"Cost: $1,250" and, when refused, the reason (US1).</summary>
    private string ComposeCursorText(Strings s)
    {
        var plan = _tools.Preview;
        var cost = s.Format("construction.cost", ("cost", _host.Money.Format(plan.Cost, _host.Currency, s.Culture)));
        if (plan.RatingChange != 0)
        {
            // Feature 008: demolishing town property or trees lowers the towns' rating of the company.
            cost = s.Format("construction.costAndRating", ("cost", cost), ("change", plan.RatingChange.ToString(s.Culture)));
        }

        var reason = _tools.PreviewResult.ReasonCode;
        var text = _tools.PreviewResult.Succeeded || reason is null
            ? cost
            : s.Format("construction.costAndReason", ("cost", cost), ("reason", s.Get($"construction.reason.{reason}")));
        if ((_tools.Active is { IsStation: true, Removes: false } && _tools.Active != ConstructionTool.Warehouse)
            || _tools.Active == ConstructionTool.RailStation || _tools.Active is { IsStationTerminal: true })
        {
            // Feature 010 (US1): what the station would receive and accept.
            var content = _session.Simulation.Content;
            // One line: the cursor label does not wrap, so '\n' would show as an unknown glyph (hand test 2026-11-25).
            text += " · " + s.Format("station.preview.receives", ("cargos", StationWindow.CargoList(s, content, _catchment.Receives)))
                + " · " + s.Format("station.preview.accepts", ("cargos", StationWindow.CargoList(s, content, _catchment.Accepts)));
        }

        return text;
    }

    private Panel BuildPauseMenu()
    {
        var overlay = new Panel { Style = PanelStyle.Overlay };
        var panel = overlay.Add(new Panel { Style = PanelStyle.Panel, HorizontalAlignment = Alignment.Center, VerticalAlignment = Alignment.Center, Width = 320, Padding = new Thickness(18) });
        var column = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 10 });
        column.Add(new Label(TextRef.Of("pause.title"), TextSize.Heading) { TextAlignment = Alignment.Center });
        column.Add(new Button(TextRef.Of("pause.resume"), ClosePauseMenu) { Icon = "start", Style = ButtonStyle.Menu, TextSize = TextSize.Title, ShortcutAction = "back", Tooltip = TextRef.Of("pause.resume.tooltip") });
        column.Add(new Button(TextRef.Of("pause.save"), _host.OpenSaveWindow) { Icon = "save", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        column.Add(new Button(TextRef.Of("pause.load"), _host.OpenLoadWindow) { Icon = "load", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        if (_session.Simulation.News is { } news)
        {
            column.Add(new Button(TextRef.Of("news.title"), () =>
            {
                ClosePauseMenu();
                _host.Ui.Windows.Open(NewsWindow.Create(news, _host));
            }) { Icon = "news", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        }

        column.Add(new Button(TextRef.Of("pause.flow"), OpenFlow)
        {
            Icon = "factory",
            Style = ButtonStyle.Menu,
            TextSize = TextSize.Title,
            Tooltip = TextRef.Of("pause.flow.tooltip"),
            ShortcutAction = "flow",
        });
        column.Add(new Button(TextRef.Of("pause.settings"), _host.OpenSettings) { Icon = "settings", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        column.Add(new Button(TextRef.Of("pause.reportBug"), _host.OpenBugReport) { Icon = "bug", Style = ButtonStyle.Menu, TextSize = TextSize.Title, Tooltip = TextRef.Of("menu.reportBug.tooltip") });
        column.Add(new Button(TextRef.Of("pause.mainMenu"), _host.ShowMainMenu) { Icon = "home", Style = ButtonStyle.Menu, TextSize = TextSize.Title, Tooltip = TextRef.Of("pause.mainMenu.tooltip") });
        column.Add(new Button(TextRef.Of("pause.quit"), _host.Quit) { Icon = "exit", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        return overlay;
    }

    GameSession IVehicleUi.Session => _session;

    TableCell IVehicleUi.MoneyCell(long amount, Strings s) =>
        new(null, MoneyFormatter.DisplayAmount(amount, _host.Currency), "C", _host.Money.FormatFor(_host.Currency, s.Culture));

    string IVehicleUi.Money(long amount, Strings s) => _host.Money.Format(amount, _host.Currency, s.Culture);

    /// <summary>Opens (or focuses) a road vehicle's window (feature 012).</summary>
    public void OpenVehicle(int vehicleId)
    {
        if (_session.RoadVehicles is null)
        {
            return;
        }

        _host.Audio.PlayVehicleOpened(vehicleId);
        var window = VehicleWindow.Create(this, vehicleId);
        var opened = _host.Ui.Windows.Open(window);
        if (opened == window)
        {
            _follow.Attach(window, () => RoadVehiclePosition(vehicleId));
            TrackVehicleWindow(window, new VehicleRef(FleetKind.Road, vehicleId));
            window.Closed += _ =>
            {
                if (_selected.Kind == PickKind.Vehicle && _selected.VehicleId == vehicleId)
                {
                    _selected = PickResult.None;
                }

                EndPickModesFor(new VehicleRef(FleetKind.Road, vehicleId));
            };
        }
    }

    /// <summary>Opens (or focuses) a train's window (feature 015).</summary>
    public void OpenIntermodalVehicle(int vehicleId)
    {
        if (_session.Simulation.Intermodal?.Find(vehicleId) is not null)
        {
            var window = TerminalWindows.Vehicle(this, vehicleId);
            if (_host.Ui.Windows.Open(window) == window)
            {
                _follow.Attach(window, () => IntermodalPosition(vehicleId));
                TrackVehicleWindow(window, new VehicleRef(FleetKind.Intermodal, vehicleId));
                window.Closed += _ =>
                {
                    if (_selected.Kind == PickKind.IntermodalVehicle && _selected.VehicleId == vehicleId)
                    {
                        _selected = PickResult.None;
                    }

                    EndPickModesFor(new VehicleRef(FleetKind.Intermodal, vehicleId));
                };
            }
        }
    }

    public void OpenTrain(int trainId)
    {
        if (_session.Simulation.Trains is not null)
        {
            _host.Audio.PlayVehicleOpened(AudioMixer.TrainKey(trainId));
            var window = TrainWindow.Create(this, trainId);
            if (_host.Ui.Windows.Open(window) == window)
            {
                _follow.Attach(window, () => _session.TryGetTrainPosition(trainId, out var position) ? position : FleetVehicleTilePosition(rail: true, trainId));
                TrackVehicleWindow(window, new VehicleRef(FleetKind.Train, trainId));
                window.Closed += _ => EndPickModesFor(new VehicleRef(FleetKind.Train, trainId));
            }
        }
    }

    /// <summary>Opens (or focuses) a rail depot's window (feature 015).</summary>
    public void OpenRailDepot(int depotId)
    {
        if (_session.Simulation.Trains is not null)
        {
            _host.Ui.Windows.Open(RailDepotWindow.Create(this, depotId));
        }
    }

    /// <summary>Opens the list of trains (feature 015).</summary>
    public void OpenTrains()
    {
        if (_session.Simulation.Trains is not null)
        {
            _host.Ui.Windows.Open(TrainsWindow.Create(this));
        }
    }

    /// <summary>Opens (or focuses) a depot's window (feature 012).</summary>
    public void OpenDepot(int depotId)
    {
        if (_session.RoadVehicles is not null)
        {
            _host.Ui.Windows.Open(DepotWindow.Create(this, depotId));
        }
    }

    /// <summary>Opens (or focuses) a route's read-only window (feature 023).</summary>
    public void OpenRoute(int listId)
    {
        if (_session.RoadVehicles is not null)
        {
            _host.Ui.Windows.Open(RouteWindow.Create(this, listId));
        }
    }

    /// <summary>Draws on the map the route of the vehicle whose window is nearest the front (none without one).</summary>
    private void FocusFrontVehicleRoute()
    {
        if (_networkOverlay is not { } overlay)
        {
            return;
        }

        var windows = _host.Ui.Windows;
        for (var i = windows.Count - 1; i >= 0; i--)
        {
            if (_vehicleWindows.TryGetValue(windows[i], out var vehicle))
            {
                overlay.FocusList = VehicleDestinations.ListIdOf(_session.Simulation, vehicle);
                overlay.FocusModes = ModesOf(vehicle);
                return;
            }
        }

        overlay.FocusList = -1;
    }

    /// <summary>The overlay mode bit of a vehicle (see <see cref="NetworkOverlay.FocusModes"/>).</summary>
    private int ModesOf(VehicleRef vehicle)
    {
        var simulation = _session.Simulation;
        switch (vehicle.Kind)
        {
            case FleetKind.Road when simulation.RoadVehicles is { } road && road.SlotOf(vehicle.Id) is var slot && slot >= 0:
                return road.ModelAt(slot).Kind == Talt.Core.Stations.StationPieceKind.Bus ? 1 : 2;
            case FleetKind.Train when simulation.Trains?.Find(vehicle.Id) is { } train:
                return train.Electric ? 8 : 4;
            case FleetKind.Intermodal when simulation.Intermodal?.Find(vehicle.Id) is { } craft:
                return _session.Construction.Terminals.Rules.Models[craft.Model].IsAircraft ? 32 : 16;
            default:
                return 0;
        }
    }

    /// <summary>Remembers an open vehicle window, for its route button and the route drawn on the map.</summary>
    private void TrackVehicleWindow(UiWindow window, VehicleRef vehicle)
    {
        _vehicleWindows[window] = vehicle;
        window.Closed += closed => _vehicleWindows.Remove(closed);
    }

    void IVehicleUi.OpenVehicleRoute(VehicleRef vehicle)
    {
        foreach (var (window, shown) in _vehicleWindows)
        {
            if (shown == vehicle)
            {
                OpenCompanionRoute(window, vehicle);
                return;
            }
        }

        OpenRoute(VehicleDestinations.ListIdOf(_session.Simulation, vehicle));
    }

    /// <summary>
    /// Opens the route of a vehicle beside its window (its route button), and closes it with the last vehicle window that opened it (unless
    /// it was pinned). A route window the player opened is left alone.
    /// </summary>
    private void OpenCompanionRoute(UiWindow vehicleWindow, VehicleRef vehicle)
    {
        if (_session.RoadVehicles is not { } road)
        {
            return;
        }

        var listId = VehicleDestinations.ListIdOf(_session.Simulation, vehicle);
        if (!road.Lists.Exists(listId))
        {
            return;
        }

        var windows = _host.Ui.Windows;
        var route = windows.FindByKey($"route:{listId}");
        if (route is null)
        {
            route = RouteWindow.Create(this, listId);
            route.PlaceBeside = vehicleWindow;
            windows.Open(route);
            _companionRoutes[route] = [];
            route.Closed += closed => _companionRoutes.Remove(closed);
        }

        windows.BringToFront(route);
        if (!_companionRoutes.TryGetValue(route, out var holders) || !holders.Add(vehicleWindow))
        {
            return; // Opened by the player, or already held by this vehicle window.
        }

        var companion = route;
        vehicleWindow.Closed += closed =>
        {
            if (!_companionRoutes.TryGetValue(companion, out var left) || !left.Remove(closed) || left.Count > 0)
            {
                return;
            }

            if (companion.Pinned)
            {
                _companionRoutes.Remove(companion); // Pinned: the player keeps it.
            }
            else
            {
                windows.Close(companion);
            }
        };
    }

    /// <summary>Opens the window of a road vehicle, train, ship or aircraft.</summary>
    public void OpenVehicleRef(VehicleRef vehicle)
    {
        switch (vehicle.Kind)
        {
            case FleetKind.Road:
                OpenVehicle(vehicle.Id);
                break;
            case FleetKind.Train:
                OpenTrain(vehicle.Id);
                break;
            default:
                OpenIntermodalVehicle(vehicle.Id);
                break;
        }
    }

    private void LocateIntermodal(int id)
    {
        if (_session.Simulation.Intermodal?.Find(id) is { } vehicle)
        {
            _follow.Stop();
            _camera.Target = new Vector3(vehicle.X / 65536f, vehicle.Altitude / 65536f, vehicle.Z / 65536f);
            OpenIntermodalVehicle(id);
        }
    }

    private void LocateFleetVehicle(bool rail, int id)
    {
        var position = FleetVehicleTilePosition(rail, id);
        if (rail)
        {
            OpenTrain(id);
        }
        else
        {
            OpenVehicle(id);
        }

        if (position is { } p)
        {
            _follow.Stop();
            _camera.Target = new Vector3(p.X, _session.Heightmap.Get(p.X, p.Z), p.Z);
        }
    }

    /// <summary>Where a road vehicle or train is in the simulation (its lane or its depot), or null when it is gone.</summary>
    private Vector3? FleetVehicleTilePosition(bool rail, int id)
    {
        var tile = -1;
        var offset = Vector2.Zero;
        if (rail && _session.Simulation.Trains is { } trains && trains.Find(id) is { } train)
        {
            if (train.StepCount > 0)
            {
                tile = train.StepFrom(train.HeadStep);
                offset = OffsetAlongLink(train.StepDir(train.HeadStep), train.HeadOffset);
            }
            else if (trains.Depots.IndexOf(train.Depot) is var depot && depot >= 0)
            {
                tile = trains.Depots.TileAt(depot);
            }
        }
        else if (!rail && _session.RoadVehicles is { } vehicles && vehicles.SlotOf(id) is var slot && slot >= 0)
        {
            var state = vehicles.StateAt(slot);
            if (state.Lane >= 0)
            {
                tile = state.Lane / 8;
                offset = OffsetAlongLink(state.Lane & 7, state.S);
            }
            else if (vehicles.Depots.SlotOf(vehicles.DepotAt(slot)) is var depot && depot >= 0)
            {
                tile = vehicles.Depots.TileAt(depot);
            }
        }

        if (tile < 0)
        {
            return null;
        }

        var width = _session.Construction.Map.Width;
        return new Vector3((tile % width) + 0.5f + offset.X, 0f, (tile / width) + 0.5f + offset.Y);
    }

    /// <summary>Where a road vehicle is drawn this frame, or its simulated place when it is not drawn; null when it is gone.</summary>
    private Vector3? RoadVehiclePosition(int id)
    {
        if (_session.RoadVehicles is not { } vehicles || vehicles.SlotOf(id) < 0)
        {
            return null;
        }

        var ids = _session.InstanceIds;
        for (var v = 0; v < ids.Length; v++)
        {
            if (ids[v] == id)
            {
                var position = _session.Instances[v].Position;
                return new Vector3(position.X, position.Y, position.Z);
            }
        }

        return FleetVehicleTilePosition(rail: false, id);
    }

    /// <summary>Where a ship or aircraft is drawn this frame; null when it is gone.</summary>
    private Vector3? IntermodalPosition(int id)
    {
        foreach (var pose in _session.IntermodalPoses)
        {
            if (pose.Id == id)
            {
                return pose.Position;
            }
        }

        return _session.Simulation.Intermodal?.Find(id) is { } vehicle
            ? new Vector3(vehicle.X / 65536f, vehicle.Altitude / 65536f, vehicle.Z / 65536f)
            : null;
    }

    /// <summary>The middle of an industry's footprint; null when it has closed.</summary>
    private Vector3? IndustryPosition(int industryId)
    {
        var industries = _session.Simulation.Industries;
        var slot = industries.SlotOf(industryId);
        if (slot < 0 || !industries.FootprintBounds(slot, out var minX, out var minZ, out var maxX, out var maxZ))
        {
            return null;
        }

        return new Vector3((minX + maxX) / 2f, 0f, (minZ + maxZ) / 2f);
    }

    private static Vector2 OffsetAlongLink(int direction, int distance) =>
        new Vector2(Dir8.OffsetX(direction), Dir8.OffsetZ(direction)) * (distance / (float)Dir8.StepLength(direction));

    /// <summary>Opens the routes and fleet directory (feature 023, key F4).</summary>
    public void OpenLines()
    {
        if (_session.RoadVehicles is not null)
        {
            _host.Ui.Windows.Open(RoutesWindow.Create(this, LocateFleetVehicle, LocateIntermodal));
        }
    }

    /// <summary>True while map clicks pick stations or a vehicle for a destination list (feature 023).</summary>
    internal bool IsPickMode => _pickDestinationsFor is not null || _copyPickFor is not null;

    public bool IsPickingDestinations(VehicleRef vehicle) => _pickDestinationsFor == vehicle;

    /// <summary>Starts (or, for the same vehicle, ends) adding clicked stations to a vehicle's destinations.</summary>
    public void ToggleDestinationPick(VehicleRef vehicle, int insertAt)
    {
        if (_pickDestinationsFor == vehicle)
        {
            EndPickModes();
            return;
        }

        _tools.Select(null);
        _copyPickFor = null;
        _pickDestinationsFor = vehicle;
        _pickInsertAt = insertAt;
    }

    public void OpenCopyPicker(VehicleRef target)
    {
        if (_session.RoadVehicles is not null)
        {
            _host.Ui.Windows.Open(RoutesWindow.CopyPicker(this, target));
        }
    }

    /// <summary>Switches to clicking the vehicle whose destinations are copied to <paramref name="target"/>.</summary>
    public void StartCopyPick(VehicleRef target)
    {
        _tools.Select(null);
        _pickDestinationsFor = null;
        _copyPickFor = target;
    }

    internal void EndPickModes()
    {
        _pickDestinationsFor = null;
        _copyPickFor = null;
        _pickInsertAt = -1;
    }

    /// <summary>
    /// Ends a map-pick mode working on <paramref name="vehicle"/>: closing a vehicle's window cancels the actions on
    /// that vehicle (adding destinations, or copying destinations to it).
    /// </summary>
    internal void EndPickModesFor(VehicleRef vehicle)
    {
        if (_pickDestinationsFor == vehicle || _copyPickFor == vehicle)
        {
            EndPickModes();
        }
    }

    private long PickHintVersion() =>
        (_pickDestinationsFor is { } v ? ((long)v.Kind << 40) | ((long)(uint)v.Id << 8) | 1 : 0)
        ^ (_copyPickFor is { } c ? ((long)c.Kind << 44) | ((long)(uint)c.Id << 12) | 2 : 0)
        ^ (_pickDestinationsFor is { } p ? (long)VehicleDestinations.RowsOf(_session.Simulation, p).Length << 52 : 0);

    private string PickHint(Strings s)
    {
        if (_copyPickFor is not null)
        {
            return s.Get("destinations.copy.pickHint");
        }

        // Never empty, even while hidden: the hint label always resolves to a translation.
        var count = _pickDestinationsFor is { } vehicle ? VehicleDestinations.RowsOf(_session.Simulation, vehicle).Length : 0;
        return s.Format("destinations.addMode.hint", ("count", count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("max", DestinationListRegistry.MaxDestinations.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>A click in a pick mode: a station is added to the destinations, or a vehicle's destinations are copied.</summary>
    internal void PickForMode(PickResult pick)
    {
        if (_copyPickFor is { } target)
        {
            if (PickedVehicle(pick) is not { } source)
            {
                ShowMessage(TextRef.Of("destinations.copy.notVehicle"));
                return;
            }

            if (VehicleDestinations.OwnerOf(_session.Simulation, source) != _session.Construction.Player.Id)
            {
                ShowMessage(TextRef.Dynamic(() => 0, s => s.Format("command.rejected", ("reason", s.Get("construction.reason.owned-by-other")))));
                return;
            }

            EndPickModes();
            RoutesWindow.Copy(this, target, source);
            return;
        }

        if (_pickDestinationsFor is not { } vehicle)
        {
            return;
        }

        if (pick.Kind != PickKind.Station)
        {
            ShowMessage(TextRef.Of("destinations.addMode.notStation"));
            return;
        }

        // Refusals (other company, a station the vehicle cannot serve, the same station twice in a row) come back as
        // the command's rejection message.
        var count = VehicleDestinations.RowsOf(_session.Simulation, vehicle).Length;
        var index = _pickInsertAt < 0 ? count : Math.Min(_pickInsertAt, count);
        _session.Submit(new EditDestinationsCommand(_session.Construction.Player.Id, vehicle, DestinationEdit.Add, index, pick.StationId));
        if (_pickInsertAt >= 0)
        {
            _pickInsertAt++;
        }
    }

    /// <summary>The road vehicle, train, ship or aircraft under a click, if any.</summary>
    private VehicleRef? PickedVehicle(PickResult pick)
    {
        if (pick.Kind == PickKind.IntermodalVehicle)
        {
            return new VehicleRef(FleetKind.Intermodal, pick.VehicleId);
        }

        if (pick.Kind == PickKind.Vehicle && _session.RoadVehicles is not null)
        {
            return new VehicleRef(FleetKind.Road, pick.VehicleId);
        }

        if (_session.Simulation.Trains is { } trains && _session.Construction.Map.Contains(pick.TileX, pick.TileZ))
        {
            var train = trains.OwnerOfTile(_session.Construction.Map.Index(pick.TileX, pick.TileZ));
            if (train != 0)
            {
                return new VehicleRef(FleetKind.Train, train);
            }
        }

        return null;
    }

    private void ShowLatestNews()
    {
        if (_session.Simulation.News is { } news && NewsWindow.NextNotice(news, _host.Settings.NewsCategories, ref _newsCursor) is { } entry)
        {
            ShowMessage(TextRef.Dynamic(() => 0, s => NewsWindow.Format(s, entry)));
        }
    }

    private void DrainVehicleNotices()
    {
        if (_session.RoadVehicles is not { } vehicles)
        {
            return;
        }

        var player = _session.Construction.Player.Id;
        if (_session.Simulation.Trains is { } trains)
        {
            while (trains.Notices.TryDequeue(out var railNotice))
            {
                if (railNotice.CompanyId == player && railNotice.Kind == Talt.Core.Vehicles.VehicleNoticeKind.RenewalDue)
                {
                    ShowTrainRenewalNotice(trains, railNotice.VehicleId);
                }
            }
        }
        var shown = 0;
        while (vehicles.Notices.TryDequeue(out var notice))
        {
            if (notice.CompanyId != player || notice.Kind is Talt.Core.Vehicles.VehicleNoticeKind.Serviced or Talt.Core.Vehicles.VehicleNoticeKind.BrokenDown
                || (shown >= 2 && notice.Kind != Talt.Core.Vehicles.VehicleNoticeKind.RenewalDue))
            {
                continue; // Breakdowns and services show on the vehicle itself; at most two messages a frame.
            }

            shown++;
            var n = notice;
            ShowMessage(TextRef.Dynamic(() => 0, s => s.Format($"vehicle.notice.{n.Kind.ToString().ToLowerInvariant()}",
                ("vehicle", VehicleTexts.VehicleName(s, vehicles, n.VehicleId)),
                ("station", n.StationId >= 0 ? VehicleTexts.StationName(s, _session, n.StationId) : string.Empty),
                ("x", n.X.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("z", n.Z.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
                () => LocateFleetVehicle(rail: false, n.VehicleId)); // A click opens the vehicle and centres the view on it.
        }
    }

    private void ShowTrainRenewalNotice(Talt.Core.Rails.TrainSystem trains, int id) =>
        ShowMessage(TextRef.Dynamic(() => 0, s => s.Format("vehicle.notice.renewaldue", ("vehicle", TrainTexts.Name(s, trains, id)))),
            () => LocateFleetVehicle(rail: true, id));

    /// <summary>Opens (or focuses) the raw material → factory → destination diagram.</summary>
    public void OpenFlow()
    {
        if (IsPauseMenuOpen)
        {
            ClosePauseMenu();
        }

        _host.Ui.Windows.Open(FlowWindow.Create(_session.Simulation.Content));
    }

    /// <summary>Opens (or focuses) the finance window (feature 011, US4).</summary>
    public void OpenFinance()
    {
        if (_session.Simulation.Finance is null)
        {
            return;
        }

        _host.Ui.Windows.Open(FinanceWindow.Create(_session, (amount, s) => _host.Money.Format(amount, _host.Currency, s.Culture), RequestInfiniteMoney));
    }

    /// <summary>Shows the confirmation before turning infinite money on (it cannot be undone, FR-029).</summary>
    public void RequestInfiniteMoney()
    {
        if (_gameOverShown || _session.Construction.Player.HasInfiniteMoney || _host.Ui.Overlay is not null)
        {
            return;
        }

        _host.Ui.Overlay = _confirmInfinite;
    }

    /// <summary>The player confirmed: sends the recorded command and closes the confirmation.</summary>
    public void ConfirmInfiniteMoney()
    {
        if (IsInfiniteMoneyConfirmationOpen)
        {
            _host.Ui.Overlay = null;
            _session.Submit(new Talt.Core.Finance.EnableInfiniteMoneyCommand(_session.Construction.Player.Id));
        }
    }

    public void CancelInfiniteMoney()
    {
        if (IsInfiniteMoneyConfirmationOpen)
        {
            _host.Ui.Overlay = null;
        }
    }

    private Panel BuildInfiniteMoneyConfirmation()
    {
        var overlay = new Panel { Style = PanelStyle.Overlay };
        var panel = overlay.Add(new Panel { Style = PanelStyle.Panel, HorizontalAlignment = Alignment.Center, VerticalAlignment = Alignment.Center, Width = 420, Padding = new Thickness(18) });
        var column = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 10 });
        column.Add(new Label(TextRef.Of("finance.infinite.confirm.title"), TextSize.Title) { TextAlignment = Alignment.Center });
        column.Add(new Label(TextRef.Of("finance.infinite.confirm.text")) { Wrap = true, Width = 380 });
        var buttons = column.Add(new StackPanel(Orientation.Horizontal) { Spacing = 8, HorizontalAlignment = Alignment.Center });
        buttons.Add(new Button(TextRef.Of("finance.infinite.confirm.yes"), ConfirmInfiniteMoney) { Icon = "check" });
        buttons.Add(new Button(TextRef.Of("finance.infinite.confirm.no"), CancelInfiniteMoney) { Icon = "close", ShortcutAction = "back" });
        return overlay;
    }

    /// <summary>Turns the finance events of the player's company into floating texts, messages and the game-over screen.</summary>
    private void DrainMoneyEvents()
    {
        var finance = _session.Simulation.Finance;
        if (finance is null)
        {
            return;
        }

        var player = _session.Construction.Player.Id;
        while (finance.Events.TryDequeue(out var e))
        {
            if (e.CompanyId != player)
            {
                continue;
            }

            switch (e.Kind)
            {
                case Talt.Core.Finance.MoneyEventKind.Income when e.X >= 0:
                {
                    // Feature 012 (FR-015): above the vehicle that delivered, when it is drawn.
                    var (x, z) = VehicleTileOr(e.VehicleId, e.X, e.Z);
                    _moneyTexts.Add(x, z, "+" + _host.Money.Format(e.Amount, _host.Currency, _host.Ui.Strings.Culture), positive: true, (float)_host.Ui.Time);
                    break;
                }

                case Talt.Core.Finance.MoneyEventKind.Expense when e.X >= 0:
                    _moneyTexts.Add(e.X, e.Z, _host.Money.Format(-Math.Abs(e.Amount), _host.Currency, _host.Ui.Strings.Culture), positive: false, (float)_host.Ui.Time);
                    break;
                case Talt.Core.Finance.MoneyEventKind.BankruptcyWarning:
                {
                    var report = finance.Report(player);
                    ShowMessage(TextRef.Of("finance.warning",
                        ("months", report.BankruptMonths.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        ("limit", report.GameOverMonths.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                    break;
                }

                case Talt.Core.Finance.MoneyEventKind.GameOver:
                    ShowGameOver();
                    break;
            }
        }
    }

    private (int X, int Z) VehicleTileOr(int vehicleId, int x, int z)
    {
        if (vehicleId < 0)
        {
            return (x, z);
        }

        var ids = _session.InstanceIds;
        var instances = _session.Instances;
        for (var v = 0; v < ids.Length; v++)
        {
            if (ids[v] == vehicleId && instances[v].Position.Y > -100)
            {
                return ((int)instances[v].Position.X, (int)instances[v].Position.Z);
            }
        }

        return (x, z);
    }

    /// <summary>Pauses the game and shows the game-over screen (FR-020); it stays until the player leaves the game.</summary>
    internal void ShowGameOver()
    {
        if (_gameOverShown)
        {
            return;
        }

        _gameOverShown = true;
        if (!_session.Runner.IsPaused)
        {
            _session.Runner.TogglePause();
        }

        _host.Ui.Overlay = _gameOver;
    }

    private Panel BuildGameOver()
    {
        var finance = _session.Simulation.Finance;
        var overlay = new Panel { Style = PanelStyle.Overlay };
        var panel = overlay.Add(new Panel { Style = PanelStyle.Panel, HorizontalAlignment = Alignment.Center, VerticalAlignment = Alignment.Center, Width = 420, Padding = new Thickness(18) });
        var column = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 10 });
        column.Add(new Label(TextRef.Of("gameOver.title"), TextSize.Heading) { TextAlignment = Alignment.Center });
        column.Add(new Label(TextRef.Of("gameOver.reason")) { Wrap = true, Width = 380 });
        if (finance is not null)
        {
            var player = _session.Construction.Player.Id;
            column.Add(new Label(TextRef.Dynamic(() => _session.Simulation.CurrentTick, s =>
            {
                var report = finance.Report(player);
                return s.Format("gameOver.figures",
                    ("cash", _host.Money.Format(report.Cash, _host.Currency, s.Culture)),
                    ("loan", _host.Money.Format(report.Loan, _host.Currency, s.Culture)),
                    ("value", _host.Money.Format(report.Value, _host.Currency, s.Culture)));
            }))
            { Wrap = true, Width = 380 });
        }

        column.Add(new Button(TextRef.Of("pause.mainMenu"), _host.ShowMainMenu) { Icon = "home", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        column.Add(new Button(TextRef.Of("pause.quit"), _host.Quit) { Icon = "exit", Style = ButtonStyle.Menu, TextSize = TextSize.Title });
        return overlay;
    }
}
