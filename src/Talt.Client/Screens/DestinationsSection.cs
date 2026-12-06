using System.Globalization;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// The destination list of one vehicle, train, ship or aircraft (feature 023, contracts/ui.md "Destinations section"):
/// numbered rows with the row the vehicle heads to highlighted, a loading rule per row, up, down and remove; Add
/// (map-pick mode), Copy from… and Clear (asks again when the list has more than one row); the route it belongs to and
/// the spacing wait. Every change is an <see cref="EditDestinationsCommand"/> or <see cref="CopyDestinationsCommand"/>.
/// </summary>
internal static class DestinationsSection
{
    public static Widget Create(IVehicleUi ui, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var simulation = session.Simulation;
        var lists = session.RoadVehicles!.Lists;
        var company = session.Construction.Player.Id;
        var selected = -1;
        var clearArmed = false;
        int List() => VehicleDestinations.ListIdOf(simulation, vehicle);
        int Count() => lists.StopCount(List());
        int Current() => VehicleDestinations.StopIndexOf(simulation, vehicle);
        void Edit(DestinationEdit op, int index = 0, int to = 0, StopRule rule = StopRule.LoadIfAvailable) =>
            session.Submit(new EditDestinationsCommand(company, vehicle, op, index, To: to, Rule: rule));

        var section = new StackPanel(Orientation.Vertical) { Spacing = 3 };
        var header = section.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        header.Add(new Label(TextRef.Dynamic(() => Count(), s => s.Format("destinations.title",
            ("count", Count().ToString(CultureInfo.InvariantCulture)),
            ("max", DestinationListRegistry.MaxDestinations.ToString(CultureInfo.InvariantCulture)))), TextSize.Title));
        header.Add(new Button(TextRef.Dynamic(() => ((long)lists.Version << 32) | (uint)List(),
            s => VehicleTexts.RouteName(s, lists, List())), () =>
            {
                if (lists.Exists(List()))
                {
                    ui.OpenVehicleRoute(vehicle);
                }
            })
        {
            Style = ButtonStyle.Flat,
            Tooltip = TextRef.Of("destinations.route.tooltip"),
            VisibleWhen = () => lists.Exists(List()),
        });

        var rules = new List<DropdownChoice>();
        foreach (var rule in Enum.GetValues<StopRule>())
        {
            rules.Add(new DropdownChoice(TextRef.Of($"destinations.rule.{rule.ToString().ToLowerInvariant()}"), rule));
        }

        section.Add(new RebuildingPanel(() => ((long)lists.Version << 32) ^ ((long)List() << 8) ^ (selected + 1), panel =>
        {
            var list = List();
            var count = lists.StopCount(list);
            clearArmed = false;
            if (selected >= count)
            {
                selected = -1;
            }

            if (count == 0)
            {
                panel.Add(new Label(TextRef.Of("destinations.empty")) { Color = TextColor.Muted, Wrap = true, Width = 340 });
                return;
            }

            for (var i = 0; i < count; i++)
            {
                var index = i;
                var station = lists.StopAt(list, i).StationId;
                var row = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
                row.Add(new Button(TextRef.Dynamic(() => 0, s => s.Format("destinations.row",
                    ("number", (index + 1).ToString(CultureInfo.InvariantCulture)), ("station", VehicleTexts.StationName(s, session, station)))), () =>
                    selected = selected == index ? -1 : index)
                {
                    Style = ButtonStyle.Flat,
                    MinWidth = 190,
                    IsSelected = () => selected == index || Current() == index,
                    Tooltip = TextRef.Dynamic(() => Current() == index ? 1 : 0,
                        s => s.Get(Current() == index ? "destinations.current.tooltip" : "destinations.select.tooltip")),
                });
                row.Add(new Dropdown(rules, () => index < Count() ? (int)lists.StopAt(List(), index).Rule : 0,
                    choice => Edit(DestinationEdit.Rule, index, rule: (StopRule)rules[choice].Value)) { MinWidth = 130 });
                row.Add(new Button(TextRef.Of("destinations.up"), () => Edit(DestinationEdit.Move, index, Math.Max(0, index - 1))) { Icon = "moveUp", Enabled = index > 0 });
                row.Add(new Button(TextRef.Of("destinations.down"), () => Edit(DestinationEdit.Move, index, index + 1)) { Icon = "moveDown", Enabled = index < count - 1 });
                row.Add(new Button(TextRef.Of("destinations.remove"), () => Edit(DestinationEdit.Remove, index)) { Icon = "minus" });
            }
        }));

        // Spacing wait (spec FR-017a): shown only while the route holds the vehicle at its first destination.
        section.Add(new Label(TextRef.Dynamic(() => SpacingDays(simulation, vehicle),
            s => s.Format("destinations.spacingWait", ("days", SpacingDays(simulation, vehicle).ToString(CultureInfo.InvariantCulture)))))
        {
            Color = TextColor.Muted,
            VisibleWhen = () => VehicleDestinations.SpacingWaitOf(simulation, vehicle) > 0,
        });

        var buttons = section.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        buttons.Add(new Button(TextRef.Of("destinations.add"), () => ui.ToggleDestinationPick(vehicle, selected >= 0 ? selected + 1 : -1))
        {
            Icon = "addStop",
            IsSelected = () => ui.IsPickingDestinations(vehicle),
            Tooltip = TextRef.Of("destinations.add.tooltip"),
            EnabledWhen = () => Count() < DestinationListRegistry.MaxDestinations,
        });
        buttons.Add(new Button(TextRef.Of("destinations.copy"), () => ui.OpenCopyPicker(vehicle)) { Icon = "copy", Tooltip = TextRef.Of("destinations.copy.tooltip") });
        buttons.Add(new Button(TextRef.Of("destinations.showRoute"), () => ui.OpenVehicleRoute(vehicle))
        {
            Icon = "lines",
            Tooltip = TextRef.Of("destinations.showRoute.tooltip"),
            EnabledWhen = () => lists.Exists(List()),
        });
        buttons.Add(new Button(TextRef.Dynamic(() => clearArmed ? 1 : 0, s => s.Get(clearArmed ? "destinations.clear.confirm" : "destinations.clear")), () =>
        {
            if (Count() > 1 && !clearArmed)
            {
                clearArmed = true; // Asks again before throwing away a list of several rows.
                return;
            }

            clearArmed = false;
            selected = -1;
            Edit(DestinationEdit.Clear);
        })
        {
            Tooltip = TextRef.Of("destinations.clear.tooltip"),
            EnabledWhen = () => Count() > 0,
        });
        return section;
    }

    /// <summary>Whether the vehicle has destinations: start buttons stay disabled without them (spec FR-008).</summary>
    public static bool HasDestinations(GameSession session, VehicleRef vehicle) =>
        VehicleDestinations.ListIdOf(session.Simulation, vehicle) >= 0;

    private static long SpacingDays(GameSimulation simulation, VehicleRef vehicle) =>
        (VehicleDestinations.SpacingWaitOf(simulation, vehicle) + GameClock.TicksPerDay - 1) / GameClock.TicksPerDay;
}
