using System.Globalization;
using System.Runtime.InteropServices;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Intermodal;
using Talt.Core.Simulation;

namespace Talt.Client.Screens;

internal interface IIntermodalUi : IVehicleUi
{
    void OpenIntermodalVehicle(int vehicleId);

    void StartIntermodalLine(int vehicleId);
}

/// <summary>Purchase at a compatible terminal and assign a ship or aircraft to a shared line.</summary>
internal static class TerminalWindows
{
    private static readonly string[] StatusKeys = Enum.GetNames<IntermodalPhase>().Select(name => "intermodal.phase." + name).ToArray();
    internal static string StatusKey(IntermodalPhase phase) => StatusKeys[(int)phase];

    internal static void AddCatalog(StackPanel panel, IIntermodalUi ui, TerminalFacility facility)
    {
        var session = ui.Session;
        if (session.Simulation.Intermodal is not { } fleet)
        {
            return;
        }

        var airport = facility.Kind is TerminalKind.SmallAirport or TerminalKind.LargeAirport;
        var info = facility.Kind switch
        {
            TerminalKind.SmallAirport => "intermodal.small",
            TerminalKind.LargeAirport => "intermodal.large",
            _ => "intermodal.ship",
        };
        panel.Add(new Label(airport ? TextRef.Of(info,
            ("runways", facility.Runways.ToString(CultureInfo.InvariantCulture)),
            ("gates", facility.Gates.ToString(CultureInfo.InvariantCulture))) : TextRef.Of(info), TextSize.Title));
        if (airport)
        {
            panel.Add(new Label(TextRef.Dynamic(() => fleet.AirportTraffic(facility.StationId).GetHashCode(), s =>
            {
                var traffic = fleet.AirportTraffic(facility.StationId);
                return s.Format("intermodal.traffic", ("busy", traffic.OccupiedRunways.ToString(s.Culture)),
                    ("total", facility.Runways.ToString(s.Culture)), ("arrivals", traffic.Arrivals.ToString(s.Culture)),
                    ("departures", traffic.Departures.ToString(s.Culture)));
            })));
        }
        panel.Add(InfoRows.Section("intermodal.purchase"));
        var paint = airport ? 0xD26B29u : 0x298C94u;
        List<CatalogItem> Offers()
        {
            var models = session.Construction.Terminals.Rules.Models;
            var items = new List<CatalogItem>();
            for (var m = 0; m < models.Count; m++)
            {
                var model = models[m];
                if (model.IsAircraft == airport && model.Available(session.Simulation.Date.Year))
                {
                    items.Add(new CatalogItem("intermodal:" + model.Id, paint, 0, false, TextRef.Of(model.NameKey),
                        TextRef.Dynamic(() => session.Construction.CostLevel, s => s.Format("catalog.caption.capacity",
                            ("price", ui.Money(session.Simulation.Finance!.Inflate(model.Price), s)), ("capacity", model.Capacity.ToString(s.Culture)))),
                        TextRef.Dynamic(() => session.Construction.CostLevel, s => s.Get(model.NameKey) + ": " + s.Format("intermodal.offer",
                            ("capacity", model.Capacity.ToString(s.Culture)), ("speed", model.SpeedKmh.ToString(s.Culture)),
                            ("price", ui.Money(session.Simulation.Finance!.Inflate(model.Price), s)),
                            ("cost", ui.Money(session.Simulation.Finance!.QuoteRunningCost(model.AnnualCost), s)))), m));
                }
            }

            return items;
        }

        CatalogGrid.Add(panel, session, () => session.Simulation.Date.Year, Offers, null, (detail, item) =>
        {
            var model = session.Construction.Terminals.Rules.Models[item.Index];
            detail.Add(new Label(TextRef.Dynamic(() => session.Construction.CostLevel, s => s.Format("intermodal.offer",
                ("capacity", model.Capacity.ToString(s.Culture)), ("speed", model.SpeedKmh.ToString(s.Culture)),
                ("price", ui.Money(session.Simulation.Finance!.Inflate(model.Price), s)), ("cost", ui.Money(session.Simulation.Finance!.QuoteRunningCost(model.AnnualCost), s))))) { Wrap = true, Width = 390 });
            if (airport)
            {
                detail.Add(new Label(TextRef.Of(model.RequiresLongRunway ? "intermodal.long" : "intermodal.short")));
            }
            var cargos = new List<DropdownChoice>();
            foreach (var cargo in model.CargoIds)
            {
                var index = session.Simulation.Content.CargoIndex(cargo);
                if (index < 0)
                {
                    continue;
                }
                var definition = session.Simulation.Content.Cargo(index);
                cargos.Add(new(TextRef.Of(definition.NameKey), cargo));
            }
            if (cargos.Count == 0)
            {
                detail.Add(new Label(TextRef.Of("intermodal.noCargo")) { Color = TextColor.Muted });
                return;
            }

            var chosen = 0;
            detail.Add(new Dropdown(cargos, () => chosen, i => chosen = i));
            if (model.RequiresLongRunway && facility.Kind == TerminalKind.SmallAirport)
            {
                detail.Add(new Label(TextRef.Of("intermodal.incompatible")) { Color = TextColor.Negative });
            }
            else
            {
                detail.Add(new Button(TextRef.Of("depot.buyButton"), () => session.Submit(new BuyIntermodalVehicleCommand(
                    session.Construction.Player.Id, facility.StationId, model.Id, (string)cargos[chosen].Value))));
            }
        });

        // Inspect the roster once per simulated second. Rebuild widgets only when membership changes.
        var listed = new List<int>();
        var scratch = new List<int>();
        var previous = (Version: -1, Second: -1L);
        long rosterVersion = 0;
        long RefreshRoster()
        {
            var now = (fleet.Version, session.Simulation.CurrentTick / GameClock.TicksPerSecondAtNormalSpeed);
            if (previous == now)
            {
                return rosterVersion;
            }

            previous = now;
            scratch.Clear();
            for (var i = 0; i < fleet.Count; i++)
            {
                var vehicle = fleet.At(i);
                if (vehicle.StationId == facility.StationId && vehicle.Phase is IntermodalPhase.Parked or IntermodalPhase.Servicing)
                {
                    scratch.Add(vehicle.Id);
                }
            }
            if (!CollectionsMarshal.AsSpan(listed).SequenceEqual(CollectionsMarshal.AsSpan(scratch)))
            {
                (listed, scratch) = (scratch, listed);
                rosterVersion++;
            }
            return rosterVersion;
        }

        panel.Add(new RebuildingPanel(RefreshRoster, list =>
        {
            if (listed.Count > 0)
            {
                list.Add(InfoRows.Section("intermodal.current"));
            }
            foreach (var id in listed)
            {
                if (fleet.Find(id) is { } vehicle)
                {
                    list.Add(new Button(Title(session, vehicle), () => ui.OpenIntermodalVehicle(id)));
                }
            }
        }));
    }

    private static TextRef Title(GameSession session, IntermodalVehicle vehicle) =>
        TextRef.Dynamic(() => 0, s => s.Format("vehicle.name", ("model", s.Get(session.Construction.Terminals.Rules.Models[vehicle.Model].NameKey)),
            ("number", vehicle.Id.ToString(CultureInfo.InvariantCulture))));

    internal static UiWindow Vehicle(IIntermodalUi ui, int id)
    {
        var session = ui.Session;
        var fleet = session.Simulation.Intermodal!;
        var vehicle = fleet.Find(id)!;
        var lines = session.RoadVehicles!.Lines;
        var panel = new StackPanel { Spacing = 6 };
        var owner = session.Construction.Player.Id;
        panel.Add(new Label(TextRef.Dynamic(() => fleet.Find(id) is { } current ? (int)current.Phase : -1,
            s => fleet.Find(id) is { } current ? s.Get(StatusKey(current.Phase)) : s.Get("vehicle.gone"))));
        var details = panel.Add(new StackPanel { Spacing = 6, VisibleWhen = () => fleet.Find(id) is not null });
        var model = session.Construction.Terminals.Rules.Models[vehicle.Model];
        var content = session.Simulation.Content;
        var hold = new HoldSegments(() => session.Simulation.CurrentTick, () => 1, _ => vehicle.Hold, InfoRows.CargoColor(content, vehicle.Cargo));
        VehicleGauges.AddLoad(details, content, session.Simulation.Towns, vehicle.Cargo, hold, () => model.Capacity, () => session.Simulation.CurrentTick);
        long Day() => session.Simulation.Date.DayNumber;
        VehicleGauges.AddAge(details, () => vehicle.AgeDays, () => model.LifeYears, Day);
        VehicleGauges.AddMoney(details, ui, () => vehicle.CurrentValue, () => vehicle.ProfitThisYear, () => vehicle.ProfitLastYear,
            () => session.Simulation.CurrentTick);
        panel.Add(new RebuildingPanel(() => lines.Version ^ ((long)fleet.Version << 32), controls =>
        {
            if (fleet.Find(id) is null)
            {
                return;
            }
            controls.Add(new Label(TextRef.Of("vehicle.line")));
            var choices = new List<DropdownChoice> { new(TextRef.Of("line.none"), -1) };
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines.IdAt(i);
                if (lines.OwnerOf(line) == owner)
                {
                    choices.Add(new(TextRef.Dynamic(() => lines.Version, s => VehicleTexts.LineName(s, lines, line)), line));
                }
            }
            controls.Add(new Dropdown(choices, () => Math.Max(0, VehicleTexts.ChoiceIndex(choices, vehicle.LineId)),
                index => session.Submit(new AssignIntermodalLineCommand(owner, id, (int)choices[index].Value))));
            controls.Add(new Button(TextRef.Of("lines.new"), () => ui.StartIntermodalLine(id)));
            controls.Add(new Button(TextRef.Of("vehicle.openLine"), () => ui.OpenLine(vehicle.LineId)) { VisibleWhen = () => lines.Exists(vehicle.LineId) });
            controls.Add(new Button(TextRef.Of("vehicle.sell"), () => session.Submit(new SellIntermodalVehicleCommand(owner, id))));
        }));
        return new UiWindow("intermodal", Title(session, vehicle)) { Key = $"intermodal:{id}", Content = panel };
    }
}
