using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Content;
using Talt.Core.Finance;
using Talt.Core.Intermodal;
using Talt.Core.Maps;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Headless;

/// <summary>
/// Builds the showcase network (<see cref="ShowcaseCommand"/>) with ordinary player commands, applied one at a time
/// with <see cref="GameSimulation.ProcessPendingCommands"/> so each step sees the result of the one before. Anything
/// the game refuses is skipped. Deterministic for a given map and start year.
/// </summary>
internal sealed class ShowcaseBuilder
{
    private const int Me = Company.PlayerId;
    private const int RailStationLength = 6;

    private readonly GameSimulation _sim;
    private readonly ConstructionState _state;
    private readonly MapData _map;
    private readonly StationRegistry _stations;
    private readonly Talt.Core.Towns.TownRegistry _towns;
    private readonly IndustryFleetView _industries;
    private readonly GameContent _content;
    private readonly RoadVehicleSystem _road;
    private readonly TrainSystem _trains;
    private readonly IntermodalSystem _air;
    private readonly ConstructionPlanner _planner = new();
    private readonly ConstructionPlan _plan = new();
    private readonly Action<string> _log;
    private readonly int _year;
    private readonly Dictionary<string, int> _counts = [];
    private readonly Dictionary<int, TownSite> _townSites = [];
    private readonly HashSet<long> _roadPairs = [];
    private readonly HashSet<int> _usedIndustryCargo = [];
    private readonly string _roadType;
    private CommandResult _last;
    private int _rotation;

    /// <summary>A town's centre road tile, its bus stops and its road depot (-1 when none).</summary>
    private sealed class TownSite
    {
        public int Town;
        public int X;
        public int Z;
        public readonly List<(int Station, int X, int Z)> Stops = [];
        public int Depot = -1;
    }

    public ShowcaseBuilder(GameSimulation simulation, Action<string> log)
    {
        _sim = simulation;
        _state = simulation.Construction ?? throw new InvalidOperationException("The showcase needs a map.");
        _map = _state.Map;
        _stations = simulation.Stations!;
        _towns = simulation.Towns!;
        _industries = new IndustryFleetView(simulation);
        _content = simulation.Content;
        _road = simulation.RoadVehicles!;
        _trains = simulation.Trains!;
        _air = simulation.Intermodal!;
        _log = log;
        _year = simulation.Date.Year;
        _roadType = _year >= 1960 ? "fast" : "paved";
        simulation.CommandProcessed += e => _last = e.Result;
    }

    public void Build()
    {
        if (!_state.Player.HasInfiniteMoney)
        {
            Run(new EnableInfiniteMoneyCommand(Me));
        }

        Phase("passenger rail", BuildPassengerRail);
        Phase("freight rail", BuildFreightRail);
        Phase("airports", BuildAirports);
        Phase("intercity roads", BuildIntercityRoads);
        Phase("town buses", BuildTownBuses);
        Phase("coaches and mail vans", BuildCoaches);
        Phase("road freight", BuildRoadFreight);
        Phase("ships", BuildShips);
        foreach (var (key, value) in _counts.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            _log($"  {key}: {value}");
        }

        _log($"  stations: {_stations.Count}, road vehicles: {_road.Count}, trains: {_trains.Count}, ships and aircraft: {_air.Count}");
    }

    private void Phase(string name, Action action)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        action();
        _log($"{name}: {watch.Elapsed.TotalSeconds:F1} s");
    }

    private void Count(string key, int amount = 1) => _counts[key] = _counts.GetValueOrDefault(key) + amount;

    // ---------------------------------------------------------------- commands

    private bool Run(ISimulationCommand command)
    {
        _last = CommandResult.Rejected("none", "not processed");
        _sim.Submit(command);
        _sim.ProcessPendingCommands();
        return _last.Succeeded;
    }

    private string? _lastReason;

    private bool Fits(ConstructionCommand command)
    {
        var result = command.Preview(_state, _planner, _plan);
        _lastReason = result.ReasonCode;
        return result.Succeeded;
    }

    private bool Build(ConstructionCommand command) => Fits(command) && Run(command);

    private int StationAt(int x, int z) => _stations.TryGetStationAt(x, z, out var id) ? id : -1;

    private static int Distance(int x0, int z0, int x1, int z1) => Math.Abs(x0 - x1) + Math.Abs(z0 - z1);

    private bool IsPlainLand(int x, int z)
    {
        if (!_map.Contains(x, z))
        {
            return false;
        }

        var tile = _map.Index(x, z);
        return !_map.IsWater(tile) && _state.Objects.KindAt(tile) == TileObjectKind.None && !_state.IsIndustry(x, z)
            && !_state.Roads.HasRoad(tile) && !_state.Rails.HasRail(tile) && _map.IsBuildable(x, z);
    }

    /// <summary>Visits tiles in growing square rings round (cx, cz) until <paramref name="visit"/> returns true.</summary>
    private bool Rings(int cx, int cz, int radius, Func<int, int, bool> visit, int from = 0)
    {
        for (var r = from; r <= radius; r++)
        {
            for (var dz = -r; dz <= r; dz++)
            {
                var edge = dz == -r || dz == r;
                for (var dx = -r; dx <= r; dx += edge ? 1 : 2 * r)
                {
                    var x = cx + dx;
                    var z = cz + dz;
                    if (_map.Contains(x, z) && visit(x, z))
                    {
                        return true;
                    }

                    if (r == 0)
                    {
                        break;
                    }
                }
            }
        }

        return false;
    }

    // ---------------------------------------------------------------- models

    private T? Pick<T>(IEnumerable<T> candidates)
        where T : class
    {
        var list = candidates.ToList();
        return list.Count == 0 ? null : list[_rotation++ % list.Count];
    }

    private VehicleModel? RoadModel(StationPieceKind kind, int cargo) => Pick(_road.Rules.Models
        .Where(m => m.Kind == kind && (m.CargoMask & (1UL << cargo)) != 0 && m.AvailableIn(_year)));

    private RollingStockModel? Locomotive(bool electric) => Pick(_trains.Rules.Models
        .Where(m => m.Kind == RollingStockKind.Locomotive && m.Capacity == 0 && m.AvailableIn(_year)
            && (electric ? m.Power == RailPower.Electric : m.Power != RailPower.Electric)));

    private RollingStockModel? Wagon(int cargo) => Pick(_trains.Rules.Models
        .Where(m => m.Kind == RollingStockKind.Wagon && (m.CargoMask & (1UL << cargo)) != 0 && m.AvailableIn(_year)));

    private IntermodalModel? Craft(bool aircraft, int cargo, bool longRunway)
    {
        var id = _content.Cargo(cargo).Id;
        var list = _state.Terminals.Rules.Models
            .Where(m => m.IsAircraft == aircraft && m.Available(_year) && m.CargoIds.Contains(id) && (longRunway || !m.RequiresLongRunway))
            .ToList();
        return list.Count == 0 ? null : list[_rotation++ % list.Count];
    }

    // ---------------------------------------------------------------- vehicles and orders

    private void Orders(VehicleRef vehicle, VehicleRef? first, IReadOnlyList<int> stops)
    {
        if (first is { } source)
        {
            Run(new CopyDestinationsCommand(Me, vehicle, source));
            return;
        }

        for (var i = 0; i < stops.Count; i++)
        {
            Run(new EditDestinationsCommand(Me, vehicle, DestinationEdit.Add, i, stops[i]));
        }
    }

    private int RoadLine(int depot, VehicleModel model, int cargo, IReadOnlyList<int> stops, int vehicles, string key)
    {
        VehicleRef? first = null;
        var bought = 0;
        for (var v = 0; v < vehicles; v++)
        {
            var id = _road.NextId;
            if (!Run(new BuyVehicleCommand(Me, depot, model.Id, _content.Cargo(cargo).Id)))
            {
                break;
            }

            var self = new VehicleRef(FleetKind.Road, id);
            Orders(self, first, stops);
            first ??= self;
            Run(new StartVehicleCommand(Me, id, Start: true));
            bought++;
        }

        if (bought > 0)
        {
            Count(key);
            Count(key + " vehicles", bought);
        }

        return bought;
    }

    private int TrainLine(int depot, int cargo, IReadOnlyList<int> stops, int wagons, bool electric, string key, int trains = 1)
    {
        var locomotive = Locomotive(electric) ?? Locomotive(false);
        var wagon = Wagon(cargo);
        if (locomotive is null || wagon is null)
        {
            return 0;
        }

        // The depot must reach every stop by track, or its trains never leave it.
        var depotTile = _state.RailDepots.TileAt(_state.RailDepots.IndexOf(depot));
        foreach (var stop in stops)
        {
            var (x0, z0, _, _) = _stations.BoundsAt(_stations.SlotOf(stop));
            if (!RailConnected(depotTile, _map.Index(x0, z0)))
            {
                Count(key + " without a joined depot");
                return 0;
            }
        }

        VehicleRef? first = null;
        var built = 0;
        for (var t = 0; t < trains; t++)
        {
            var id = _trains.NextId;
            if (!Run(new BuyRailVehicleCommand(Me, depot, locomotive.Id)))
            {
                break;
            }

            for (var w = 0; w < wagons; w++)
            {
                Run(new BuyRailVehicleCommand(Me, depot, wagon.Id, _content.Cargo(cargo).Id, id));
            }

            if (cargo == _passengers && Wagon(_mail) is { } van)
            {
                Run(new BuyRailVehicleCommand(Me, depot, van.Id, "mail", id));
            }

            var self = new VehicleRef(FleetKind.Train, id);
            Orders(self, first, stops);
            first ??= self;
            Run(new StartTrainCommand(Me, id, Start: true));
            built++;
        }

        if (built > 0)
        {
            Count(key);
            Count(key + " trains", built);
        }

        return built;
    }

    private int CraftLine(int a, int b, IntermodalModel model, int cargo, int count, string key)
    {
        VehicleRef? first = null;
        var bought = 0;
        for (var v = 0; v < count; v++)
        {
            if (!Run(new BuyIntermodalVehicleCommand(Me, v % 2 == 0 ? a : b, model.Id, _content.Cargo(cargo).Id)))
            {
                break;
            }

            var self = new VehicleRef(FleetKind.Intermodal, _air.At(_air.Count - 1).Id);
            Orders(self, first, [a, b]);
            first ??= self;
            bought++;
        }

        if (bought > 0)
        {
            Count(key);
            Count(key + " vehicles", bought);
        }

        return bought;
    }

    private int _passengers => _content.CargoIndex("passengers");

    private int _mail => _content.CargoIndex("mail");

    // ---------------------------------------------------------------- towns

    private List<int> TownsByPopulation() =>
        Enumerable.Range(0, _towns.Count).OrderByDescending(_towns.PopulationOf).ThenBy(t => t).ToList();

    /// <summary>The nearest towns to <paramref name="town"/> between the two distances, nearest first.</summary>
    private IEnumerable<int> Neighbours(int town, int min, int max)
    {
        var (x, z) = _towns.CentreOf(town);
        return Enumerable.Range(0, _towns.Count)
            .Where(t => t != town)
            .Select(t => (Town: t, D: Distance(x, z, _towns.CentreOf(t).X, _towns.CentreOf(t).Z)))
            .Where(p => p.D >= min && p.D <= max)
            .OrderBy(p => p.D).ThenBy(p => p.Town)
            .Select(p => p.Town);
    }

    private static long Pair(int a, int b) => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);

    private TownSite Site(int town)
    {
        if (_townSites.TryGetValue(town, out var site))
        {
            return site;
        }

        var (cx, cz) = _towns.CentreOf(town);
        site = new TownSite { Town = town, X = cx, Z = cz };
        Rings(cx, cz, 12, (x, z) =>
        {
            if (!_state.Roads.HasRoad(_map.Index(x, z)))
            {
                return false;
            }

            (site.X, site.Z) = (x, z);
            return true;
        });
        _townSites[town] = site;
        return site;
    }

    // ---------------------------------------------------------------- road helpers

    private static bool IsStraight(byte links) =>
        links == (Dir8.Bit(Dir8.N) | Dir8.Bit(Dir8.S)) || links == (Dir8.Bit(Dir8.E) | Dir8.Bit(Dir8.W));

    /// <summary>Builds a drive-through stop of <paramref name="kind"/> on a straight road near (cx, cz); its station id or -1.</summary>
    private int RoadStop(StationPieceKind kind, int cx, int cz, int radius, int spacing, Want? want = null)
    {
        var pieceType = _stations.Rules.FindPiece(kind, StationPieceForm.DriveThrough);
        var piece = _stations.Rules.Pieces[pieceType].Id;
        var found = -1;
        var tries = 0;
        Rings(cx, cz, radius, (x, z) =>
        {
            var tile = _map.Index(x, z);
            if (!_state.Roads.HasRoad(tile) || !QuietRoad(x, z, 2) || NearStation(x, z, spacing))
            {
                return false;
            }

            _stations.PreviewCatchment(Me, false, pieceType, x, z, _preview);
            if (!Previewed(want))
            {
                return false;
            }

            if (++tries > 40 || !Build(new BuildStationCommand(Me, piece, x, z)))
            {
                return tries > 40;
            }

            var id = StationAt(x, z);
            if (want is { } check && !Serves(id, check))
            {
                Run(new RemoveStationCommand(Me, x, z));
                return false;
            }

            found = id;
            return true;
        });
        return found;
    }

    /// <summary>
    /// True when (x, z) is a straight road with <paramref name="reach"/> more straight tiles each way along it, none of
    /// them a stop or beside a depot: a queue for a stop there never backs up into a junction (jams in the first
    /// showcase came from stops and depots next to junctions).
    /// </summary>
    private bool QuietRoad(int x, int z, int reach)
    {
        var roads = _state.Roads;
        var links = roads.LinksAt(_map.Index(x, z));
        if (!IsStraight(links))
        {
            return false;
        }

        var (dx, dz) = (links & Dir8.Bit(Dir8.E)) != 0 ? (1, 0) : (0, 1);
        for (var k = -reach; k <= reach; k++)
        {
            var (tx, tz) = (x + (dx * k), z + (dz * k));
            if (!_map.Contains(tx, tz))
            {
                return false;
            }

            var tile = _map.Index(tx, tz);
            if (!roads.HasRoad(tile) || roads.LinksAt(tile) != links || (k != 0 && _stations.HasPiece(tile)))
            {
                return false;
            }

            // A depot entrance beside the run makes a junction of it.
            var (sx, sz) = (dz, dx);
            foreach (var (nx, nz) in (ReadOnlySpan<(int, int)>)[(tx + sx, tz + sz), (tx - sx, tz - sz)])
            {
                if (_map.Contains(nx, nz) && _road.Depots.HasDepot(_map.Index(nx, nz)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>True when a depot on (x, z) would face exactly one road, a quiet straight one (see <see cref="QuietRoad"/>).</summary>
    private bool DepotRoadQuiet(int x, int z)
    {
        (int X, int Z)? road = null;
        for (var d = 0; d < 8; d += 2)
        {
            var (nx, nz) = (x + Dir8.OffsetX(d), z + Dir8.OffsetZ(d));
            if (_map.Contains(nx, nz) && _state.Roads.HasRoad(_map.Index(nx, nz)))
            {
                if (road is not null)
                {
                    return false;
                }

                road = (nx, nz);
            }
        }

        return road is { } r && QuietRoad(r.X, r.Z, 1);
    }

    private bool NearStation(int x, int z, int spacing)
    {
        for (var dz = -spacing; dz <= spacing; dz++)
        {
            for (var dx = -spacing; dx <= spacing; dx++)
            {
                if (_map.Contains(x + dx, z + dz) && _stations.HasPiece(_map.Index(x + dx, z + dz)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Builds a road depot beside a road near (cx, cz); its id or -1.</summary>
    private int RoadDepot(int cx, int cz)
    {
        var depot = -1;
        var tries = 0;
        Rings(cx, cz, 8, (x, z) =>
        {
            if (!IsPlainLand(x, z) || NearStation(x, z, 3) || !DepotRoadQuiet(x, z))
            {
                return false;
            }

            DepotPlanner.PlanDepot(_state, Me, _road.Rules, x, z, _plan);
            if (!_plan.IsValid || ++tries > 12)
            {
                return tries > 12;
            }

            var id = _road.Depots.NextId;
            if (!Run(new BuildDepotCommand(Me, x, z)))
            {
                return false;
            }

            depot = id;
            return true;
        }, from: 1);
        if (depot >= 0)
        {
            Count("road depots");
        }

        return depot;
    }

    /// <summary>True when road links join the two tiles within <paramref name="limit"/> visited tiles.</summary>
    private bool RoadConnected(int a, int b, int limit = 120_000)
    {
        if (a == b)
        {
            return true;
        }

        var roads = _state.Roads;
        var seen = new HashSet<int> { a };
        var queue = new Queue<int>();
        queue.Enqueue(a);
        while (queue.Count > 0 && seen.Count < limit)
        {
            var tile = queue.Dequeue();
            var links = roads.LinksAt(tile);
            for (var d = 0; d < 8; d++)
            {
                if ((links & (1 << d)) == 0 || roads.Follow(tile, d) is not (var next and >= 0) || !seen.Add(next))
                {
                    continue;
                }

                if (next == b)
                {
                    return true;
                }

                queue.Enqueue(next);
            }
        }

        return false;
    }

    /// <summary>
    /// Plans a path from <paramref name="start"/> to <paramref name="end"/> as a chain of segments of about
    /// <paramref name="step"/> tiles (the planners search a bounded area), previewing each one and moving a waypoint
    /// sideways when its segment is refused. Nothing is built: the caller builds the returned commands in order, so a
    /// refused route leaves no loose pieces. Null when no chain was found.
    /// </summary>
    private List<ConstructionCommand>? PlanChain((int X, int Z) start, (int X, int Z) end, int step,
        Func<int, int, int, int, ConstructionCommand> make, Func<int, int, bool> waypointFits)
    {
        int[] offsets = [0, 6, -6, 12, -12, 20, -20, 30, -30, 42, -42];
        var commands = new List<ConstructionCommand>();
        var (sx, sz) = start;
        var (ex, ez) = end;
        var length = Math.Max(Math.Abs(ex - sx), Math.Abs(ez - sz));
        var segments = Math.Max(1, (length + step - 1) / step);
        var horizontal = Math.Abs(ex - sx) >= Math.Abs(ez - sz);
        var (px, pz) = (sx, sz);
        for (var s = 1; s <= segments; s++)
        {
            var tx = sx + ((ex - sx) * s / segments);
            var tz = sz + ((ez - sz) * s / segments);
            var done = false;
            foreach (var offset in s == segments ? [0] : offsets)
            {
                var (ox, oz) = horizontal ? (0, offset) : (offset, 0);
                var (wx, wz) = (Math.Clamp(tx + ox, 1, _map.Width - 2), Math.Clamp(tz + oz, 1, _map.Depth - 2));
                if ((s < segments && !waypointFits(wx, wz)) || (wx == px && wz == pz))
                {
                    continue;
                }

                var command = make(px, pz, wx, wz);
                if (Fits(command))
                {
                    commands.Add(command);
                    (px, pz) = (wx, wz);
                    done = true;
                    break;
                }
            }

            if (!done)
            {
                return null;
            }
        }

        return commands;
    }

    /// <summary>Builds planned commands in order; false (and a count) when the game refuses one after all.</summary>
    private bool BuildAll(List<ConstructionCommand> commands, string what)
    {
        foreach (var command in commands)
        {
            if (!Build(command))
            {
                Count(what + " refused while building: " + _lastReason);
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds a road from (x0, z0) to (x1, z1).</summary>
    private bool RoadRoute(int x0, int z0, int x1, int z1)
    {
        var chain = PlanChain((x0, z0), (x1, z1), 36, (a, b, c, d) => new BuildRoadCommand(Me, _roadType, a, b, c, d),
            (x, z) => !_map.IsWater(_map.Index(x, z)) && !_state.IsIndustry(x, z));
        if (chain is null)
        {
            Count("road plan refused: " + _lastReason);
            return false;
        }

        Count("road segments", chain.Count);
        return BuildAll(chain, "road");
    }

    // ---------------------------------------------------------------- rail helpers

    private readonly record struct RailStation(int Id, int X0, int Z0, int X1, int Z1, int Axis)
    {
        /// <summary>The end tile facing (x, z) and the step out of the station from it.</summary>
        public (int X, int Z, int Dx, int Dz) EndToward(int x, int z) => Axis == 0
            ? (x >= (X0 + X1) / 2 ? (X1, Z0, 1, 0) : (X0, Z0, -1, 0))
            : (z >= (Z0 + Z1) / 2 ? (X0, Z1, 0, 1) : (X0, Z0, 0, -1));
    }

    /// <summary>Finds and builds a one-platform station near (cx, cz), along the axis towards (tx, tz).</summary>
    private RailStation? BuildRailStation(int cx, int cz, int from, int radius, int tx, int tz, Want? want = null)
    {
        var axis = Math.Abs(tx - cx) >= Math.Abs(tz - cz) ? 0 : 1;
        RailStation? result = null;
        var tries = 0;
        var levelled = 0;
        Rings(cx, cz, radius, (x, z) =>
        {
            // The strip and three free tiles beyond each end (for the line and the depot), nearly level.
            var (dx, dz) = axis == 0 ? (1, 0) : (0, 1);
            int low = int.MaxValue, high = int.MinValue;
            for (var i = -3; i < RailStationLength + 3; i++)
            {
                var (sx, sz) = (x + (dx * i), z + (dz * i));
                if (!IsPlainLand(sx, sz))
                {
                    return false;
                }

                var h = _map.HeightAt(sx, sz);
                (low, high) = (Math.Min(low, h), Math.Max(high, h));
            }

            if (high - low > 2)
            {
                return false;
            }

            var (px1, pz1) = axis == 0 ? (x + RailStationLength - 1, z) : (x, z + RailStationLength - 1);
            _stations.PreviewArea(Me, _railPiece, x, z, px1, pz1, _preview);
            if (!Previewed(want) || TownRefuses(x, z) || TownRefuses(px1, pz1))
            {
                return false;
            }

            if (++tries > 60)
            {
                return true;
            }

            if (high != low && (++levelled > 3 || !Level(x - (3 * dx), z - (3 * dz), x + ((RailStationLength + 2) * dx), z + ((RailStationLength + 2) * dz), x, z)))
            {
                return false;
            }

            var command = new BuildRailStationCommand(Me, x, z, axis, 1, RailStationLength);
            if (!Build(command))
            {
                Count("rail station refused: " + _lastReason);
                return false;
            }

            var id = StationAt(x, z);
            if (want is { } check && !Serves(id, check))
            {
                Count("rail station without cargo");
                Run(new RemoveStationCommand(Me, x, z));
                return false;
            }

            var (x1, z1) = axis == 0 ? (x + RailStationLength - 1, z) : (x, z + RailStationLength - 1);
            result = new RailStation(id, x, z, x1, z1, axis);
            return true;
        }, from);
        return result;
    }

    /// <summary>A depot on the far end of the station (away from <paramref name="toward"/>), joined to it; its id or -1.</summary>
    private int RailDepot(RailStation station, (int X, int Z) toward, string railType = "normal")
    {
        var (ex, ez, dx, dz) = station.EndToward(toward.X, toward.Z);
        // The opposite end.
        var (fx, fz) = station.Axis == 0 ? (ex == station.X0 ? station.X1 : station.X0, station.Z0) : (station.X0, ez == station.Z0 ? station.Z1 : station.Z0);
        var (ox, oz) = (-dx, -dz);
        var (spurX, spurZ) = (fx + ox, fz + oz);
        var (depotX, depotZ) = (fx + (2 * ox), fz + (2 * oz));
        var facing = ox > 0 ? Dir8.W : ox < 0 ? Dir8.E : oz > 0 ? Dir8.N : Dir8.S;
        var id = _state.RailDepots.NextId;
        if (Build(new BuildRailCommand(Me, railType, fx, fz, spurX, spurZ)) && Build(new BuildRailDepotCommand(Me, depotX, depotZ, facing)))
        {
            if (railType != "normal")
            {
                // Platforms are laid as plain track: electrify them and the depot with the line.
                Run(new ConvertRailCommand(Me, railType, station.X0, station.Z0, station.X1, station.Z1));
                Run(new ConvertRailCommand(Me, railType, fx, fz, depotX, depotZ));
            }

            Count("rail depots");
            return id;
        }

        return -1;
    }

    /// <summary>True when track joins the two tiles (bridges and tunnels are crossed by stepping over their spans).</summary>
    private bool RailConnected(int a, int b, int limit = 200_000)
    {
        var rails = _state.Rails;
        var seen = new HashSet<int> { a };
        var queue = new Queue<int>();
        queue.Enqueue(a);
        while (queue.Count > 0 && seen.Count < limit)
        {
            var tile = queue.Dequeue();
            if (tile == b)
            {
                return true;
            }

            var links = rails.LinksAt(tile);
            var (x, z) = (tile % _map.Width, tile / _map.Width);
            for (var d = 0; d < 8; d++)
            {
                if ((links & (1 << d)) == 0)
                {
                    continue;
                }

                for (var step = 1; step <= 24; step++)
                {
                    var (nx, nz) = (x + (Dir8.OffsetX(d) * step), z + (Dir8.OffsetZ(d) * step));
                    if (!_map.Contains(nx, nz))
                    {
                        break;
                    }

                    var next = _map.Index(nx, nz);
                    if (rails.HasRail(next))
                    {
                        if (seen.Add(next))
                        {
                            queue.Enqueue(next);
                        }

                        break;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Lays track between the two station ends as straight legs along the map axes (an L, or a Z when both stations lie
    /// along the same axis), joined by curves the planner routes. Each leg is laid in short straight runs; a run the
    /// terrain refuses is levelled first (a cutting or an embankment), and water is crossed with a bridge. When the route
    /// cannot be finished, the track laid for it is removed again. True when the two stations end up joined.
    /// </summary>
    private bool RailRoute(RailStation a, RailStation b, string railType)
    {
        var (ax, az, adx, adz) = a.EndToward(b.X0, b.Z0);
        var (bx, bz, bdx, bdz) = b.EndToward(a.X0, a.Z0);
        var (sx, sz) = (ax + (3 * adx), az + (3 * adz));
        var (ex, ez) = (bx + (3 * bdx), bz + (3 * bdz));
        if (!_map.Contains(sx, sz) || !_map.Contains(ex, ez))
        {
            Count("rail route refused: map edge");
            return false;
        }

        var laid = new List<int>();
        bool Lay(ConstructionCommand command)
        {
            if (!Fits(command))
            {
                return false;
            }

            foreach (var change in _plan.Changes)
            {
                if (!_state.Rails.HasRail(change.Index))
                {
                    laid.Add(change.Index);
                }
            }

            return Run(command);
        }

        bool Fail(string why)
        {
            Count("rail route refused: " + why);
            foreach (var tile in laid.Distinct().Reverse())
            {
                if (_state.Rails.HasRail(tile) && !_stations.HasPiece(tile))
                {
                    Run(new RemoveRailCommand(Me, tile % _map.Width, tile / _map.Width, tile % _map.Width, tile / _map.Width));
                }
            }

            return false;
        }

        if (!Lay(new BuildRailCommand(Me, railType, ax, az, sx, sz)) || !Lay(new BuildRailCommand(Me, railType, bx, bz, ex, ez)))
        {
            return Fail("stub " + _lastReason);
        }

        // Corners of the axis-aligned polyline from S to E.
        var corners = new List<(int X, int Z)> { (sx, sz) };
        if (adx != 0 && bdx != 0)
        {
            var mx = (sx + ex) / 2;
            corners.Add((mx, sz));
            corners.Add((mx, ez));
        }
        else if (adz != 0 && bdz != 0)
        {
            var mz = (sz + ez) / 2;
            corners.Add((sx, mz));
            corners.Add((ex, mz));
        }
        else
        {
            corners.Add(adx != 0 ? (ex, sz) : (sx, ez));
        }

        corners.Add((ex, ez));
        // Drop zero-length legs.
        for (var i = corners.Count - 2; i >= 1; i--)
        {
            if (corners[i] == corners[i - 1] || corners[i] == corners[i + 1])
            {
                corners.RemoveAt(i);
            }
        }

        const int Curve = 5; // Tiles each side of a corner left to the planner's curve.
        var (px, pz) = (sx, sz);
        for (var i = 1; i < corners.Count; i++)
        {
            var (cx, cz) = corners[i];
            var last = i == corners.Count - 1;
            var (dx, dz) = (Math.Sign(cx - corners[i - 1].X), Math.Sign(cz - corners[i - 1].Z));
            var legLength = Math.Abs(cx - corners[i - 1].X) + Math.Abs(cz - corners[i - 1].Z);
            var stopShort = last ? 0 : Math.Min(Curve, legLength / 3);
            var (lx, lz) = (cx - (dx * stopShort), cz - (dz * stopShort));
            if (!Leg(ref px, ref pz, lx, lz, dx, dz, railType, Lay))
            {
                return Fail("leg " + _lastReason);
            }

            if (!last)
            {
                // The curve: from here to a few tiles along the next leg.
                var (nx, nz) = corners[i + 1];
                var (ndx, ndz) = (Math.Sign(nx - cx), Math.Sign(nz - cz));
                var nextLength = Math.Abs(nx - cx) + Math.Abs(nz - cz);
                var into = Math.Min(Curve, nextLength / 3);
                var (qx, qz) = (cx + (ndx * into), cz + (ndz * into));
                if (!Lay(new BuildRailCommand(Me, railType, px, pz, qx, qz)))
                {
                    Level(px, pz, qx, qz, px, pz);
                    if (!Lay(new BuildRailCommand(Me, railType, px, pz, qx, qz)))
                    {
                        return Fail("curve " + _lastReason);
                    }
                }

                (px, pz) = (qx, qz);
            }
        }

        return RailConnected(_map.Index(a.X0, a.Z0), _map.Index(b.X0, b.Z0)) || Fail("not joined");
    }

    /// <summary>True when track cannot simply be laid on the tile: water, a road, a building, an industry or other track.</summary>
    private bool Blocked(int x, int z)
    {
        var tile = _map.Index(x, z);
        return _map.IsWater(tile) || _state.Roads.HasRoad(tile) || _state.Objects.KindAt(tile) is not (TileObjectKind.None or TileObjectKind.Rail)
            || _state.IsIndustry(x, z) || (_state.Rails.HasRail(tile) && _state.Objects.KindAt(tile) != TileObjectKind.None);
    }

    /// <summary>
    /// True when a bridge between the two ends would pass only over water, open land, roads and track: the game lets a
    /// span cross buildings and depots, which looks like the track runs through them.
    /// </summary>
    private bool SpanClear(int x0, int z0, int x1, int z1, int dx, int dz)
    {
        for (var (x, z) = (x0 + dx, z0 + dz); (x, z) != (x1, z1); (x, z) = (x + dx, z + dz))
        {
            var tile = _map.Index(x, z);
            if (_state.Objects.KindAt(tile) is not (TileObjectKind.None or TileObjectKind.Road or TileObjectKind.Rail) || _stations.HasPiece(tile))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Levels the rectangle between two tiles to the height of (hx, hz); true when the game accepted it.</summary>
    private bool Level(int x0, int z0, int x1, int z1, int hx, int hz)
    {
        var ok = Build(new TerraformCommand(Me, TerraformMode.Level, x0, z0, x1, z1, hx, hz));
        if (ok)
        {
            Count("rail earthworks");
        }

        return ok;
    }

    /// <summary>
    /// Lays one straight leg from (px, pz) to (tx, tz) along (dx, dz) in runs of up to 24 tiles: plain track where the
    /// land allows it, otherwise levelled land, and a bridge over water.
    /// </summary>
    private bool Leg(ref int px, ref int pz, int tx, int tz, int dx, int dz, string railType, Func<ConstructionCommand, bool> lay)
    {
        var direction = dx != 0 ? PathDirection.EastWest : PathDirection.NorthSouth;
        var fixedLine = new PathOptions(direction, false);
        for (var guard = 0; guard < 600 && (px, pz) != (tx, tz); guard++)
        {
            var remaining = Math.Abs(tx - px) + Math.Abs(tz - pz);
            var run = Math.Min(24, remaining);
            var (qx, qz) = (px + (dx * run), pz + (dz * run));
            if (!_map.Contains(qx, qz))
            {
                return false;
            }

            // Water ahead within the run: lay up to the shore, then bridge.
            var water = -1;
            for (var k = 1; k <= run; k++)
            {
                if (_map.IsWater(_map.Index(px + (dx * k), pz + (dz * k))))
                {
                    water = k;
                    break;
                }
            }

            if (water > 0)
            {
                if (!Bridge(ref px, ref pz, dx, dz, water, railType, fixedLine, lay))
                {
                    return false;
                }

                continue;
            }

            if (lay(new BuildRailCommand(Me, railType, px, pz, qx, qz, fixedLine)))
            {
                (px, pz) = (qx, qz);
                continue;
            }

            // Shape the land: level the run to the height here (when the relief is modest), then try again.
            var relief = 0;
            for (var k = 1; k <= run; k++)
            {
                relief = Math.Max(relief, Math.Abs(_map.HeightAt(px + (dx * k), pz + (dz * k)) - _map.HeightAt(px, pz)));
            }

            if (relief <= 6 && Level(px + dx, pz + dz, qx, qz, px, pz) && lay(new BuildRailCommand(Me, railType, px, pz, qx, qz, fixedLine)))
            {
                (px, pz) = (qx, qz);
                continue;
            }

            // Something in the way (a street, a building, other track): bridge over it.
            var obstacle = -1;
            for (var k = 1; k <= run; k++)
            {
                if (Blocked(px + (dx * k), pz + (dz * k)))
                {
                    obstacle = k;
                    break;
                }
            }

            if (obstacle < 0 || !Bridge(ref px, ref pz, dx, dz, obstacle, railType, fixedLine, lay))
            {
                return false;
            }
        }

        return (px, pz) == (tx, tz);
    }

    /// <summary>
    /// Crosses the water that starts <paramref name="water"/> tiles ahead with a straight bridge: track to the last land
    /// tile, the bridge, and a landing levelled to the bridge's height when the far shore is higher or lower.
    /// </summary>
    private bool Bridge(ref int px, ref int pz, int dx, int dz, int water, string railType, PathOptions fixedLine, Func<ConstructionCommand, bool> lay)
    {
        var maxSpan = _state.RailRules.BridgeMaxSpan;
        // The bridge starts on the last land tile before the water, at least one tile ahead so track can reach it.
        var lead = Math.Max(1, water - 1);
        var (s0x, s0z) = (px + (dx * lead), pz + (dz * lead));
        if (water - 1 < 1)
        {
            return false;
        }

        var shore = -1;
        for (var k = water; k <= water + maxSpan; k++)
        {
            var (x, z) = (px + (dx * k), pz + (dz * k));
            if (!_map.Contains(x, z))
            {
                return false;
            }

            if (!Blocked(x, z) && IsPlainLand(x, z))
            {
                shore = k;
                break;
            }
        }

        if (shore < 0)
        {
            return false;
        }

        var height = _map.HeightAt(s0x, s0z);
        for (var extra = 0; extra <= 3; extra++)
        {
            var span = shore + extra - lead;
            if (span > maxSpan)
            {
                break;
            }

            var (e0x, e0z) = (px + (dx * (shore + extra)), pz + (dz * (shore + extra)));
            if (!_map.Contains(e0x, e0z) || !IsPlainLand(e0x, e0z))
            {
                continue;
            }

            if (_map.HeightAt(e0x, e0z) != height)
            {
                // Level a short landing on the far shore to the bridge's height.
                var (fx, fz) = (e0x + (dx * 2), e0z + (dz * 2));
                if (!_map.Contains(fx, fz) || !Level(e0x, e0z, fx, fz, s0x, s0z) || _map.HeightAt(e0x, e0z) != height)
                {
                    continue;
                }
            }

            if (!SpanClear(s0x, s0z, e0x, e0z, dx, dz))
            {
                continue;
            }

            var bridge = new BuildRailBridgeCommand(Me, railType, s0x, s0z, e0x, e0z);
            if (!lay(bridge))
            {
                continue;
            }

            if ((px, pz) != (s0x, s0z) && !lay(new BuildRailCommand(Me, railType, px, pz, s0x, s0z, fixedLine)))
            {
                if (!Level(px + dx, pz + dz, s0x - dx, s0z - dz, px, pz) || !lay(new BuildRailCommand(Me, railType, px, pz, s0x, s0z, fixedLine)))
                {
                    return false;
                }
            }

            Count("rail bridges");
            (px, pz) = (e0x, e0z);
            return true;
        }

        return false;
    }

    // ---------------------------------------------------------------- industries

    private sealed class IndustryFleetView(GameSimulation simulation)
    {
        public int Count => simulation.Industries.Count;

        public IndustryKindDefinition Kind(int slot) => simulation.Content.IndustryKind(simulation.Industries.KindIndexAt(slot));

        public (int X0, int Z0, int X1, int Z1) Bounds(int slot)
        {
            simulation.Industries.FootprintBounds(slot, out var x0, out var z0, out var x1, out var z1);
            return (x0, z0, x1 - 1, z1 - 1);
        }

        public (int X, int Z) Centre(int slot)
        {
            var (x0, z0, x1, z1) = Bounds(slot);
            return ((x0 + x1) / 2, (z0 + z1) / 2);
        }
    }

    /// <summary>A producer's cargo and the nearest place that takes it (an industry slot, or a town as -1 - town).</summary>
    private readonly record struct FreightRoute(int Source, int Cargo, int Target, int Distance)
    {
        public bool ToTown => Target < 0;

        public int Town => -1 - Target;
    }

    private (int X, int Z) TargetCentre(FreightRoute route) =>
        route.ToTown ? Site(route.Town) is var s ? (s.X, s.Z) : default : _industries.Centre(route.Target);

    /// <summary>
    /// For every cargo every industry produces, the <paramref name="perSource"/> nearest places within
    /// <paramref name="maxDistance"/> tiles that take it (industries, and towns for cargo towns accept), nearest first.
    /// </summary>
    private List<FreightRoute> FreightRoutes(int maxDistance, int perSource)
    {
        var routes = new List<FreightRoute>();
        var candidates = new List<(int Target, int Distance)>();
        for (var slot = 0; slot < _industries.Count; slot++)
        {
            var kind = _industries.Kind(slot);
            var (x, z) = _industries.Centre(slot);
            // Raw production and the outputs of the industry's recipes (processed goods).
            foreach (var cargoId in kind.Production.Select(p => p.CargoId).Concat(kind.Recipes.Select(r => r.OutputCargoId)).Distinct())
            {
                var production = (CargoId: cargoId, 0);
                var cargo = _content.CargoIndex(cargoId);
                if (cargo < 0)
                {
                    continue;
                }

                candidates.Clear();
                for (var other = 0; other < _industries.Count; other++)
                {
                    if (other != slot && _industries.Kind(other).AcceptsCargo(production.CargoId))
                    {
                        var (ox, oz) = _industries.Centre(other);
                        var d = Distance(x, z, ox, oz);
                        if (d >= 24 && d <= maxDistance)
                        {
                            candidates.Add((other, d));
                        }
                    }
                }

                if (_content.Cargo(cargo).TownAcceptance != TownAcceptance.None)
                {
                    for (var town = 0; town < _towns.Count; town++)
                    {
                        var (tx, tz) = _towns.CentreOf(town);
                        var d = Distance(x, z, tx, tz);
                        if (d >= 24 && d <= maxDistance && _towns.PopulationOf(town) > 400)
                        {
                            candidates.Add((-1 - town, d));
                        }
                    }
                }

                foreach (var (target, distance) in candidates.OrderBy(c => c.Distance).ThenBy(c => c.Target).Take(perSource))
                {
                    routes.Add(new FreightRoute(slot, cargo, target, distance));
                }
            }
        }

        return routes;
    }

    /// <summary>A cargo a new station must pick up (<see cref="Supply"/>) or accept.</summary>
    /// <remarks>
    /// A processed good is only picked up once its industry produces, so for it the station need only cover the
    /// industry (<see cref="IndustryId"/>): the catchment preview cannot show it yet.
    /// </remarks>
    private readonly record struct Want(int Cargo, bool Supply, int IndustryId = -1);

    /// <summary>What a pickup station beside <paramref name="slot"/> must offer for <paramref name="cargo"/>.</summary>
    private Want Pickup(int slot, int cargo) => _industries.Kind(slot).Production.Any(p => p.CargoId == _content.Cargo(cargo).Id)
        ? new Want(cargo, true)
        : new Want(cargo, true, _sim.Industries.IdAt(slot));

    /// <summary>Industry slots a built route delivers to: their processed goods can be carried on.</summary>
    private readonly HashSet<int> _fed = [];

    /// <summary>True when the route's source makes its cargo now, or will once fed by one of the routes built.</summary>
    private bool SourceReady(FreightRoute route) =>
        _industries.Kind(route.Source).Production.Any(p => p.CargoId == _content.Cargo(route.Cargo).Id) || _fed.Contains(route.Source);

    private void Delivered(FreightRoute route)
    {
        _usedIndustryCargo.Add((route.Source << 6) | route.Cargo);
        if (!route.ToTown)
        {
            _fed.Add(route.Target);
        }
    }

    private readonly CatchmentPreview _preview = new();

    private bool Serves(int station, Want want) => want.IndustryId >= 0
        ? _stations.CoveredIndustries(station).Contains(want.IndustryId)
        : want.Supply ? Supplies(station, want.Cargo) : Takes(station, want.Cargo);

    /// <summary>True when the last catchment preview shows the wanted cargo.</summary>
    private bool Previewed(Want? want) =>
        want is not { } w || w.IndustryId >= 0 || ((w.Supply ? _preview.Receives : _preview.Accepts) & (1UL << w.Cargo)) != 0;

    private bool Supplies(int station, int cargo) => station >= 0 && (_stations.SuppliesMask(station) & (1UL << cargo)) != 0;

    private bool Takes(int station, int cargo) => station >= 0 && (_stations.AcceptsMask(station) & (1UL << cargo)) != 0;

    // ================================================================ phases

    private void BuildAirports()
    {
        var order = TownsByPopulation();
        var count = Math.Min(order.Count, Math.Max(4, order.Count / 6));
        var airports = new List<(int Station, int X, int Z, bool Large)>();
        for (var i = 0; i < count; i++)
        {
            var town = order[i];
            var large = i < Math.Max(2, count / 3);
            var kind = large ? TerminalKind.LargeAirport : TerminalKind.SmallAirport;
            var type = _state.Terminals.Rules.Facility(kind);
            var (cx, cz) = _towns.CentreOf(town);
            var radius = _towns.RadiusOf(town);
            var tries = 0;
            Rings(cx, cz, radius + 30, (x, z) =>
            {
                var height = _map.HeightAt(x, z);
                for (var dz = -1; dz <= type.Depth; dz++)
                {
                    for (var dx = -1; dx <= type.Width; dx++)
                    {
                        if (!IsPlainLand(x + dx, z + dz) || _map.HeightAt(x + dx, z + dz) != height)
                        {
                            return false;
                        }
                    }
                }

                if (++tries > 20)
                {
                    return true;
                }

                if (!Build(new BuildTerminalCommand(Me, kind, x, z, x, z)))
                {
                    return false;
                }

                airports.Add((StationAt(x, z), x, z, large));
                Count(large ? "large airports" : "small airports");
                return true;
            }, from: Math.Max(4, radius / 2));
        }

        // Every airport flies to the two nearest airports at least 250 tiles away, and large ones also to the farthest large one.
        var pairs = new HashSet<long>();
        foreach (var a in airports)
        {
            var targets = airports.Where(b => b.Station != a.Station && Distance(a.X, a.Z, b.X, b.Z) >= 250)
                .OrderBy(b => Distance(a.X, a.Z, b.X, b.Z)).ThenBy(b => b.Station).Take(2).ToList();
            if (a.Large && airports.Where(b => b.Large && b.Station != a.Station).OrderByDescending(b => Distance(a.X, a.Z, b.X, b.Z)).FirstOrDefault() is { Station: > 0 } far)
            {
                targets.Add(far);
            }

            foreach (var b in targets)
            {
                if (!pairs.Add(Pair(a.Station, b.Station)))
                {
                    continue;
                }

                var both = a.Large && b.Large;
                if (Craft(true, _passengers, both) is { } model)
                {
                    CraftLine(a.Station, b.Station, model, _passengers, both ? 3 : 2, "air routes");
                }

                if (Craft(true, _mail, false) is { } mail && pairs.Count % 3 == 0)
                {
                    CraftLine(a.Station, b.Station, mail, _mail, 1, "air mail routes");
                }
            }
        }
    }

    private void BuildPassengerRail()
    {
        var order = TownsByPopulation();
        var pairs = new HashSet<long>();
        var stationsOf = new Dictionary<int, int>();
        var lines = 0;
        var maxLines = Math.Max(20, order.Count * 2 / 3);
        foreach (var town in order)
        {
            if (lines >= maxLines)
            {
                break;
            }

            foreach (var other in Neighbours(town, 70, 380).Take(2))
            {
                if (lines >= maxLines || !pairs.Add(Pair(town, other)) || stationsOf.GetValueOrDefault(town) >= 3 || stationsOf.GetValueOrDefault(other) >= 3)
                {
                    continue;
                }

                var (ax, az) = _towns.CentreOf(town);
                var (bx, bz) = _towns.CentreOf(other);
                var a = EdgeStation(town, bx, bz);
                if (a is not { } sa)
                {
                    Count("passenger stations not found");
                    continue;
                }

                var b = EdgeStation(other, ax, az);
                if (b is not { } sb)
                {
                    Count("passenger stations not found");
                    RemoveRailStation(sa);
                    continue;
                }

                var electric = lines % 3 == 1 && _trains.Rules.Models.Any(m => m.Power == RailPower.Electric && m.AvailableIn(_year));
                var railType = electric ? "electrified" : "normal";
                if (!RailRoute(sa, sb, railType))
                {
                    Count("passenger rail routes refused");
                    RemoveRailStation(sa);
                    RemoveRailStation(sb);
                    continue;
                }

                var depot = RailDepot(sa, (sb.X0, sb.Z0), railType);
                if (electric)
                {
                    Run(new ConvertRailCommand(Me, railType, sb.X0, sb.Z0, sb.X1, sb.Z1));
                }

                if (depot < 0)
                {
                    continue;
                }

                stationsOf[town] = stationsOf.GetValueOrDefault(town) + 1;
                stationsOf[other] = stationsOf.GetValueOrDefault(other) + 1;
                if (TrainLine(depot, _passengers, [sa.Id, sb.Id], 4, electric, electric ? "electric passenger lines" : "passenger lines") > 0)
                {
                    lines++;
                }
            }
        }
    }

    /// <summary>A passenger station on the edge of the town facing (tx, tz), so its line leaves without crossing streets.</summary>
    private RailStation? EdgeStation(int town, int tx, int tz)
    {
        var (cx, cz) = _towns.CentreOf(town);
        var length = Math.Max(1.0, Math.Sqrt(((double)(tx - cx) * (tx - cx)) + ((double)(tz - cz) * (tz - cz))));
        var reach = Math.Max(3, _towns.RadiusOf(town) * 3 / 4);
        var (ex, ez) = (cx + (int)Math.Round((tx - cx) * reach / length), cz + (int)Math.Round((tz - cz) * reach / length));
        return BuildRailStation(ex, ez, 0, 16, tx, tz, new Want(_passengers, false));
    }

    private int _railPiece => _stations.Rules.FindPiece(StationPieceKind.Rail, StationPieceForm.Platform);

    private bool TownRefuses(int x, int z)
    {
        var town = _towns.TownZoneAt(x, z);
        return town >= 0 && !_towns.MayBuildStation(town, Me);
    }

    private void RemoveRailStation(RailStation station)
    {
        for (var i = 0; i < RailStationLength; i++)
        {
            var (x, z) = station.Axis == 0 ? (station.X0 + i, station.Z0) : (station.X0, station.Z0 + i);
            Run(new RemoveStationCommand(Me, x, z));
            Run(new RemoveRailCommand(Me, x, z, x, z));
        }
    }

    private void BuildFreightRail()
    {
        var routes = FreightRoutes(320, 2).Where(r => r.Distance >= 60 && !r.ToTown && _content.Cargo(r.Cargo).Id != "fish")
            .OrderByDescending(r => r.Distance).ThenBy(r => r.Source).ToList();
        var lines = 0;
        var maxLines = Math.Max(20, _industries.Count / 5);
        // Twice: the second pass carries on the processed goods of the industries the first pass feeds.
        foreach (var route in routes.Concat(routes))
        {
            if (lines >= maxLines)
            {
                break;
            }

            if (_usedIndustryCargo.Contains((route.Source << 6) | route.Cargo) || !SourceReady(route))
            {
                continue;
            }

            var (sx, sz) = _industries.Centre(route.Source);
            var (tx, tz) = _industries.Centre(route.Target);
            // Each line has its own stations, so no two trains share track.
            if (BuildRailStation(sx, sz, 2, 9, tx, tz, Pickup(route.Source, route.Cargo)) is not { } a)
            {
                continue;
            }

            if (BuildRailStation(tx, tz, 2, 9, sx, sz, new Want(route.Cargo, false)) is not { } b)
            {
                RemoveRailStation(a);
                continue;
            }

            if (!RailRoute(a, b, "normal"))
            {
                Count("freight rail routes refused");
                RemoveRailStation(a);
                RemoveRailStation(b);
                continue;
            }

            var depot = RailDepot(a, (b.X0, b.Z0));

            if (depot >= 0 && TrainLine(depot, route.Cargo, [a.Id, b.Id], 5, false, "freight lines") > 0)
            {
                Delivered(route);
                lines++;
            }
        }
    }

    private void BuildIntercityRoads()
    {
        foreach (var town in TownsByPopulation())
        {
            foreach (var other in Neighbours(town, 20, 220).Take(2))
            {
                if (!_roadPairs.Add(Pair(town, other)))
                {
                    continue;
                }

                var a = Site(town);
                var b = Site(other);
                if (!RoadRoute(a.X, a.Z, b.X, b.Z))
                {
                    _roadPairs.Remove(Pair(town, other));
                    Count("intercity roads refused");
                    continue;
                }

                Count("intercity roads");
            }
        }
    }

    private void BuildTownBuses()
    {
        var bus = StationPieceKind.Bus;
        foreach (var town in TownsByPopulation())
        {
            var site = Site(town);
            var population = _towns.PopulationOf(town);
            var wanted = Math.Clamp(population / 500, 2, 8);
            var radius = Math.Max(4, _towns.RadiusOf(town));
            var points = new List<(int X, int Z)> { (site.X, site.Z) };
            for (var i = 0; i < 8 && points.Count < wanted; i++)
            {
                var angle = i * Math.PI / 4;
                points.Add((site.X + (int)Math.Round(Math.Cos(angle) * radius * 0.6), site.Z + (int)Math.Round(Math.Sin(angle) * radius * 0.6)));
            }

            foreach (var (x, z) in points)
            {
                var id = RoadStop(bus, x, z, 8, 4, new Want(_passengers, false));
                if (id >= 0)
                {
                    var (bx0, bz0, _, _) = _stations.BoundsAt(_stations.SlotOf(id));
                    site.Stops.Add((id, bx0, bz0));
                    Count("bus stops");
                }
            }

            if (site.Stops.Count == 0)
            {
                continue;
            }

            site.Depot = RoadDepot(site.Stops[0].X, site.Stops[0].Z);
            if (site.Depot < 0 || RoadModel(bus, _passengers) is null)
            {
                continue;
            }

            var depotTile = _road.Depots.TileAt(_road.Depots.SlotOf(site.Depot));
            var connected = site.Stops.Where(s => RoadConnected(depotTile, _map.Index(s.X, s.Z), 40_000) || RoadConnected(_map.Index(site.Stops[0].X, site.Stops[0].Z), _map.Index(s.X, s.Z), 40_000)).ToList();
            for (var i = 0; i + 1 < connected.Count; i += 2)
            {
                RoadLine(site.Depot, RoadModel(bus, _passengers)!, _passengers, [connected[i].Station, connected[i + 1].Station], 2, "town bus lines");
            }

            if (connected.Count >= 3)
            {
                RoadLine(site.Depot, RoadModel(bus, _passengers)!, _passengers, connected.Select(s => s.Station).ToList(), 3, "town bus loops");
            }
        }
    }

    private void BuildCoaches()
    {
        foreach (var pair in _roadPairs.OrderBy(p => p))
        {
            var a = Site((int)(pair >> 32));
            var b = Site((int)(pair & 0xFFFFFFFF));
            if (a.Stops.Count == 0 || b.Stops.Count == 0 || a.Depot < 0)
            {
                continue;
            }

            var (sa, sb) = (a.Stops[0], b.Stops[0]);
            if (!RoadConnected(_map.Index(sa.X, sa.Z), _map.Index(sb.X, sb.Z)))
            {
                Count("coach lines without a road");
                continue;
            }

            if (RoadModel(StationPieceKind.Bus, _passengers) is { } coach)
            {
                RoadLine(a.Depot, coach, _passengers, [sa.Station, sb.Station], 2, "coach lines");
            }

            if (RoadModel(StationPieceKind.Truck, _mail) is { } van)
            {
                // Mail vans need truck stops: one beside each town's first bus stop.
                var ma = RoadStop(StationPieceKind.Truck, sa.X, sa.Z, 10, 4, new Want(_mail, false));
                var mb = RoadStop(StationPieceKind.Truck, sb.X, sb.Z, 10, 4, new Want(_mail, false));
                if (ma >= 0 && mb >= 0)
                {
                    RoadLine(a.Depot, van, _mail, [ma, mb], 1, "mail van lines");
                }
            }
        }
    }

    private void BuildRoadFreight()
    {
        var routes = FreightRoutes(220, 3).Where(r => _content.Cargo(r.Cargo).Id != "fish")
            .OrderBy(r => r.Distance).ThenBy(r => r.Source).ToList();
        // Twice: the second pass carries on the processed goods of the industries the first pass feeds.
        foreach (var route in routes.Concat(routes))
        {
            if (_usedIndustryCargo.Contains((route.Source << 6) | route.Cargo) || !SourceReady(route))
            {
                continue;
            }

            if (RoadModel(StationPieceKind.Truck, route.Cargo) is not { } truck)
            {
                Count("truck routes without a model: " + _content.Cargo(route.Cargo).Id);
                continue;
            }

            Count("truck route attempts");

            var (x0, z0, x1, z1) = _industries.Bounds(route.Source);
            var (tx, tz) = TargetCentre(route);
            // Leave the source from the footprint side facing the target.
            var (sx, sz) = (Math.Clamp(tx, x0 - 2, x1 + 2), Math.Clamp(tz, z0 - 2, z1 + 2));
            if (sx >= x0 && sx <= x1 && sz >= z0 && sz <= z1)
            {
                sz = z1 + 2;
            }

            int ex, ez;
            if (route.ToTown)
            {
                (ex, ez) = (tx, tz);
            }
            else
            {
                var (u0, w0, u1, w1) = _industries.Bounds(route.Target);
                (ex, ez) = (Math.Clamp(sx, u0 - 2, u1 + 2), Math.Clamp(sz, w0 - 2, w1 + 2));
                if (ex >= u0 && ex <= u1 && ez >= w0 && ez <= w1)
                {
                    ez = w1 + 2;
                }
            }

            if (!RoadRoute(sx, sz, ex, ez))
            {
                Count("truck roads refused");
                continue;
            }

            var a = RoadStop(StationPieceKind.Truck, sx, sz, 5, 1, Pickup(route.Source, route.Cargo));
            var b = RoadStop(StationPieceKind.Truck, ex, ez, route.ToTown ? 10 : 5, 1, new Want(route.Cargo, false));
            if (a < 0 || b < 0)
            {
                Count(a < 0 ? "truck routes without a pickup stop" : route.ToTown ? "truck routes without a town drop stop" : "truck routes without a drop stop");
                continue;
            }

            var (ax0, az0, _, _) = _stations.BoundsAt(_stations.SlotOf(a));
            var (bx0, bz0, _, _) = _stations.BoundsAt(_stations.SlotOf(b));
            if (!RoadConnected(_map.Index(ax0, az0), _map.Index(bx0, bz0)))
            {
                Count("truck routes not joined");
                continue;
            }

            var depot = RoadDepot(ax0, az0);
            if (depot >= 0)
            {
                if (RoadLine(depot, truck, route.Cargo, [a, b], route.Distance > 60 ? 4 : 3, "truck lines") > 0)
                {
                    Delivered(route);
                }
            }
        }
    }

    private void BuildShips()
    {
        // Water bodies: flood-fill labels of navigable water.
        var label = new int[_map.Width * _map.Depth];
        Array.Fill(label, -1);
        var next = 0;
        var queue = new Queue<int>();
        for (var start = 0; start < label.Length; start++)
        {
            if (label[start] >= 0 || !_map.IsWater(start))
            {
                continue;
            }

            label[start] = next;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var tile = queue.Dequeue();
                var (x, z) = (tile % _map.Width, tile / _map.Width);
                foreach (var (nx, nz) in (ReadOnlySpan<(int, int)>)[(x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1)])
                {
                    if (_map.Contains(nx, nz) && _map.Index(nx, nz) is var n && label[n] < 0 && _map.IsWater(n))
                    {
                        label[n] = next;
                        queue.Enqueue(n);
                    }
                }
            }

            next++;
        }

        // A dock near (cx, cz): its station and its water body, or (-1, -1).
        (int Station, int Body, int X, int Z) Dock(int cx, int cz, int radius, Want? want)
        {
            (int, int, int, int) found = (-1, -1, 0, 0);
            var tries = 0;
            Rings(cx, cz, radius, (x, z) =>
            {
                if (!IsPlainLand(x, z))
                {
                    return false;
                }

                var body = -1;
                for (var d = 0; d < 8 && body < 0; d += 2)
                {
                    var (nx, nz) = (x + Dir8.OffsetX(d), z + Dir8.OffsetZ(d));
                    if (_map.Contains(nx, nz) && _map.IsWater(_map.Index(nx, nz)))
                    {
                        body = label[_map.Index(nx, nz)];
                    }
                }

                if (body < 0 || ++tries > 12)
                {
                    return tries > 12;
                }

                _stations.PreviewTerminal(_stations.Rules.FindPiece(StationPieceKind.Dock, StationPieceForm.Terminal), x, z, x, z, _preview);
                if (!Previewed(want) || NearStation(x, z, 1) || !Build(new BuildTerminalCommand(Me, TerminalKind.Dock, x, z, x, z)))
                {
                    return false;
                }

                var id = StationAt(x, z);
                if (want is { } check && !Serves(id, check))
                {
                    Run(new RemoveTerminalCommand(Me, x, z));
                    return false;
                }

                found = (id, body, x, z);
                Count("docks");
                return true;
            });
            return found;
        }

        // Ferries between coastal towns of one water body.
        var docks = new List<(int Station, int Body, int X, int Z)>();
        foreach (var town in TownsByPopulation())
        {
            var (cx, cz) = _towns.CentreOf(town);
            var dock = Dock(cx, cz, _towns.RadiusOf(town) + 6, new Want(_passengers, false));
            if (dock.Station >= 0)
            {
                docks.Add(dock);
            }
        }

        var pairs = new HashSet<long>();
        foreach (var a in docks)
        {
            foreach (var b in docks.Where(b => b.Station != a.Station && b.Body == a.Body && Distance(a.X, a.Z, b.X, b.Z) is >= 40 and <= 450)
                         .OrderBy(b => Distance(a.X, a.Z, b.X, b.Z)).Take(2))
            {
                if (pairs.Add(Pair(a.Station, b.Station)) && Craft(false, _passengers, false) is { } ferry)
                {
                    CraftLine(a.Station, b.Station, ferry, _passengers, 2, "ferry routes");
                }
            }
        }

        // Freighters and fishing boats between docks beside producers and acceptors of one water body. A dock is
        // built beside a producer only once a place that takes its cargo is known to lie on the same water.
        HashSet<int> Bodies(int cx, int cz, int radius)
        {
            var bodies = new HashSet<int>();
            for (var z = cz - radius; z <= cz + radius; z++)
            {
                for (var x = cx - radius; x <= cx + radius; x++)
                {
                    if (_map.Contains(x, z) && label[_map.Index(x, z)] is var body and >= 0)
                    {
                        bodies.Add(body);
                    }
                }
            }

            return bodies;
        }

        var sourceDocks = new Dictionary<long, (int Station, int Body, int X, int Z)>();
        var targetDocks = new Dictionary<long, (int Station, int Body, int X, int Z)>();
        foreach (var route in FreightRoutes(600, 6).OrderBy(r => r.Distance).ThenBy(r => r.Source))
        {
            if (_usedIndustryCargo.Contains((route.Source << 6) | route.Cargo) || !SourceReady(route) || Craft(false, route.Cargo, false) is not { } ship)
            {
                continue;
            }

            var cargoId = _content.Cargo(route.Cargo).Id;
            var fish = cargoId == "fish";
            var (sx, sz) = _industries.Centre(route.Source);
            var (tx, tz) = TargetCentre(route);
            var sourceRadius = fish ? 6 : 8;
            var targetRadius = route.ToTown ? _towns.RadiusOf(route.Town) + 6 : 8;
            var shared = Bodies(sx, sz, sourceRadius + 1);
            shared.IntersectWith(Bodies(tx, tz, targetRadius + 1));
            if (shared.Count == 0)
            {
                continue;
            }

            var sourceKey = ((long)route.Source << 8) | (uint)route.Cargo;
            if (!sourceDocks.TryGetValue(sourceKey, out var source))
            {
                source = Dock(sx, sz, sourceRadius, Pickup(route.Source, route.Cargo));
                sourceDocks[sourceKey] = source;
            }

            if (source.Station < 0)
            {
                continue;
            }

            var targetKey = ((long)route.Target << 8) | (uint)route.Cargo;
            if (!targetDocks.TryGetValue(targetKey, out var target) || target.Body != source.Body)
            {
                target = Dock(tx, tz, targetRadius, new Want(route.Cargo, false));
                if (target.Station >= 0)
                {
                    targetDocks[targetKey] = target;
                }
            }

            if (target.Station < 0 || target.Body != source.Body)
            {
                continue;
            }

            if (CraftLine(source.Station, target.Station, ship, route.Cargo, fish ? 2 : 3, fish ? "fishing routes" : "freighter routes") > 0)
            {
                Delivered(route);
            }
        }
    }
}
