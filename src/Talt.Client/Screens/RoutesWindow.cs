using System.Globalization;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Intermodal;
using Talt.Core.Rails;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// The company's routes and vehicles (feature 023, contracts/ui.md "Routes window", key F4): a route is the set of
/// vehicles that share one destination list. Routes are read-only here; vehicles are edited in their own windows.
/// </summary>
internal static class RoutesWindow
{
    public const string Kind = "routes";

    public static UiWindow Create(IVehicleUi ui, Action<bool, int> locate, Action<int>? locateIntermodal = null)
    {
        var tabs = new TabControl();
        tabs.AddTab(TextRef.Of("routes.title"), new RouteDirectory(ui).Build());
        tabs.AddTab(TextRef.Of("directory.fleet"), new FleetDirectory(ui, locate, locateIntermodal).Build());
        return new UiWindow(Kind, TextRef.Of("directory.title")) { Key = Kind, SingleInstance = true, Content = tabs };
    }

    /// <summary>The vehicles following one route, each opening its window.</summary>
    internal static Widget RouteVehicles(IVehicleUi ui, int listId)
    {
        void Inspect(bool rail, int id) => ui.OpenVehicleRef(new VehicleRef(rail ? FleetKind.Train : FleetKind.Road, id));
        return new FleetDirectory(ui, Inspect, id => ui.OpenVehicleRef(new VehicleRef(FleetKind.Intermodal, id)), listId).Build();
    }

    /// <summary>The vehicles whose destinations can be copied to <paramref name="target"/> (contracts/ui.md "Copy picker").</summary>
    public static UiWindow CopyPicker(IVehicleUi ui, VehicleRef target)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var window = new UiWindow("copyDestinations", TextRef.Of("destinations.copy.title")) { Key = $"copy:{(int)target.Kind}:{target.Id}" };
        var directory = new CopySourceDirectory(ui, target, window);
        var panel = directory.Build();
        panel.Add(new Button(TextRef.Of("destinations.copy.pickOnMap"), () =>
        {
            window.Manager?.Close(window);
            ui.StartCopyPick(target);
        })
        {
            Icon = "pointer",
            HorizontalAlignment = Alignment.Start,
            Tooltip = TextRef.Of("destinations.copy.pickOnMap.tooltip"),
        });
        window.Content = panel;
        return window;
    }

    /// <summary>
    /// Copies the destinations of <paramref name="source"/> to <paramref name="target"/>, telling the player which
    /// stations the target cannot serve and so were left out (spec FR-009).
    /// </summary>
    public static void Copy(IVehicleUi ui, VehicleRef target, VehicleRef source)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var simulation = session.Simulation;
        session.Submit(new CopyDestinationsCommand(session.Construction.Player.Id, target, source));
        var rows = VehicleDestinations.RowsOf(simulation, source);
        var left = new List<int>();
        foreach (var row in rows)
        {
            if (VehicleDestinations.StationProblem(simulation, target, row.StationId) is not null && !left.Contains(row.StationId))
            {
                left.Add(row.StationId);
            }
        }

        if (left.Count > 0 && left.Count < rows.Length)
        {
            ui.ShowMessage(TextRef.Dynamic(() => 0, s => s.Format("destinations.copy.leftOut",
                ("stations", string.Join(", ", left.Select(id => VehicleTexts.StationName(s, session, id)))))));
        }
    }

    private abstract class Directory(IVehicleUi ui)
    {
        private (long Period, int Roads, int Trains, int Lists, int Intermodal) _snapshot;
        private bool _dirty = true;
        private readonly Dictionary<int, string> _stationNames = [];
        private (Strings? Language, int Stations) _nameVersion;
        protected IVehicleUi Ui { get; } = ui;
        protected GameSession Session => Ui.Session;
        protected RoadVehicleSystem Roads => Session.RoadVehicles!;
        protected TrainSystem Trains => Session.Simulation.Trains!;
        protected DestinationListRegistry Lists => Roads.Lists;
        protected int Owner => Session.Construction.Player.Id;
        protected int Mode { get; private set; }
        protected long Revision { get; private set; }

        protected abstract int Count { get; }
        protected abstract void Collect();
        protected abstract long KeyAt(int index);
        protected abstract TableCell Cell(Strings strings, long key, int column);
        protected abstract void Select(long key);

        protected void Filter(StackPanel controls, string[] keys, Action<int> changed)
        {
            var choices = new List<DropdownChoice>(keys.Length);
            for (var i = 0; i < keys.Length; i++)
            {
                choices.Add(new DropdownChoice(TextRef.Of(keys[i]), i));
            }

            var selected = 0;
            controls.Add(new Dropdown(choices, () => selected, i =>
            {
                selected = i;
                changed(i);
                _dirty = true;
            }) { MinWidth = 94 });
        }

        protected void ModeFilter(StackPanel controls) =>
            Filter(controls, ["directory.allModes", "directory.road", "directory.rail", "directory.ship", "directory.aircraft"], i => Mode = i);

        /// <summary>Whether a list of <paramref name="mode"/> passes the mode filter.</summary>
        protected bool ModeMatches(ServiceMode mode) => Mode == 0 || Mode == (int)mode + 1;

        protected void Invalidate() => _dirty = true;

        protected void AddTable(StackPanel content, string[] headers, float[] widths)
        {
            var header = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 0 });
            for (var i = 0; i < headers.Length; i++)
            {
                header.Add(new Label(TextRef.Of(headers[i]), TextSize.Small) { Width = widths[i], Color = TextColor.Muted });
            }

            content.Add(new VirtualTable(widths, Refresh, KeyAt, () => Revision, Cell, Select));
            content.Add(new Label(TextRef.Dynamic(() => Revision, s => Count == 0 ? s.Get(EmptyKey) : string.Empty)) { Color = TextColor.Muted });
        }

        protected virtual string EmptyKey => "directory.empty";

        protected string StationName(Strings s, int station)
        {
            var version = (s, Session.Simulation.Stations!.Version);
            if (version != _nameVersion)
            {
                _stationNames.Clear();
                _nameVersion = version;
            }

            if (!_stationNames.TryGetValue(station, out var name))
            {
                name = VehicleTexts.StationName(s, Session, station);
                _stationNames.Add(station, name);
            }

            return name;
        }

        protected TableCell RouteCell(Strings s, int list) =>
            Lists.Exists(list) ? new TableCell(null, Lists.NumberOf(list), NumberTemplate: s.Get("routes.name")) : s.Get("routes.noRoute");

        private int Refresh()
        {
            var version = (Session.Simulation.CurrentTick / GameClock.TicksPerSecondAtNormalSpeed, Roads.Version, Trains.Version, Lists.Version, Session.Simulation.Intermodal?.Version ?? 0);
            if (_dirty || _snapshot != version)
            {
                _snapshot = version;
                _dirty = false;
                Collect();
                Revision++;
            }

            return Count;
        }
    }

    private class FleetDirectory(IVehicleUi ui, Action<bool, int> locate, Action<int>? locateIntermodal, int? listId = null) : Directory(ui)
    {
        protected const long RailBit = 1L << 32;
        protected const long IntermodalBit = 2L << 32;
        private readonly List<long> _ids = [];
        private int _condition;
        protected override int Count => _ids.Count;
        protected List<long> Ids => _ids;

        public virtual StackPanel Build()
        {
            var panel = new StackPanel(Orientation.Vertical) { Spacing = 4 };
            if (listId.HasValue)
            {
                AddTable(panel, ["directory.number", "directory.vehicle", "directory.status", "directory.target", "directory.load"],
                    [45, 134, 105, 190, 68]);
                return panel;
            }

            var filters = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
            ModeFilter(filters);
            Filter(filters, ["directory.allVehicles", "directory.running", "directory.loading", "directory.broken",
                "directory.loss", "directory.old"], i => _condition = i);
            AddTable(panel, ["directory.number", "directory.vehicle", "directory.status", "directory.target", "directory.route", "directory.alerts"], [50, 145, 110, 185, 80, 155]);
            return panel;
        }

        protected override void Collect()
        {
            _ids.Clear();
            if (Mode is 0 or 1)
            {
                for (var i = 0; i < Roads.Count; i++)
                {
                    if (Roads.OwnerAt(i) == Owner && (!listId.HasValue || Roads.ListAt(i) == listId) && MatchesRoad(i))
                    {
                        _ids.Add(Roads.IdAt(i));
                    }
                }
            }

            if (Mode is 0 or 2)
            {
                for (var i = 0; i < Trains.Count; i++)
                {
                    var t = Trains.TrainAt(i);
                    if (t.Owner == Owner && (!listId.HasValue || t.ListId == listId) && MatchesTrain(t))
                    {
                        _ids.Add(RailBit | (uint)t.Id);
                    }
                }
            }

            if (Mode is 0 or 3 or 4 && Session.Simulation.Intermodal is { } fleet)
            {
                for (var i = 0; i < fleet.Count; i++)
                {
                    var v = fleet.At(i);
                    var model = Session.Construction.Terminals.Rules.Models[v.Model];
                    if (v.Owner == Owner && (!listId.HasValue || v.ListId == listId) && (Mode == 0 || Mode == (model.IsAircraft ? 4 : 3))
                        && (_condition == 0 || (_condition == 1 && v.Phase is IntermodalPhase.Cruising or IntermodalPhase.Sailing)
                        || (_condition == 2 && v.Phase == IntermodalPhase.Servicing)
                        || (_condition == 4 && v.ProfitThisYear < 0) || (_condition == 5 && v.AgeDays >= model.LifeYears * 365)))
                    {
                        _ids.Add(IntermodalBit | (uint)v.Id);
                    }
                }
            }
        }

        private bool MatchesRoad(int i) => _condition switch
        {
            1 => Roads.StatusAt(i) == RoadVehicleStatus.Driving,
            2 => Roads.StatusAt(i) == RoadVehicleStatus.Loading,
            3 => Roads.StatusAt(i) == RoadVehicleStatus.BrokenDown,
            4 => Roads.ProfitThisYearAt(i) < 0,
            5 => RoadOld(i),
            _ => true,
        };

        private bool MatchesTrain(Train t) => _condition switch
        {
            1 => TrainSystem.StatusOf(t) == TrainStatus.Running,
            2 => TrainSystem.StatusOf(t) == TrainStatus.Loading,
            3 => TrainSystem.StatusOf(t) == TrainStatus.BrokenDown,
            4 => t.ProfitThisYear < 0,
            5 => TrainOld(t),
            _ => true,
        };

        private bool RoadOld(int slot) => Roads.AgeDaysAt(slot) >= Roads.ModelAt(slot).LifeYears * 365;
        private bool TrainOld(Train train) => train.Parts.Count > 0 && train.AgeDays >= Trains.ModelOf(train.Parts[0]).LifeYears * 365;

        protected override long KeyAt(int index) => _ids[index];

        protected override void Select(long key)
        {
            if ((key & IntermodalBit) != 0)
            {
                locateIntermodal?.Invoke((int)key);
            }
            else
            {
                locate((key & RailBit) != 0, (int)key);
            }
        }

        protected override TableCell Cell(Strings s, long key, int column)
        {
            var id = (int)key;
            if ((key & IntermodalBit) != 0 && Session.Simulation.Intermodal?.Find(id) is { } v)
            {
                var model = Session.Construction.Terminals.Rules.Models[v.Model];
                return column switch
                {
                    0 => id,
                    1 => s.Get(model.NameKey),
                    2 => s.Get(TerminalWindows.StatusKey(v.Phase)),
                    3 => v.TargetStationId >= 0 ? StationName(s, v.TargetStationId) : string.Empty,
                    4 when listId.HasValue => TableCell.Gauge(InfoRows.Share(v.Hold.Total, model.Capacity), InfoRows.CargoColor(Session.Simulation.Content, v.Cargo)),
                    4 => RouteCell(s, v.ListId),
                    _ => Alerts(s, v.ProfitThisYear < 0, v.AgeDays >= model.LifeYears * 365),
                };
            }

            if ((key & (RailBit | IntermodalBit)) == 0 && Roads.SlotOf(id) is var slot && slot >= 0)
            {
                return column switch
                {
                    0 => id,
                    1 => s.Get(Roads.ModelAt(slot).NameKey),
                    2 => s.Get(RoadStatusKeys[(int)Roads.StatusAt(slot)]),
                    3 => Roads.TargetKindAt(slot) switch
                    {
                        VehicleTargetKind.Stop => StationName(s, Roads.TargetIdAt(slot)),
                        VehicleTargetKind.Depot => s.Get("vehicle.target.depot"),
                        _ => string.Empty,
                    },
                    4 when listId.HasValue => TableCell.Gauge(InfoRows.Share(Roads.HoldAt(slot).Total, Roads.ModelAt(slot).Capacity), InfoRows.CargoColor(Session.Simulation.Content, Roads.CargoAt(slot))),
                    4 => RouteCell(s, Roads.ListAt(slot)),
                    _ => Alerts(s, Roads.ProfitThisYearAt(slot) < 0, RoadOld(slot)),
                };
            }

            if ((key & RailBit) != 0 && Trains.Find(id) is { } t)
            {
                return column switch
                {
                    0 => id,
                    1 => t.Parts.Count > 0 ? s.Get(Trains.ModelOf(t.Parts[0]).NameKey) : string.Empty,
                    2 => s.Get(TrainStatusKeys[(int)TrainSystem.StatusOf(t)]),
                    3 => t.TargetKind switch
                    {
                        RouteGoalKind.Station => StationName(s, t.TargetId),
                        RouteGoalKind.Depot or RouteGoalKind.AnyDepot => s.Get("vehicle.target.depot"),
                        _ => string.Empty,
                    },
                    4 when listId.HasValue => TableCell.Gauge(RouteWindow.TrainLoad(Trains, t, Session.Simulation.Content.CargoCount), null),
                    4 => RouteCell(s, t.ListId),
                    _ => Alerts(s, t.ProfitThisYear < 0, TrainOld(t)),
                };
            }

            return string.Empty;
        }

        private static readonly string[] RoadStatusKeys = ["vehicle.status.indepot", "vehicle.status.stopped", "directory.running",
            "directory.loading", "directory.waiting", "directory.toDepot", "directory.broken", "directory.stuck", "directory.noRoute", "directory.noDestinations"];
        private static readonly string[] TrainStatusKeys = ["train.status.indepot", "train.status.stopped", "directory.running",
            "directory.loading", "directory.signal", "directory.toDepot", "directory.broken", "directory.noRoute", "directory.noDestinations", "directory.stuck"];

        private static string Alerts(Strings s, bool loss, bool old) => (loss, old) switch
        {
            (true, true) => s.Get("directory.lossAndOld"),
            (true, false) => s.Get("directory.loss"),
            (false, true) => s.Get("directory.old"),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// The company's vehicles whose destinations the target can use: at least one station it can serve. Rows whose copy
    /// would leave stations out are marked; picking a row copies (contracts/ui.md "Copy picker").
    /// </summary>
    private sealed class CopySourceDirectory(IVehicleUi ui, VehicleRef target, UiWindow window) : Directory(ui)
    {
        private const long RailBit = 1L << 32;
        private const long IntermodalBit = 2L << 32;
        private readonly List<long> _ids = [];
        private readonly Dictionary<int, (int Kept, int Total)> _fit = [];
        private readonly Destination[] _scratch = new Destination[DestinationListRegistry.MaxDestinations];
        private readonly Dictionary<int, string> _routeStations = [];
        private (Strings? Language, int Lists, int Stations) _routeStationsVersion;
        private TextInput? _search;
        private string _searched = string.Empty;
        private Strings? _strings;
        protected override int Count => _ids.Count;
        protected override string EmptyKey => "destinations.copy.none";

        public StackPanel Build()
        {
            var panel = new StackPanel(Orientation.Vertical) { Spacing = 4 };
            var filters = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
            ModeFilter(filters);
            filters.Add(new Label(TextRef.Of("destinations.copy.search")) { Margin = new Thickness(0, 4, 0, 0) });
            _search = filters.Add(new TextInput(string.Empty, 40) { MinWidth = 160 });
            _search.OnChanged = _ => Invalidate();
            AddTable(panel, ["directory.number", "directory.vehicle", "directory.route", "destinations.copy.stations", "destinations.copy.fit"],
                [50, 140, 70, 260, 110]);
            return panel;
        }

        protected override void Collect()
        {
            _ids.Clear();
            _fit.Clear();
            _searched = _search?.Text.Trim() ?? string.Empty;
            var simulation = Session.Simulation;
            void Consider(FleetKind kind, int id, int owner, int list)
            {
                if (owner != Owner || list < 0 || (kind == target.Kind && id == target.Id) || !ModeMatches(Lists.ModeOf(list)))
                {
                    return;
                }

                if (!_fit.TryGetValue(list, out var fit))
                {
                    var rows = Lists.RowsOf(list);
                    fit = (VehicleDestinations.Filter(simulation, target, rows, _scratch), rows.Length);
                    _fit[list] = fit;
                }

                if (fit.Kept > 0 && Matches(id, list))
                {
                    _ids.Add((kind == FleetKind.Train ? RailBit : kind == FleetKind.Intermodal ? IntermodalBit : 0) | (uint)id);
                }
            }

            for (var i = 0; i < Roads.Count; i++)
            {
                Consider(FleetKind.Road, Roads.IdAt(i), Roads.OwnerAt(i), Roads.ListAt(i));
            }

            if (simulation.Trains is { } trains)
            {
                for (var i = 0; i < trains.Count; i++)
                {
                    var t = trains.TrainAt(i);
                    Consider(FleetKind.Train, t.Id, t.Owner, t.ListId);
                }
            }

            if (simulation.Intermodal is { } fleet)
            {
                for (var i = 0; i < fleet.Count; i++)
                {
                    var v = fleet.At(i);
                    Consider(FleetKind.Intermodal, v.Id, v.Owner, v.ListId);
                }
            }
        }

        /// <summary>The search text matches the vehicle number, the route number or a station name.</summary>
        private bool Matches(int id, int list)
        {
            if (_searched.Length == 0)
            {
                return true;
            }

            if (id.ToString(CultureInfo.InvariantCulture) == _searched || Lists.NumberOf(list).ToString(CultureInfo.InvariantCulture) == _searched)
            {
                return true;
            }

            // Station names need the language, known once a row has been drawn.
            return _strings is not null && Stations(_strings, list).Contains(_searched, StringComparison.CurrentCultureIgnoreCase);
        }

        private static VehicleRef RefOf(long key) =>
            new((key & IntermodalBit) != 0 ? FleetKind.Intermodal : (key & RailBit) != 0 ? FleetKind.Train : FleetKind.Road, (int)key);

        protected override long KeyAt(int index) => _ids[index];

        protected override void Select(long key)
        {
            window.Manager?.Close(window);
            Copy(Ui, target, RefOf(key));
        }

        protected override TableCell Cell(Strings s, long key, int column)
        {
            _strings = s;
            var source = RefOf(key);
            var list = VehicleDestinations.ListIdOf(Session.Simulation, source);
            if (!Lists.Exists(list))
            {
                return string.Empty;
            }

            return column switch
            {
                0 => source.Id,
                1 => VehicleKindName(s, source),
                2 => RouteCell(s, list),
                3 => Stations(s, list),
                _ => _fit.TryGetValue(list, out var fit) && fit.Kept < fit.Total
                    ? s.Format("destinations.copy.partial", ("kept", fit.Kept.ToString(CultureInfo.InvariantCulture)), ("total", fit.Total.ToString(CultureInfo.InvariantCulture)))
                    : s.Get("destinations.copy.full"),
            };
        }

        private string VehicleKindName(Strings s, VehicleRef vehicle)
        {
            var simulation = Session.Simulation;
            return vehicle.Kind switch
            {
                FleetKind.Road when Roads.SlotOf(vehicle.Id) is var slot and >= 0 => s.Get(Roads.ModelAt(slot).NameKey),
                FleetKind.Train when simulation.Trains?.Find(vehicle.Id) is { Parts.Count: > 0 } t => s.Get(Trains.ModelOf(t.Parts[0]).NameKey),
                FleetKind.Intermodal when simulation.Intermodal?.Find(vehicle.Id) is { } v => s.Get(Session.Construction.Terminals.Rules.Models[v.Model].NameKey),
                _ => string.Empty,
            };
        }

        /// <summary>"Station A – Station B – …": the list's stations, cached until a list, a station or the language changes.</summary>
        private string Stations(Strings s, int list)
        {
            var version = (s, Lists.Version, Session.Simulation.Stations!.Version);
            if (version != _routeStationsVersion)
            {
                _routeStations.Clear();
                _routeStationsVersion = version;
            }

            if (!_routeStations.TryGetValue(list, out var text))
            {
                text = RouteWindow.StationsText(s, Session, Lists, list, StationName);
                _routeStations.Add(list, text);
            }

            return text;
        }
    }

    /// <summary>One row per route of the company with its summed figures (spec FR-015).</summary>
    private sealed class RouteDirectory(IVehicleUi ui) : Directory(ui)
    {
        private readonly List<int> _ids = [];
        private readonly RouteSummaries _summaries = new();
        private readonly Dictionary<int, string> _routeStations = [];
        private (Strings? Language, int Lists, int Stations) _routeStationsVersion;
        private readonly string[] _headers = ["directory.route", "routes.mode", "routes.stations", "directory.vehicles", "directory.thisYear",
            "directory.lastYear", "directory.passengers", "directory.freight", "directory.load"];
        private int _profitFilter;
        private int _sort;
        private bool _ascending = true;
        private Comparison<int>? _compare;
        protected override int Count => _ids.Count;
        protected override string EmptyKey => "routes.none";

        public StackPanel Build()
        {
            var panel = new StackPanel(Orientation.Vertical) { Spacing = 4 };
            var filters = panel.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
            ModeFilter(filters);
            Filter(filters, ["directory.allResults", "directory.profit", "directory.loss"], i => _profitFilter = i);
            filters.Add(new Label(TextRef.Of("directory.sort")));
            Filter(filters, _headers, i => _sort = i);
            filters.Add(new Button(TextRef.Dynamic(() => _ascending ? 1 : 0,
                s => s.Get(_ascending ? "directory.ascending" : "directory.descending")), () =>
                {
                    _ascending = !_ascending;
                    Invalidate();
                })
            {
                IconSelector = () => _ascending ? "moveUp" : "moveDown",
            });
            AddTable(panel, _headers, [62, 70, 220, 60, 100, 100, 76, 66, 60]);
            return panel;
        }

        protected override void Collect()
        {
            _ids.Clear();
            _summaries.Refresh(Session.Simulation);
            for (var i = 0; i < Lists.Count; i++)
            {
                var id = Lists.IdAt(i);
                var profit = _summaries[id].Current.Profit;
                if (Lists.OwnerOf(id) == Owner && ModeMatches(Lists.ModeOf(id))
                    && (_profitFilter != 1 || profit > 0) && (_profitFilter != 2 || profit < 0))
                {
                    _ids.Add(id);
                }
            }

            _ids.Sort(_compare ??= Compare);
        }

        private int Compare(int a, int b)
        {
            var result = _sort switch
            {
                0 => Lists.NumberOf(a).CompareTo(Lists.NumberOf(b)),
                1 => Lists.ModeOf(a).CompareTo(Lists.ModeOf(b)),
                2 => Lists.StopCount(a).CompareTo(Lists.StopCount(b)),
                _ => Metric(a, _sort).CompareTo(Metric(b, _sort)),
            };
            if (result == 0)
            {
                result = Lists.NumberOf(a).CompareTo(Lists.NumberOf(b));
            }

            return _ascending ? result : -Math.Sign(result);
        }

        private long Metric(int id, int column)
        {
            var summary = _summaries[id];
            var stats = summary.Current;
            return column switch
            {
                3 => summary.Vehicles,
                4 => stats.Profit,
                5 => summary.HasPrevious ? summary.Previous.Profit : long.MinValue,
                6 => stats.Passengers,
                7 => stats.Freight,
                _ => stats.LoadPercent ?? -1,
            };
        }

        protected override long KeyAt(int index) => _ids[index];

        protected override void Select(long key)
        {
            if (Lists.Exists((int)key))
            {
                Ui.OpenRoute((int)key);
            }
        }

        protected override TableCell Cell(Strings s, long key, int column)
        {
            var id = (int)key;
            if (!Lists.Exists(id))
            {
                return string.Empty;
            }

            switch (column)
            {
                case 0:
                    return RouteCell(s, id);
                case 1:
                    return s.Get(RouteWindow.ModeKey(Lists.ModeOf(id)));
                case 2:
                    var version = (s, Lists.Version, Session.Simulation.Stations!.Version);
                    if (version != _routeStationsVersion)
                    {
                        _routeStations.Clear();
                        _routeStationsVersion = version;
                    }

                    if (!_routeStations.TryGetValue(id, out var text))
                    {
                        text = RouteWindow.StationsText(s, Session, Lists, id, StationName);
                        _routeStations.Add(id, text);
                    }

                    return text;
            }

            var value = Metric(id, column);
            return column switch
            {
                5 when value == long.MinValue => s.Get("directory.noSample"),
                4 or 5 => Ui.MoneyCell(value, s),
                8 => value < 0 ? s.Get("directory.noSample") : new TableCell(null, value / 100m, "P0"),
                _ => new TableCell(null, value, "N0"),
            };
        }
    }
}

/// <summary>
/// A route's read-only window (contracts/ui.md "Routes window"): a strip of its stations with a mark per vehicle, the
/// stations in order with their rules, its summed figures and the vehicles following it.
/// </summary>
internal static class RouteWindow
{
    public const string Kind = "route";

    /// <summary>Longest stations text shown in a table cell before it is cut with "…".</summary>
    private const int MaxStationsText = 60;

    public static UiWindow Create(IVehicleUi ui, int listId)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var session = ui.Session;
        var lists = session.RoadVehicles!.Lists;
        var window = new UiWindow(Kind, TextRef.Dynamic(() => lists.Version, s => VehicleTexts.RouteName(s, lists, listId))) { Key = $"route:{listId}" };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        var scratch = new List<int>();

        // The stations as a strip with a mark per vehicle, refreshed every 10 ticks.
        content.Add(new StopStrip(() => lists.StopCount(listId),
            () => (session.Simulation.CurrentTick / 10) ^ ((long)lists.Version << 40),
            into => RouteMarkers(session, listId, scratch, into))
        {
            Tooltip = TextRef.Of("routes.strip.tooltip"),
            VisibleWhen = () => lists.StopCount(listId) > 0,
        });

        var summaries = new RouteSummaries();
        var summaryPeriod = -1L;
        RouteSummary Summary()
        {
            // At most twice a game second at normal speed, and only while the window is drawn.
            var period = session.Simulation.CurrentTick / (GameClock.TicksPerSecondAtNormalSpeed / 2);
            if (period != summaryPeriod)
            {
                summaryPeriod = period;
                summaries.Refresh(session.Simulation);
            }

            return summaries[listId];
        }

        content.Add(new RebuildingPanel(() => lists.Version, panel =>
        {
            if (!lists.Exists(listId))
            {
                panel.Add(new Label(TextRef.Of("routes.gone")) { Color = TextColor.Muted });
                return;
            }

            panel.Add(new Label(TextRef.Dynamic(() => 0, s => s.Get(ModeKey(lists.ModeOf(listId))))) { Color = TextColor.Muted });
            for (var i = 0; i < lists.StopCount(listId); i++)
            {
                var index = i;
                var stop = lists.StopAt(listId, i);
                panel.Add(new Label(TextRef.Dynamic(() => 0, s => s.Format("routes.stop",
                    ("number", (index + 1).ToString(CultureInfo.InvariantCulture)),
                    ("station", VehicleTexts.StationName(s, session, stop.StationId)),
                    ("rule", s.Get($"destinations.rule.{stop.Rule.ToString().ToLowerInvariant()}"))))));
            }
        }));

        content.Add(new Label(TextRef.Dynamic(() => Summary().Current.Profit ^ ((long)Summary().Vehicles << 48), s =>
        {
            var summary = Summary();
            var load = summary.Current.LoadPercent;
            return s.Format("routes.figures", ("vehicles", summary.Vehicles.ToString(CultureInfo.InvariantCulture)),
                ("profit", ui.Money(summary.Current.Profit, s)),
                ("last", summary.HasPrevious ? ui.Money(summary.Previous.Profit, s) : s.Get("directory.noSample")),
                ("passengers", summary.Current.Passengers.ToString("N0", CultureInfo.CurrentCulture)),
                ("freight", summary.Current.Freight.ToString("N0", CultureInfo.CurrentCulture)),
                ("load", load is { } l ? (l / 100m).ToString("P0", CultureInfo.CurrentCulture) : s.Get("directory.noSample")));
        }))
        { Wrap = true, Width = 520, VisibleWhen = () => lists.Exists(listId) });

        content.Add(new Label(TextRef.Of("routes.vehicles"), TextSize.Title));
        content.Add(RoutesWindow.RouteVehicles(ui, listId));
        window.Content = content;
        return window;
    }

    /// <summary>The mode's name key: road, rail, ship or aircraft.</summary>
    public static string ModeKey(ServiceMode mode) => mode switch
    {
        ServiceMode.Rail => "directory.rail",
        ServiceMode.Ship => "directory.ship",
        ServiceMode.Aircraft => "directory.aircraft",
        _ => "directory.road",
    };

    /// <summary>"A – B – C", cut with "…" when long.</summary>
    public static string StationsText(Strings s, GameSession session, DestinationListRegistry lists, int listId, Func<Strings, int, string>? name = null)
    {
        ArgumentNullException.ThrowIfNull(lists);
        var builder = new System.Text.StringBuilder();
        foreach (var row in lists.RowsOf(listId))
        {
            if (builder.Length > 0)
            {
                builder.Append(" – ");
            }

            builder.Append(name is null ? VehicleTexts.StationName(s, session, row.StationId) : name(s, row.StationId));
            if (builder.Length > MaxStationsText)
            {
                builder.Length = MaxStationsText;
                builder.Append('…');
                break;
            }
        }

        return builder.ToString();
    }

    /// <summary>Where the route's vehicles are drawn on its stop strip (see <see cref="StopStrip.Position"/>).</summary>
    public static void RouteMarkers(GameSession session, int listId, List<int> scratch, List<float> into)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentNullException.ThrowIfNull(into);
        var vehicles = session.RoadVehicles!;
        var count = vehicles.Lists.StopCount(listId);
        if (count == 0)
        {
            return;
        }

        vehicles.VehiclesOnList(listId, scratch);
        foreach (var id in scratch)
        {
            var slot = vehicles.SlotOf(id);
            var status = slot < 0 ? RoadVehicleStatus.InDepot : vehicles.StatusAt(slot);
            if (status is not (RoadVehicleStatus.InDepot or RoadVehicleStatus.Stopped or RoadVehicleStatus.GoingToDepot))
            {
                into.Add(StopStrip.Position(vehicles.StopIndexAt(slot), count, status == RoadVehicleStatus.Loading));
            }
        }

        if (session.Simulation.Intermodal is { } fleet)
        {
            for (var i = 0; i < fleet.Count; i++)
            {
                var v = fleet.At(i);
                if (v.ListId == listId && v.StopIndex >= 0)
                {
                    into.Add(StopStrip.Position(v.StopIndex, count, v.Phase == IntermodalPhase.Servicing));
                }
            }
        }

        if (session.Simulation.Trains is not { } trains)
        {
            return;
        }

        for (var i = 0; i < trains.Count; i++)
        {
            var train = trains.TrainAt(i);
            var status = TrainSystem.StatusOf(train);
            if (train.ListId == listId && status is not (TrainStatus.InDepot or TrainStatus.Stopped or TrainStatus.GoingToDepot))
            {
                into.Add(StopStrip.Position(train.StopIndex, count, status == TrainStatus.Loading));
            }
        }
    }

    /// <summary>Cargo on board a train against its total capacity, 0–1.</summary>
    internal static float TrainLoad(TrainSystem trains, Train train, int cargoCount)
    {
        long amount = 0, capacity = 0;
        foreach (var part in train.Parts)
        {
            amount += part.Hold.Total;
        }

        for (var c = 0; c < cargoCount; c++)
        {
            capacity += trains.CapacityOf(train, c);
        }

        return InfoRows.Share(amount, capacity);
    }
}
