using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Rails;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// A depot's purchase catalog (playtest review E): a <see cref="CatalogGrid"/> of the models introduced by this year,
/// with locomotives and wagons on separate tabs for rail. Retired models stay, dimmed, so their replacement rule can be
/// set; the selected model shows the depot's buy controls (<c>purchase</c>, current models only) and its rule.
/// </summary>
internal static class DepotCatalog
{
    private static readonly string[] RailTabs = ["railDepot.tab.locomotives", "railDepot.tab.wagons"];

    public static void Add(StackPanel parent, IVehicleUi ui, bool rail, Action<StackPanel, int> purchase)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var company = session.Construction.Player;
        var policy = rail ? company.RailReplacements : company.RoadReplacements;
        long Price(long price) => session.Simulation.Finance?.Inflate(price) ?? price;

        List<CatalogItem> Items()
        {
            var year = session.Simulation.Date.Year;
            var items = new List<CatalogItem>();
            if (rail)
            {
                var models = session.Simulation.Trains!.Rules.Models;
                for (var m = 0; m < models.Count; m++)
                {
                    var model = models[m];
                    if (model.FirstYear > year)
                    {
                        continue;
                    }

                    var locomotive = model.Kind == RollingStockKind.Locomotive;
                    items.Add(new CatalogItem("train:" + model.Id, (uint)model.Color, locomotive ? 0 : 1, model.LastYear < year,
                        Name(model.NameKey, model.LastYear < year),
                        TextRef.Dynamic(() => 0, s => s.Format(locomotive ? "catalog.caption.speed" : "catalog.caption.capacity",
                            ("price", ui.Money(Price(model.Price), s)), ("speed", model.SpeedKmh.ToString(s.Culture)),
                            ("capacity", model.Capacity.ToString(s.Culture)))),
                        TextRef.Dynamic(() => 0, s => TrainTexts.ModelFigures(s, ui, model)), m));
                }
            }
            else
            {
                var models = session.RoadVehicles!.Rules.Models;
                for (var m = 0; m < models.Count; m++)
                {
                    var model = models[m];
                    if (model.FirstYear > year)
                    {
                        continue;
                    }

                    items.Add(new CatalogItem("vehicle:" + model.Id, (uint)model.Color, 0, model.LastYear < year,
                        Name(model.NameKey, model.LastYear < year),
                        TextRef.Dynamic(() => 0, s => s.Format("catalog.caption.capacity", ("price", ui.Money(Price(model.Price), s)),
                            ("capacity", model.Capacity.ToString(s.Culture)))),
                        TextRef.Dynamic(() => 0, s => VehicleTexts.ModelFigures(s, ui, model)), m));
                }
            }

            // Current models first, retired ones after them, each in data order.
            return [.. items.OrderBy(i => i.Retired)];
        }

        CatalogGrid.Add(parent, session, () => session.Simulation.Date.Year, Items, rail ? RailTabs : null, (detail, item) =>
        {
            var index = item.Index;
            var year = session.Simulation.Date.Year;
            var modelId = rail ? session.Simulation.Trains!.Rules.Models[index].Id : session.RoadVehicles!.Rules.Models[index].Id;
            if (!item.Retired)
            {
                purchase(detail, index);
            }

            var targets = new List<DropdownChoice> { new(TextRef.Of("catalog.noReplacement"), "") };
            var targetModels = rail
                ? ReplacementCompatibility.Targets(session.Simulation.Trains!.Rules, session.Simulation.Trains.Rules.Models[index], year).Select(m => (m.Id, m.NameKey))
                : ReplacementCompatibility.Targets(session.RoadVehicles!.Rules, session.RoadVehicles.Rules.Models[index], year).Select(m => (m.Id, m.NameKey));
            foreach (var (id, nameKey) in targetModels)
            {
                targets.Add(new(TextRef.Of(nameKey), id));
            }

            ReplacementRule Current() => policy.TryGet(modelId, out var r) ? r : new("", false, false);
            void Submit(ReplacementRule r) => session.Submit(new SetReplacementCommand(company.Id, rail, modelId, r.Target, r.EndOfLifeOnly, r.Renew));
            var rule = detail.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) });
            rule.Add(new Label(TextRef.Of("catalog.replacement")) { Margin = new Thickness(0, 4, 0, 0) });
            rule.Add(new Dropdown(targets, () =>
            {
                var id = Current().Target;
                for (var i = 1; i < targets.Count; i++)
                {
                    if ((string)targets[i].Value == id)
                    {
                        return i;
                    }
                }

                return 0;
            }, i => Submit(Current() with { Target = (string)targets[i].Value })));
            detail.Add(new Checkbox(TextRef.Of("catalog.defer"), () => Current().EndOfLifeOnly, v => Submit(Current() with { EndOfLifeOnly = v }))
            { VisibleWhen = () => Current().Target.Length > 0 });
            detail.Add(new Checkbox(TextRef.Of("catalog.renew"), () => Current().Renew, v => Submit(Current() with { Renew = v })));
        }, rail ? "railDepot.noOffer" : "depot.noOffer");
    }

    private static TextRef Name(string nameKey, bool retired) => retired
        ? TextRef.Dynamic(() => 0, s => s.Format("catalog.retired", ("name", s.Get(nameKey))))
        : TextRef.Of(nameKey);

    /// <summary>The cargo names a model can carry, for its details.</summary>
    internal static string CargoList(Strings s, GameSession session, Func<int, bool> carries)
    {
        var names = new List<string>();
        for (var c = 0; c < session.Simulation.Content.CargoCount; c++)
        {
            if (carries(c))
            {
                names.Add(VehicleTexts.CargoName(s, session, c));
            }
        }

        return s.Format("catalog.cargo", ("cargo", names.Count == 0 ? s.Get("catalog.none") : string.Join(", ", names)));
    }
}
