using System.Globalization;
using Talt.Client.Localization;
using Talt.Client.Rendering;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Rails;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>What the train windows ask the game screen to do (feature 015).</summary>
internal interface ITrainUi : IVehicleUi
{
    void OpenTrain(int trainId);

    void OpenRailDepot(int depotId);

    /// <summary>Starts the line-building mode for a new line that <paramref name="trainId"/> is assigned to when it is created.</summary>
    void StartTrainLine(int trainId);
}

/// <summary>Texts shared by the train windows.</summary>
internal static class TrainTexts
{
    public static string Name(Strings s, TrainSystem trains, int trainId)
    {
        var train = trains.Find(trainId);
        return train is null ? s.Get("vehicle.gone")
            : s.Format("train.name", ("model", train.Parts.Count > 0 ? s.Get(trains.ModelOf(train.Parts[0]).NameKey) : string.Empty),
                ("number", trainId.ToString(CultureInfo.InvariantCulture)));
    }

    public static string Status(Strings s, GameSession session, int trainId)
    {
        var trains = session.Simulation.Trains!;
        var train = trains.Find(trainId);
        if (train is null)
        {
            return s.Get("vehicle.gone");
        }

        var target = train.TargetKind switch
        {
            RouteGoalKind.Station => VehicleTexts.StationName(s, session, train.TargetId),
            RouteGoalKind.Depot or RouteGoalKind.AnyDepot => s.Get("vehicle.target.depot"),
            _ => s.Get("vehicle.target.none"),
        };
        return s.Format($"train.status.{TrainSystem.StatusOf(train).ToString().ToLowerInvariant()}", ("target", target));
    }

    /// <summary>A locomotive's or wagon's catalog figures.</summary>
    public static string ModelFigures(Strings s, IVehicleUi ui, RollingStockModel model)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(model);
        var finance = ui.Session.Simulation.Finance;
        return s.Format(model.Kind == RollingStockKind.Locomotive ? "railDepot.locomotive" : "railDepot.wagon",
            ("name", s.Get(model.NameKey)),
            ("price", ui.Money(finance?.Inflate(model.Price) ?? model.Price, s)),
            ("capacity", model.Capacity.ToString(CultureInfo.InvariantCulture)),
            ("speed", model.SpeedKmh.ToString(CultureInfo.InvariantCulture)),
            ("power", model.PowerKw.ToString("N0", s.Culture)),
            ("mass", model.MassTonnes.ToString(CultureInfo.InvariantCulture)),
            ("running", ui.Money(finance?.QuoteRunningCost(model.RunningCostPerYear) ?? model.RunningCostPerYear, s)),
            ("life", model.LifeYears.ToString(CultureInfo.InvariantCulture)),
            ("reliability", (model.Reliability / 10).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The consist: parts, length, mass and power.</summary>
    public static string Consist(Strings s, TrainSystem trains, int trainId)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(trains);
        if (trains.Find(trainId) is not { } train)
        {
            return string.Empty;
        }

        return s.Format("train.consist", ("parts", train.Parts.Count.ToString(CultureInfo.InvariantCulture)),
            ("length", (train.Length * 10 / Talt.Core.Determinism.FixedMath.UnitsPerTile / 10.0).ToString("0.0", s.Culture)),
            ("mass", train.MassTonnes.ToString("N0", s.Culture)), ("power", train.PowerKw.ToString("N0", s.Culture)));
    }
}

/// <summary>
/// The train window (FR-029): state, consist, load, speed, reliability, money; start or stop, send to the depot, clone,
/// sell (in a depot), line choice and service interval. Every action is a recorded command.
/// </summary>
internal static class TrainWindow
{
    public const string Kind = "train";

    public static UiWindow Create(ITrainUi ui, int trainId)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var trains = session.Simulation.Trains!;
        var lines = trains.Lines;
        var company = session.Construction.Player.Id;
        var window = new UiWindow(Kind, TextRef.Dynamic(() => trains.Version, s => TrainTexts.Name(s, trains, trainId))) { Key = $"train:{trainId}" };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 4 };
        long Tick() => session.Simulation.CurrentTick;
        Train? Find() => trains.Find(trainId);

        content.Add(new Label(TextRef.Dynamic(Tick, s => TrainTexts.Status(s, session, trainId))) { Wrap = true, Width = 360 });
        content.Add(new Label(TextRef.Dynamic(() => trains.Version, s => TrainTexts.Consist(s, trains, trainId))) { Color = TextColor.Muted });

        // Graphical figures: a load bar per carried cargo split by destination, speed and reliability gauges, the money.
        content.Add(new RebuildingPanel(() => trains.Version, panel =>
        {
            if (Find() is not { } train)
            {
                return;
            }

            var cargoContent = session.Simulation.Content;
            for (var c = 0; c < cargoContent.CargoCount; c++)
            {
                if (trains.CapacityOf(train, c) == 0)
                {
                    continue;
                }

                var cargo = c;
                var hold = new HoldSegments(Tick, () => Find()?.Parts.Count ?? 0,
                    i => Find() is { } t && i < t.Parts.Count && t.Parts[i].Cargo == cargo ? t.Parts[i].Hold : null, InfoRows.CargoColor(cargoContent, cargo));
                VehicleGauges.AddLoad(panel, cargoContent, session.Simulation.Towns, cargo, hold, () => Find() is { } t ? trains.CapacityOf(t, cargo) : 0, Tick);
            }

            VehicleGauges.AddSpeed(panel, () => Find() is { } t ? trains.SpeedKmh(t) : 0, () => Find() is { } t ? trains.Rules.KmhFromSpeed(t.MaxSpeed) : 0, Tick);
            VehicleGauges.AddReliability(panel, () => Find()?.Reliability ?? 0, Tick);
            VehicleGauges.AddMoney(panel, ui, () => Find() is { } t ? trains.ValueOf(t) : 0, () => Find()?.ProfitThisYear ?? 0, () => Find()?.ProfitLastYear ?? 0, Tick);
        }));
        content.Add(new RebuildingPanel(() => lines.Version ^ ((long)trains.Version << 32), panel =>
        {
            if (Find() is null)
            {
                return;
            }

            var row = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
            row.Add(new Label(TextRef.Of("vehicle.line")) { Margin = new Thickness(0, 4, 0, 0) });
            var choices = new List<DropdownChoice> { new(TextRef.Of("line.none"), -1) };
            for (var i = 0; i < lines.Count; i++)
            {
                var lineId = lines.IdAt(i);
                if (lines.OwnerOf(lineId) == company)
                {
                    choices.Add(new DropdownChoice(TextRef.Dynamic(() => lines.Version, s => VehicleTexts.LineName(s, lines, lineId)), lineId));
                }
            }

            row.Add(new Dropdown(choices, () => Math.Max(0, VehicleTexts.ChoiceIndex(choices, Find()?.Line ?? -1)),
                index => session.Submit(new AssignTrainLineCommand(company, trainId, (int)choices[index].Value))));
            row.Add(new Button(TextRef.Of("vehicle.newLine"), () => ui.StartTrainLine(trainId)) { Tooltip = TextRef.Of("train.newLine.tooltip") });
            row.Add(new Button(TextRef.Of("vehicle.openLine"), () =>
            {
                if (Find() is { Line: >= 0 } train)
                {
                    ui.OpenLine(train.Line);
                }
            })
            { VisibleWhen = () => Find() is { Line: >= 0 } });
        }));

        var buttons = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        buttons.Add(new Button(TextRef.Dynamic(Tick, s => s.Get(Find() is { } t && (t.Flags & TrainBits.Started) != 0 ? "vehicle.stop" : "vehicle.start")), () =>
        {
            if (Find() is { } train)
            {
                session.Submit(new StartTrainCommand(company, trainId, (train.Flags & TrainBits.Started) == 0));
            }
        }));
        buttons.Add(new Button(TextRef.Of("vehicle.sendToDepot"), () => session.Submit(new SendTrainToDepotCommand(company, trainId)))
        {
            IsSelected = () => Find() is { } t && (t.Orders & VehicleOrders.SendToDepot) != 0,
            Tooltip = TextRef.Of("vehicle.sendToDepot.tooltip"),
        });
        buttons.Add(new Button(TextRef.Of("vehicle.clone"), () => session.Submit(new CloneTrainCommand(company, trainId))) { Tooltip = TextRef.Of("vehicle.clone.tooltip") });
        buttons.Add(new Button(TextRef.Of("train.openDepot"), () =>
        {
            if (Find() is { } t)
            {
                ui.OpenRailDepot(t.Depot >= 0 ? t.Depot : t.HomeDepot);
            }
        })
        { VisibleWhen = () => Find() is { Mode: TrainMode.InDepot } });

        var service = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
        service.Add(new Label(TextRef.Dynamic(Tick, s => Find() is not { } t ? string.Empty
            : t.ServiceInterval == 0 ? s.Get("vehicle.service.never")
            : s.Format("vehicle.service", ("days", t.ServiceInterval.ToString(CultureInfo.InvariantCulture))))) { MinWidth = 200, Margin = new Thickness(0, 4, 0, 0) });
        service.Add(new Button(TextRef.Of("vehicle.service.less"), () => ChangeService(session, company, trainId, -30)));
        service.Add(new Button(TextRef.Of("vehicle.service.more"), () => ChangeService(session, company, trainId, 30)));
        window.Content = content;
        return window;
    }

    private static void ChangeService(GameSession session, int company, int trainId, int delta)
    {
        if (session.Simulation.Trains!.Find(trainId) is { } train)
        {
            session.Submit(new SetTrainServiceIntervalCommand(company, trainId, Math.Clamp(train.ServiceInterval + delta, 0, 990)));
        }
    }
}

/// <summary>
/// The rail depot window (FR-011, FR-029, clarification Q3, playtest review E): a framed list of the trains inside, each
/// drawn as a strip of side-view pictures of its locomotive and wagons in order (click a vehicle to select it, then
/// remove it; open, start or sell the train), and the purchase grid with locomotives and wagons on separate tabs. A
/// wagon is added to the selected train; a locomotive starts a new train (or joins the selected one).
/// </summary>
internal static class RailDepotWindow
{
    public const string Kind = "railDepot";

    public static UiWindow Create(ITrainUi ui, int depotId)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var trains = session.Simulation.Trains!;
        var company = session.Construction.Player.Id;
        var window = new UiWindow(Kind, TextRef.Of("railDepot.title")) { Key = $"railDepot:{depotId}" };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        var selected = -1;
        var selectedPart = -1;

        bool PartSelected(int trainId) => selected == trainId && selectedPart >= 0 && trains.Find(trainId) is { } t && selectedPart < t.Parts.Count;

        content.Add(new Label(TextRef.Of("depot.inside"), TextSize.Title));
        var frame = content.Add(new Panel { Style = PanelStyle.Input, Padding = new Thickness(6) });
        frame.Add(new RebuildingPanel(() => trains.Version ^ (session.Simulation.CurrentTick / 20 << 20), panel =>
        {
            panel.Spacing = 4;
            var any = false;
            for (var slot = 0; slot < trains.Count; slot++)
            {
                var train = trains.TrainAt(slot);
                if (train.Depot != depotId || train.Owner != company)
                {
                    continue;
                }

                if (any)
                {
                    panel.Add(new Separator());
                }

                any = true;
                var id = train.Id;
                if (selected < 0 || trains.Find(selected) is not { Mode: TrainMode.InDepot } current || current.Depot != depotId)
                {
                    selected = id;
                    selectedPart = -1;
                }

                var header = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
                header.Add(new Button(TextRef.Dynamic(() => trains.Version, s => TrainTexts.Name(s, trains, id)), () =>
                {
                    selected = id;
                    selectedPart = -1;
                })
                {
                    MinWidth = 180,
                    IsSelected = () => selected == id,
                    Tooltip = TextRef.Dynamic(() => trains.Version, s => TrainTexts.Consist(s, trains, id)),
                });
                header.Add(new Button(TextRef.Of("vehicle.open"), () => ui.OpenTrain(id)));
                header.Add(new Button(TextRef.Of("vehicle.start"), () => session.Submit(new StartTrainCommand(company, id, true))));
                header.Add(new Button(TextRef.Of("vehicle.sell"), () => session.Submit(new SellRailVehicleCommand(company, id)))
                {
                    Tooltip = TextRef.Of("railDepot.sellTrain.tooltip"),
                });
                header.Add(new Button(TextRef.Of("railDepot.removePart"), () =>
                {
                    if (PartSelected(id))
                    {
                        session.Submit(new SellRailVehicleCommand(company, id, selectedPart));
                        selectedPart = -1;
                    }
                })
                {
                    Tooltip = TextRef.Of("railDepot.removePart.tooltip"),
                    VisibleWhen = () => PartSelected(id),
                });

                // The consist, front first, as pictures of the voxel models (no text; the name is in the tooltip).
                var strip = panel.Add(new WrapPanel { Spacing = 1, Width = CatalogGrid.GridWidth - 16, Margin = new Thickness(4, 2, 0, 2) });
                for (var p = 0; p < train.Parts.Count; p++)
                {
                    var index = p;
                    var model = trains.ModelOf(train.Parts[p]);
                    strip.Add(new VehicleImage(session.CatalogModels, "train:" + model.Id, (uint)model.Color, ThumbnailAngle.Side)
                    {
                        Tooltip = TextRef.Dynamic(() => 0, s => s.Format("railDepot.part.tooltip", ("name", s.Get(model.NameKey)))),
                        OnClick = () =>
                        {
                            selectedPart = selected == id && selectedPart == index ? -1 : index;
                            selected = id;
                        },
                        IsSelected = () => selected == id && selectedPart == index,
                    });
                }
            }

            if (!any)
            {
                selected = -1;
                selectedPart = -1;
                panel.Add(new Label(TextRef.Of("depot.empty")) { Color = TextColor.Muted, Width = CatalogGrid.GridWidth - 16 });
            }
        }));

        content.Add(new Label(TextRef.Of("depot.buy"), TextSize.Title) { Margin = new Thickness(0, 6, 0, 0) });
        DepotCatalog.Add(content, ui, true, (panel, m) =>
        {
            var model = trains.Rules.Models[m];
            var row = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 2 });
            row.Add(new Label(TextRef.Dynamic(() => 0, s => TrainTexts.ModelFigures(s, ui, model))) { Wrap = true, Width = CatalogGrid.GridWidth });
            var cargos = new List<DropdownChoice>();
            for (var c = 0; c < session.Simulation.Content.CargoCount; c++)
            {
                if (model.Carries(c))
                {
                    var cargo = c;
                    cargos.Add(new DropdownChoice(TextRef.Dynamic(() => 0, s => VehicleTexts.CargoName(s, session, cargo)), session.Simulation.Content.Cargo(c).Id));
                }
            }

            row.Add(new Label(TextRef.Dynamic(() => 0, s => DepotCatalog.CargoList(s, session, model.Carries))) { Wrap = true, Width = CatalogGrid.GridWidth });
            var chosen = 0;
            var buy = row.Add(new StackPanel(Orientation.Horizontal) { Spacing = 6 });
            if (cargos.Count > 1)
            {
                buy.Add(new Dropdown(cargos, () => chosen, index => chosen = index));
            }

            string Cargo() => cargos.Count == 0 ? string.Empty : (string)cargos[Math.Min(chosen, cargos.Count - 1)].Value;
            if (model.Kind == RollingStockKind.Locomotive)
            {
                buy.Add(new Button(TextRef.Of("railDepot.newTrain"), () => session.Submit(new BuyRailVehicleCommand(company, depotId, model.Id, Cargo()))));
            }

            buy.Add(new Button(TextRef.Of("railDepot.addToTrain"), () =>
            {
                if (selected >= 0)
                {
                    session.Submit(new BuyRailVehicleCommand(company, depotId, model.Id, Cargo(), selected));
                }
            })
            {
                VisibleWhen = () => selected >= 0,
                Tooltip = TextRef.Dynamic(() => trains.Version ^ ((long)selected << 32),
                    s => s.Format("railDepot.addToTrain.tooltip", ("train", TrainTexts.Name(s, trains, selected)))),
            });
            if (model.Kind == RollingStockKind.Wagon)
            {
                buy.Add(new Button(TextRef.Of("railDepot.addFive"), () =>
                {
                    for (var i = 0; i < 5 && selected >= 0; i++)
                    {
                        session.Submit(new BuyRailVehicleCommand(company, depotId, model.Id, Cargo(), selected));
                    }
                })
                { VisibleWhen = () => selected >= 0 });
            }
        });
        window.Content = new ScrollArea(content) { MaxHeight = 560 };
        return window;
    }
}

/// <summary>The list of the company's trains: one button per train opens its window.</summary>
internal static class TrainsWindow
{
    public const string Kind = "trains";

    public static UiWindow Create(ITrainUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var trains = session.Simulation.Trains!;
        var company = session.Construction.Player.Id;
        var window = new UiWindow(Kind, TextRef.Of("trains.title")) { Key = "trains", SingleInstance = true };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 4 };
        content.Add(new RebuildingPanel(() => trains.Version, panel =>
        {
            var any = false;
            for (var slot = 0; slot < trains.Count && slot < 200; slot++)
            {
                var train = trains.TrainAt(slot);
                if (train.Owner != company)
                {
                    continue;
                }

                any = true;
                var id = train.Id;
                panel.Add(new Button(TextRef.Dynamic(() => session.Simulation.CurrentTick / 20, s => TrainTexts.Name(s, trains, id) + " — " + TrainTexts.Status(s, session, id)),
                    () => ui.OpenTrain(id))
                {
                    HorizontalAlignment = Alignment.Start,
                });
            }

            if (!any)
            {
                panel.Add(new Label(TextRef.Of("trains.none")) { Color = TextColor.Muted, Wrap = true, Width = 300 });
            }
        }));
        window.Content = content;
        return window;
    }
}
