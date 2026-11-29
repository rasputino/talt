using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>A compact selector for purchasing current models and maintaining rules for retired ones.</summary>
internal static class DepotCatalog
{
    private sealed record Entry(string Id, string NameKey, int First, int Last, int Color);

    public static void Add(StackPanel parent, GameSession session, bool rail, Action<StackPanel, int> purchase)
    {
        var models = rail
            ? session.Simulation.Trains!.Rules.Models.Select(m => new Entry(m.Id, m.NameKey, m.FirstYear, m.LastYear, m.Color)).ToArray()
            : session.RoadVehicles!.Rules.Models.Select(m => new Entry(m.Id, m.NameKey, m.FirstYear, m.LastYear, m.Color)).ToArray();
        var company = session.Construction.Player;
        var policy = rail ? company.RailReplacements : company.RoadReplacements;
        parent.Add(new RebuildingPanel(() => session.Simulation.Date.Year, panel =>
        {
            var year = session.Simulation.Date.Year;
            var choices = models.Where(m => m.First <= year).OrderBy(m => m.Last < year).Select(m =>
                new DropdownChoice(TextRef.Dynamic(() => 0, s => m.Last >= year ? s.Get(m.NameKey) :
                    s.Format("catalog.retired", ("name", s.Get(m.NameKey)))), m)).ToList();
            if (choices.Count == 0)
            {
                return;
            }

            var selected = 0;
            panel.Add(new Dropdown(choices, () => selected, index => selected = index));
            panel.Add(new RebuildingPanel(() => selected, detail =>
            {
                var model = (Entry)choices[selected].Value;
                var index = Array.IndexOf(models, model);
                if (session.CatalogModels is { } library && library.TryGet((rail ? "train:" : "vehicle:") + model.Id, out var entry) && entry.Preview is { } preview)
                {
                    detail.Add(new CatalogPreview(preview, model.Color));
                }
                if (model.Last >= year)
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

                ReplacementRule Current() => policy.TryGet(model.Id, out var r) ? r : new("", false, false);
                void Submit(ReplacementRule r) => session.Submit(new SetReplacementCommand(company.Id, rail, model.Id, r.Target, r.EndOfLifeOnly, r.Renew));
                detail.Add(new Label(TextRef.Of("catalog.replacement")));
                detail.Add(new Dropdown(targets, () =>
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
            }));
        }));
    }
}
