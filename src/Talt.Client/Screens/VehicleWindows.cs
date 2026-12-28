using System.Globalization;
using System.Numerics;
using System.Text;
using Talt.Client.Localization;
using Talt.Client.Rendering;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// A vertical panel whose children are built again whenever <paramref name="version"/> changes (lists of vehicles,
/// stops, lines). It only rebuilds on a change, so steady frames allocate nothing.
/// </summary>
internal sealed class RebuildingPanel(Func<long> version, Action<StackPanel> build) : StackPanel(Orientation.Vertical)
{
    private long _built = long.MinValue;

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available)
    {
        var now = version();
        if (now != _built)
        {
            _built = now;
            ClearChildren();
            build(this);
        }

        return base.MeasureCore(ui, available);
    }
}

/// <summary>What the vehicle windows ask the game screen to do (feature 012).</summary>
internal interface IVehicleUi
{
    GameSession Session { get; }

    string Money(long amount, Strings s);

    TableCell MoneyCell(long amount, Strings s) => Money(amount, s);

    void OpenVehicle(int vehicleId);

    void OpenDepot(int depotId);

    /// <summary>Opens the read-only window of a route (the vehicles sharing one destination list, feature 023).</summary>
    void OpenRoute(int listId);

    /// <summary>Opens the route of a vehicle (beside the vehicle's window in the game, closed with it).</summary>
    void OpenVehicleRoute(VehicleRef vehicle) => OpenRoute(VehicleDestinations.ListIdOf(Session.Simulation, vehicle));

    /// <summary>Opens the window of any vehicle: road vehicle, train, ship or aircraft.</summary>
    void OpenVehicleRef(VehicleRef vehicle);

    /// <summary>
    /// Starts or ends the add mode of a vehicle's destinations: clicked stations are inserted at
    /// <paramref name="insertAt"/> (−1 at the end) until Esc or the button again.
    /// </summary>
    void ToggleDestinationPick(VehicleRef vehicle, int insertAt);

    /// <summary>Whether clicked stations are being added to this vehicle's destinations.</summary>
    bool IsPickingDestinations(VehicleRef vehicle);

    /// <summary>Opens the list of vehicles whose destinations can be copied to <paramref name="target"/>.</summary>
    void OpenCopyPicker(VehicleRef target);

    /// <summary>Switches to picking on the map the vehicle whose destinations are copied to <paramref name="target"/>.</summary>
    void StartCopyPick(VehicleRef target);

    /// <summary>Shows a short notice to the player.</summary>
    void ShowMessage(TextRef text)
    {
    }
}

/// <summary>Texts shared by the vehicle windows.</summary>
internal static class VehicleTexts
{
    public static string ModelName(Strings s, VehicleModel model) => s.Get(model.NameKey);

    /// <summary>A road model's figures: price, capacity, speed, running cost, reliability and life.</summary>
    public static string ModelFigures(Strings s, IVehicleUi ui, VehicleModel model)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(model);
        var finance = ui.Session.Simulation.Finance;
        return s.Format("depot.model", ("name", ModelName(s, model)),
            ("price", ui.Money(finance?.Inflate(model.Price) ?? model.Price, s)),
            ("capacity", model.Capacity.ToString(CultureInfo.InvariantCulture)),
            ("speed", model.SpeedKmh.ToString(CultureInfo.InvariantCulture)),
            ("running", ui.Money(finance?.QuoteRunningCost(model.RunningCostPerYear) ?? model.RunningCostPerYear, s)),
            ("life", model.LifeYears.ToString(CultureInfo.InvariantCulture)),
            ("reliability", (model.Reliability / 10).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Index of the choice whose value is <paramref name="value"/>, or −1; a loop, as a predicate lambda would allocate every frame.</summary>
    public static int ChoiceIndex(List<DropdownChoice> choices, int value)
    {
        ArgumentNullException.ThrowIfNull(choices);
        for (var i = 0; i < choices.Count; i++)
        {
            if (choices[i].Value is int choice && choice == value)
            {
                return i;
            }
        }

        return -1;
    }

    public static string VehicleName(Strings s, RoadVehicleSystem vehicles, int vehicleId)
    {
        var slot = vehicles.SlotOf(vehicleId);
        return slot < 0
            ? s.Get("vehicle.gone")
            : s.Format("vehicle.name", ("model", ModelName(s, vehicles.ModelAt(slot))), ("number", vehicleId.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>"Route 12", or "No route" for an empty list.</summary>
    public static string RouteName(Strings s, DestinationListRegistry lists, int listId) =>
        !lists.Exists(listId) ? s.Get("routes.noRoute")
        : s.Format("routes.name", ("number", lists.NumberOf(listId).ToString(CultureInfo.InvariantCulture)));

    public static string StationName(Strings s, GameSession session, int stationId) =>
        session.Simulation.Stations is { } stations ? StationWindow.Name(s, stations, session.Simulation.Towns, stationId) : string.Empty;

    public static string CargoName(Strings s, GameSession session, int cargo) =>
        (uint)cargo < (uint)session.Simulation.Content.CargoCount ? s.Get(session.Simulation.Content.Cargo(cargo).NameKey) : string.Empty;

    /// <summary>"Driving to X", "Loading at X", "In depot"...</summary>
    public static string Status(Strings s, GameSession session, int vehicleId)
    {
        var vehicles = session.RoadVehicles!;
        var slot = vehicles.SlotOf(vehicleId);
        if (slot < 0)
        {
            return s.Get("vehicle.gone");
        }

        var status = vehicles.StatusAt(slot);
        var target = vehicles.TargetKindAt(slot) switch
        {
            VehicleTargetKind.Stop => StationName(s, session, vehicles.TargetIdAt(slot)),
            VehicleTargetKind.Depot => s.Get("vehicle.target.depot"),
            _ => s.Get("vehicle.target.none"),
        };
        return s.Format($"vehicle.status.{status.ToString().ToLowerInvariant()}", ("target", target));
    }
}

/// <summary>
/// The vehicle window (FR-035): model, state and target, load, speed, age, reliability, value, profits, its own
/// destinations (feature 023), and the buttons to start or stop, send to the depot, sell (in a depot), clone and change
/// the service interval. Every action is a recorded command.
/// </summary>
internal static class VehicleWindow
{
    public const string Kind = "vehicle";

    public static UiWindow Create(IVehicleUi ui, int vehicleId)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var vehicles = session.RoadVehicles!;
        var company = session.Construction.Player.Id;
        var window = new UiWindow(Kind, TextRef.Dynamic(() => vehicles.Version, s => VehicleTexts.VehicleName(s, vehicles, vehicleId))) { Key = $"vehicle:{vehicleId}" };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 4 };
        long Tick() => session.Simulation.CurrentTick;
        int Slot() => vehicles.SlotOf(vehicleId);

        content.Add(new Label(TextRef.Dynamic(Tick, s => VehicleTexts.Status(s, session, vehicleId))) { Wrap = true, Width = 340 });

        // Graphical figures: the load bar split by destination, gauges for speed, reliability and age, the money.
        content.Add(new RebuildingPanel(() => vehicles.Version, panel =>
        {
            var slot = Slot();
            if (slot < 0)
            {
                return;
            }

            var cargo = vehicles.CargoAt(slot);
            var hold = new HoldSegments(Tick, () => Slot() >= 0 ? 1 : 0, _ => Slot() >= 0 ? vehicles.HoldAt(Slot()) : null, InfoRows.CargoColor(session.Simulation.Content, cargo));
            VehicleGauges.AddLoad(panel, session.Simulation.Content, session.Simulation.Towns, cargo, hold, () => Slot() >= 0 ? vehicles.ModelAt(Slot()).Capacity : 0, Tick);
            VehicleGauges.AddSpeed(panel, () => Slot() >= 0 ? vehicles.SpeedKmhAt(Slot()) : 0, () => Slot() >= 0 ? vehicles.ModelAt(Slot()).SpeedKmh : 0, Tick);
            VehicleGauges.AddReliability(panel, () => Slot() >= 0 ? vehicles.ReliabilityAt(Slot()) : 0, Tick);
            VehicleGauges.AddAge(panel, () => Slot() >= 0 ? vehicles.AgeDaysAt(Slot()) : 0, () => Slot() >= 0 ? vehicles.ModelAt(Slot()).LifeYears : 1, Tick);
            VehicleGauges.AddMoney(panel, ui, () => Slot() >= 0 ? vehicles.ValueAt(Slot()) : 0, () => Slot() >= 0 ? vehicles.ProfitThisYearAt(Slot()) : 0,
                () => Slot() >= 0 ? vehicles.ProfitLastYearAt(Slot()) : 0, Tick);
        }));

        var self = new VehicleRef(FleetKind.Road, vehicleId);
        content.Add(DestinationsSection.Create(ui, self));

        var buttons = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        buttons.Add(new Button(TextRef.Dynamic(Tick, s => s.Get(Slot() >= 0 && vehicles.StateAt(Slot()).Has(RoadVehicleBits.Stopped) ? "vehicle.start" : "vehicle.stop")), () =>
        {
            if (Slot() >= 0)
            {
                session.Submit(new StartVehicleCommand(company, vehicleId, vehicles.StateAt(Slot()).Has(RoadVehicleBits.Stopped)));
            }
        })
        {
            IconSelector = () => Slot() >= 0 && vehicles.StateAt(Slot()).Has(RoadVehicleBits.Stopped) ? "start" : "stop",
            // A stopped vehicle without destinations cannot start (spec FR-008).
            EnabledWhen = () => Slot() >= 0 && (!vehicles.StateAt(Slot()).Has(RoadVehicleBits.Stopped) || DestinationsSection.HasDestinations(session, self)),
            Tooltip = TextRef.Dynamic(() => DestinationsSection.HasDestinations(session, self) ? 1 : 0,
                s => s.Get(DestinationsSection.HasDestinations(session, self) ? "vehicle.startStop.tooltip" : "destinations.cannotStart")),
        });
        buttons.Add(new Button(TextRef.Of("vehicle.sendToDepot"), () => session.Submit(new SendToDepotCommand(company, vehicleId)))
        {
            Icon = "depot",
            IsSelected = () => Slot() >= 0 && (vehicles.OrdersAt(Slot()) & VehicleOrders.SendToDepot) != 0,
            Tooltip = TextRef.Of("vehicle.sendToDepot.tooltip"),
        });
        buttons.Add(new Button(TextRef.Of("vehicle.clone"), () => session.Submit(new CloneVehicleCommand(company, vehicleId))) { Icon = "copy", Tooltip = TextRef.Of("vehicle.clone.tooltip") });
        buttons.Add(new Button(TextRef.Of("vehicle.sell"), () => session.Submit(new SellVehicleCommand(company, vehicleId)))
        {
            Icon = "coin",
            VisibleWhen = () => Slot() >= 0 && vehicles.DepotAt(Slot()) >= 0,
            Tooltip = TextRef.Of("vehicle.sell.tooltip"),
        });

        // Service interval in steps of 30 days (0 = never).
        var service = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        service.Add(new Label(TextRef.Dynamic(Tick, s => Slot() < 0 ? string.Empty
            : vehicles.ServiceIntervalAt(Slot()) == 0 ? s.Get("vehicle.service.never")
            : s.Format("vehicle.service", ("days", vehicles.ServiceIntervalAt(Slot()).ToString(CultureInfo.InvariantCulture))))) { MinWidth = 200, Margin = new Thickness(0, 4, 0, 0) });
        service.Add(new Button(TextRef.Of("vehicle.service.less"), () => ChangeService(session, company, vehicleId, -30)) { Icon = "calendar" });
        service.Add(new Button(TextRef.Of("vehicle.service.more"), () => ChangeService(session, company, vehicleId, 30)) { Icon = "calendar" });
        window.Content = content;
        return window;
    }

    private static void ChangeService(GameSession session, int company, int vehicleId, int delta)
    {
        var vehicles = session.RoadVehicles!;
        var slot = vehicles.SlotOf(vehicleId);
        if (slot >= 0)
        {
            session.Submit(new SetServiceIntervalCommand(company, vehicleId, Math.Clamp(vehicles.ServiceIntervalAt(slot) + delta, 0, 990)));
        }
    }
}

/// <summary>
/// The depot window (FR-003): the vehicles inside (open, start) and the models offered this year with their figures
/// and a buy button; trucks choose their cargo first.
/// </summary>
internal static class DepotWindow
{
    public const string Kind = "depot";

    public static UiWindow Create(IVehicleUi ui, int depotId)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var vehicles = session.RoadVehicles!;
        var company = session.Construction.Player.Id;
        var window = new UiWindow(Kind, TextRef.Dynamic(() => vehicles.Depots.Version,
            s => DepotNames.Road(s, vehicles.Depots, session.Simulation.Towns, session.Construction.Map.Width, depotId)))
        { Key = $"depot:{depotId}" };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        var inside = new List<int>();

        content.Add(new Label(TextRef.Of("depot.inside"), TextSize.Title));
        content.Add(new RebuildingPanel(() => vehicles.Version ^ (session.Simulation.CurrentTick / 10 << 20), panel =>
        {
            vehicles.VehiclesInDepot(depotId, inside);
            if (inside.Count == 0)
            {
                panel.Add(new Label(TextRef.Of("depot.empty")) { Color = TextColor.Muted });
                return;
            }

            foreach (var id in inside)
            {
                var row = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
                var slot = vehicles.SlotOf(id);
                if (slot >= 0)
                {
                    var model = vehicles.ModelAt(slot);
                    row.Add(new VehicleImage(session.CatalogModels, "vehicle:" + model.Id, (uint)model.Color, ThumbnailAngle.Side)
                    {
                        VerticalAlignment = Alignment.Center,
                        Width = 40,
                    });
                }

                row.Add(new Button(TextRef.Dynamic(() => vehicles.Version, s => VehicleTexts.VehicleName(s, vehicles, id)), () => ui.OpenVehicle(id)) { MinWidth = 200 });
                row.Add(new Button(TextRef.Of("vehicle.start"), () => session.Submit(new StartVehicleCommand(company, id, true))) { Icon = "start" });
                row.Add(new Button(TextRef.Of("vehicle.sell"), () => session.Submit(new SellVehicleCommand(company, id))) { Icon = "coin" });
            }
        }));

        content.Add(new Label(TextRef.Of("depot.buy"), TextSize.Title) { Margin = new Thickness(0, 6, 0, 0) });
        DepotCatalog.Add(content, ui, false, (panel, m) =>
        {
            var model = vehicles.Rules.Models[m];
            var row = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 2 });
            row.Add(new Label(TextRef.Dynamic(() => 0, s => VehicleTexts.ModelFigures(s, ui, model))) { Wrap = true, Width = 360 });
            var cargos = new List<DropdownChoice>();
            for (var c = 0; c < session.Simulation.Content.CargoCount; c++)
            {
                if (model.Carries(c))
                {
                    var cargo = c;
                    cargos.Add(new DropdownChoice(TextRef.Dynamic(() => 0, s => VehicleTexts.CargoName(s, session, cargo)), session.Simulation.Content.Cargo(c).Id));
                }
            }

            row.Add(new Label(TextRef.Dynamic(() => 0, s => DepotCatalog.CargoList(s, session, model.Carries))) { Wrap = true, Width = 360 });
            var chosen = 0;
            var buy = row.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
            if (cargos.Count > 1)
            {
                buy.Add(new Dropdown(cargos, () => chosen, index => chosen = index));
            }

            buy.Add(new Button(TextRef.Of("depot.buyButton"), () =>
                session.Submit(new BuyVehicleCommand(company, depotId, model.Id, (string)cargos[Math.Min(chosen, cargos.Count - 1)].Value))) { Icon = "banknote" });
        });
        window.Content = new ScrollArea(content) { MaxHeight = 560 };
        return window;
    }
}
