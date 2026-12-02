using Talt.Core.Construction;
using Talt.Core.Content;
using Talt.Core.Demand;
using Talt.Core.Determinism;
using Talt.Core.Finance;
using Talt.Core.Maps;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Intermodal;

/// <summary>The ship and aircraft fleet. Stable ID order determines service and request processing on every platform.</summary>
public sealed partial class IntermodalSystem : IStateHashable, ILinkSource
{
    private readonly GameSimulation _game;
    private readonly List<IntermodalVehicle> _vehicles = [];
    private readonly Dictionary<int, IntermodalVehicle> _byId = [];
    private readonly SortedList<int, AirportOperations> _airports = [];
    private readonly List<int> _linkRoute = [];
    private readonly Dictionary<(int Line, int Cargo), (int Speed, int Capacity)> _lineSupply = [];
    private IntermodalMotion[] _motion = new IntermodalMotion[16];
    private int _nextId = 1;

    public IntermodalSystem(GameSimulation simulation) =>
        _game = simulation ?? throw new ArgumentNullException(nameof(simulation));

    private TerminalRegistry Terminals => _game.Construction!.Terminals;
    private MapData Map => _game.Construction!.Map;
    private DestinationListRegistry Lists => _game.RoadVehicles!.Lists;
    private IntermodalRules Rules => Terminals.Rules;
    public int Count => _vehicles.Count;
    public int Version { get; private set; }
    public bool EverUsed => _nextId > 1;
    public int LinkVersion => EverUsed ? unchecked(Version + Lists.Version + Terminals.Water.Version) : 0;
    public IntermodalVehicle At(int slot) => _vehicles[slot];
    public IntermodalVehicle? Find(int id) => _byId.GetValueOrDefault(id);
    public AirportTraffic AirportTraffic(int stationId) => _airports.TryGetValue(stationId, out var airport) ? airport.Traffic : default;
    internal ref IntermodalMotion MotionAt(int slot) => ref _motion[slot];

    /// <summary>Demolition must preserve vehicles, cargo and active runway reservations.</summary>
    public bool CanRemoveTerminal(int stationId)
    {
        foreach (var v in _vehicles)
        {
            if (v.StationId == stationId || v.TargetStationId == stationId)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A terminal is demolished: it leaves every ship's and aircraft's list (spec FR-006).</summary>
    internal void OnTerminalRemoved(int stationId)
    {
        _airports.Remove(stationId);
        Span<Destination> rows = stackalloc Destination[DestinationListRegistry.MaxDestinations];
        foreach (var v in _vehicles)
        {
            var current = Lists.RowsOf(v.ListId);
            var kept = 0;
            foreach (var row in current)
            {
                if (row.StationId != stationId) rows[kept++] = row;
            }

            if (kept != current.Length) ReplaceList(v, rows[..DestinationSequence.Normalize(rows, kept)]);
        }
    }

    /// <summary>The service mode of a vehicle's lists.</summary>
    internal ServiceMode ModeOf(IntermodalVehicle v) => Rules.Models[v.Model].IsAircraft ? ServiceMode.Aircraft : ServiceMode.Ship;

    internal bool BlocksWaterTile(int tile)
    {
        foreach (var v in _vehicles)
        {
            if (Rules.Models[v.Model].IsAircraft) continue;
            ref var m = ref v.Motion;
            if (m.Tile == tile || ((m.SegmentProgress > 0 || m.Phase == IntermodalPhase.WaitingForLock)
                && m.RoutePos + 1 < v.Route.Count && v.Route[m.RoutePos + 1] == tile)) return true;
        }

        return false;
    }

    internal string? CheckPurchase(int companyId, int station, string modelId, string cargoId, out int model, out int cargo, out long price)
    {
        model = Rules.FindModel(modelId);
        cargo = -1;
        price = 0;
        var company = _game.Construction!.FindCompany(companyId);
        if (company is null) return ConstructionReasons.CompanyNotFound;
        if (!Terminals.TryGetStation(station, out var facility)) return ConstructionReasons.NoStation;
        if (facility.Owner != companyId) return ConstructionReasons.OwnedByOther;
        if (model < 0) return ConstructionReasons.UnknownModel;
        var definition = Rules.Models[model];
        if (!definition.Available(_game.Date.Year)) return ConstructionReasons.ModelNotAvailable;
        if (Incompatibility(definition, facility) is { } reason) return reason;
        cargoId = string.IsNullOrEmpty(cargoId) ? definition.CargoIds[0] : cargoId;
        if (Array.IndexOf(definition.CargoIds, cargoId) < 0) return ConstructionReasons.CargoNotAllowed;
        cargo = _game.Content.CargoIndex(cargoId);
        if (cargo < 0) return ConstructionReasons.CargoNotAllowed;
        if (_vehicles.Count >= 100_000 || _nextId == int.MaxValue) return ConstructionReasons.TooManyVehicles;
        price = _game.Finance!.Inflate(definition.Price);
        return !company.HasInfiniteMoney && company.Balance < price ? ConstructionReasons.NotEnoughMoney : null;
    }

    internal void Buy(int companyId, int station, int model, int cargo, long price)
    {
        if (!EverUsed) _game.Router!.AddSource(this);
        Terminals.TryGetStation(station, out var facility);
        var v = Add(_nextId++, companyId, model, cargo, price);
        v.Motion = new IntermodalMotion
        {
            Station = station, Target = -1, List = -1, Gate = -1, Runway = -1, StopIndex = -1,
            Tile = facility.AccessTile, RouteVersion = -1, PurchaseDay = _game.Date.DayNumber,
        };
        Place(v, facility.AccessTile);
        _game.Construction!.FindCompany(companyId)!.Book(LedgerCategory.VehiclePurchase, -price);
        v.RunningHandle = _game.Finance!.RunningCosts.Register(companyId, Rules.Models[model].AnnualCost, price);
        if (facility.Runways > 0) EnsureAirport(facility);
        Version++;
    }

    private IntermodalVehicle Add(int id, int owner, int model, int cargo, long price)
    {
        if (_vehicles.Count == _motion.Length) Array.Resize(ref _motion, _motion.Length * 2);
        var vehicle = new IntermodalVehicle(this, _vehicles.Count, id, owner, model, cargo, price);
        _vehicles.Add(vehicle);
        _byId.Add(id, vehicle);
        return vehicle;
    }

    internal string? CheckSale(int company, int vehicleId)
    {
        var reason = CheckEditable(company, vehicleId);
        if (reason is not null) return reason;
        var vehicle = _byId[vehicleId];
        if (vehicle.Phase == IntermodalPhase.NoRoute && !AtCurrentTerminal(vehicle)) return ConstructionReasons.NotInDepot;
        return vehicle.Hold.Total != 0 ? ConstructionReasons.HoldNotEmpty : null;
    }

    /// <summary>Why <paramref name="station"/> cannot be a destination of vehicle <paramref name="v"/>, or null (feature 021, 023).</summary>
    internal string? DestinationProblem(IntermodalVehicle v, int station)
    {
        if (!Terminals.TryGetStation(station, out var facility) || facility.Owner != v.Owner) return ConstructionReasons.StopIncompatible;
        var problem = Incompatibility(Rules.Models[v.Model], facility);
        return problem == ConstructionReasons.WrongKind ? ConstructionReasons.StopIncompatible : problem;
    }

    /// <summary>Gives the vehicle a new destination list (normalized rows) and retargets it (research R5).</summary>
    internal void ReplaceList(IntermodalVehicle v, ReadOnlySpan<Destination> rows)
    {
        ref var m = ref v.Motion;
        m.List = Lists.Replace(m.List, v.Owner, ModeOf(v), rows, m.StopIndex, out var index);
        m.StopIndex = index;
        foreach (var row in rows)
        {
            if (Terminals.TryGetStation(row.StationId, out var f) && f.Runways > 0) EnsureAirport(f);
        }

        // In service the visit re-finds its row (Service); at sea or in the air the vehicle reaches its target first;
        // a stranded ship re-plans when the list version changes (Tick).
        Version++;
    }

    /// <summary>A copy of another vehicle: shares its list from the start (research R4).</summary>
    internal void ShareList(IntermodalVehicle v, int listId)
    {
        Lists.Retain(listId);
        Lists.Release(v.ListId);
        v.Motion.List = listId;
        v.Motion.StopIndex = -1;
        Version++;
    }

    private string? CheckEditable(int company, int id)
    {
        var vehicle = Find(id);
        if (vehicle is null) return ConstructionReasons.NoVehicle;
        if (vehicle.Owner != company) return ConstructionReasons.OwnedByOther;
        return vehicle.Phase is IntermodalPhase.Parked or IntermodalPhase.Servicing or IntermodalPhase.WaitingForDeparture
            or IntermodalPhase.NoRoute ? null : ConstructionReasons.VehicleInTheWay;
    }

    private bool ValidStops(IntermodalVehicle v, int line) => StopProblem(v, line) is null;

    private string? StopProblem(IntermodalVehicle v, int line)
    {
        var count = Lists.StopCount(line);
        if (count < 2) return ConstructionReasons.IntermodalNeedsStops;
        var model = Rules.Models[v.Model];
        for (var i = 0; i < count; i++)
        {
            if (!Terminals.TryGetStation(Lists.StopAt(line, i).StationId, out var f) || f.Owner != v.Owner)
                return ConstructionReasons.WrongKind;
            if (Incompatibility(model, f) is { } problem) return problem;
        }

        return null;
    }

    private static string? Incompatibility(IntermodalModel model, TerminalFacility facility)
    {
        if (model.IsAircraft != (facility.Runways > 0)) return ConstructionReasons.WrongKind;
        return model.RequiresLongRunway && facility.Kind != TerminalKind.LargeAirport ? ConstructionReasons.RunwayTooShort : null;
    }

    private AirportOperations EnsureAirport(TerminalFacility facility)
    {
        if (!_airports.TryGetValue(facility.StationId, out var airport))
        {
            airport = new AirportOperations(facility.Runways, facility.Gates);
            _airports.Add(facility.StationId, airport);
        }

        return airport;
    }

    private bool AtCurrentTerminal(IntermodalVehicle v) =>
        Terminals.TryGetStation(v.StationId, out var f) && v.Motion.Tile == f.AccessTile && v.Motion.SegmentProgress == 0;

    private void Park(IntermodalVehicle v)
    {
        ref var m = ref v.Motion;
        if (_airports.TryGetValue(m.Station, out var airport))
        {
            if (m.Phase == IntermodalPhase.WaitingForDeparture) airport.CancelDeparture(v.Id);
            airport.ReleaseGate(m.Gate, v.Id);
        }

        m.Phase = IntermodalPhase.Parked;
        m.Target = -1;
        m.Gate = -1;
        m.Timer = 0;
        m.ServiceStarted = 0;
    }

    internal void Sell(int id)
    {
        var v = _byId[id];
        Park(v);
        Lists.Release(v.ListId);
        v.Motion.List = -1;
        _game.Construction!.FindCompany(v.Owner)!.Book(LedgerCategory.VehiclePurchase, v.CurrentValue);
        _game.Finance!.RunningCosts.Unregister(v.RunningHandle);
        _byId.Remove(id);
        _vehicles.RemoveAt(v.Slot);
        for (var i = v.Slot; i < _vehicles.Count; i++)
        {
            _motion[i] = _motion[i + 1];
            _vehicles[i].Slot = i;
        }

        Version++;
    }

    internal void AdvanceDay(GameDate date)
    {
        var endedYear = date.Month == 1 && date.Day == 1 ? date.Year - 1 : date.Year;
        var days = DateTime.IsLeapYear(Math.Max(1, endedYear)) ? 366 : 365;
        foreach (var v in _vehicles)
        {
            var total = Money.Add(v.Motion.CostRemainder, _game.Finance!.QuoteRunningCost(Rules.Models[v.Model].AnnualCost));
            v.Motion.CostRemainder = (int)(total % days);
            RecordProfit(v, -(total / days));
            if (date.Day == 1)
            {
                _game.Finance.RunningCosts.SetValue(v.RunningHandle, v.CurrentValue);
                if (date.Month == 1)
                {
                    v.ProfitLastYear = v.ProfitThisYear;
                    v.ProfitThisYear = 0;
                    v.TrafficLastYear = v.Traffic;
                    v.Traffic = default;
                    v.HasLastYear = true;
                }
            }
        }
    }

    internal int AgeDays(IntermodalVehicle v) => Math.Max(0, _game.Date.DayNumber - v.Motion.PurchaseDay);

    internal long CurrentValue(IntermodalVehicle v)
    {
        var percent = Math.Max(_game.RoadVehicles!.Rules.MinValuePercent, 100 - v.AgeDays * 100L / (365L * Rules.Models[v.Model].LifeYears));
        return v.PurchasePrice * percent / 100;
    }

    private static void RecordProfit(IntermodalVehicle v, long value) => v.ProfitThisYear = Money.Add(v.ProfitThisYear, value);

    /// <summary>Contributes operating routes (shared destination lists) for destination cargo, including transfers across modes.</summary>
    public void CollectLinks(LinkCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);
        _lineSupply.Clear();
        foreach (var v in _vehicles)
        {
            var count = Lists.StopCount(v.ListId);
            if (count < 2 || !ValidStops(v, v.ListId)) continue;
            var model = Rules.Models[v.Model];
            var key = (v.ListId, v.Cargo);
            if (!_lineSupply.TryGetValue(key, out var supply) && !model.IsAircraft && !ConnectedByWater(v.ListId, count)) continue;
            _lineSupply[key] = (supply.Capacity > 0 ? Math.Min(supply.Speed, model.SpeedKmh) : model.SpeedKmh,
                (int)Math.Min(int.MaxValue, (long)supply.Capacity + model.Capacity));
        }

        foreach (var ((line, cargo), supply) in _lineSupply)
        {
            var count = Lists.StopCount(line);
            var pace = (int)(1000L * FixedMath.TicksPerSecond * _game.RoadVehicles!.Rules.KmhPerTileSecond / supply.Speed);
            collector.BeginLine(Lists.OwnerOf(line), cargo, pace, supply.Capacity);
            for (var i = 0; i < count; i++)
            {
                var stop = Lists.StopAt(line, i);
                collector.AddStop(stop.StationId, stop.Rule is StopRule.LoadIfAvailable or StopRule.FullLoad, stop.Rule != StopRule.NoLoading);
            }

            collector.EndLine();
        }
    }

    private bool ConnectedByWater(int line, int count)
    {
        Terminals.TryGetStation(Lists.StopAt(line, count - 1).StationId, out var previous);
        for (var i = 0; i < count; i++)
        {
            Terminals.TryGetStation(Lists.StopAt(line, i).StationId, out var current);
            if (!Terminals.Water.TryFindRoute(previous.AccessTile, current.AccessTile, _linkRoute)) return false;
            previous = current;
        }

        return true;
    }
}
