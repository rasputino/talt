using Talt.Core.Determinism;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Intermodal;

public sealed partial class IntermodalSystem
{
    /// <summary>Advances travel and cargo before granting runway slots, so every same-tick request participates.</summary>
    internal void Tick(long tick)
    {
        if (_vehicles.Count == 0) return;
        foreach (var v in _vehicles)
        {
            ref var m = ref v.Motion;
            switch (m.Phase)
            {
                case IntermodalPhase.Parked:
                    if (m.List >= 0 && ValidStops(v, m.List))
                    {
                        if (Rules.Models[v.Model].IsAircraft)
                        {
                            var airport = _airports[m.Station];
                            m.Gate = airport.TryOccupyGate(v.Id);
                            if (m.Gate < 0) break;
                        }

                        BeginService(v);
                    }
                    break;
                case IntermodalPhase.Servicing:
                    Service(v, tick);
                    break;
                case IntermodalPhase.TakingOff:
                    if (--m.Timer == 0)
                    {
                        _airports[m.Station].ReleaseRunway(m.Runway, v.Id);
                        m.Runway = -1;
                        m.Phase = IntermodalPhase.Cruising;
                    }
                    break;
                case IntermodalPhase.Cruising:
                    Fly(v, tick);
                    break;
                case IntermodalPhase.Landing:
                    var height = Math.Min(FixedMath.TilesToUnits(Rules.CruiseHeight), m.LegLength);
                    m.Altitude = Ground(m.Tile) + (int)((long)height * (m.Timer - 1) / Rules.LandingTicks);
                    if (--m.Timer == 0)
                    {
                        _airports[m.Target].ReleaseRunway(m.Runway, v.Id);
                        m.Runway = -1;
                        m.Phase = IntermodalPhase.Taxiing;
                        m.Timer = Rules.TaxiTicks;
                    }
                    break;
                case IntermodalPhase.Taxiing:
                    if (--m.Timer == 0) Arrive(v);
                    break;
                case IntermodalPhase.Sailing:
                case IntermodalPhase.WaitingForLock:
                    Sail(v, tick);
                    break;
                case IntermodalPhase.NoRoute:
                    if (m.OrderVersion != Lists.Version)
                    {
                        m.OrderVersion = Lists.Version;
                        if (ValidStops(v, m.List))
                        {
                            m.StopIndex = Math.Clamp(m.StopIndex, 0, Lists.StopCount(m.List) - 1);
                            m.Target = Lists.StopAt(m.List, m.StopIndex).StationId;
                            PlanWater(v);
                        }
                        else if (AtCurrentTerminal(v))
                        {
                            Park(v);
                        }
                    }
                    else if (m.RouteVersion != Terminals.Water.Version && ValidStops(v, m.List))
                    {
                        PlanWater(v);
                    }
                    break;
            }
        }

        for (var slot = 0; slot < _airports.Count; slot++)
        {
            var airport = _airports.GetValueAtIndex(slot);
            for (var i = 0; i < airport.Runways; i++)
            {
                if (!airport.TryGrant(i, out var grant)) continue;
                var v = _byId[grant.Vehicle];
                ref var m = ref v.Motion;
                m.Runway = i;
                if (grant.Landing)
                {
                    m.Gate = grant.Gate;
                    m.Phase = IntermodalPhase.Landing;
                    m.Timer = Rules.LandingTicks;
                }
                else
                {
                    airport.ReleaseGate(m.Gate, v.Id);
                    m.Gate = -1;
                    m.Phase = IntermodalPhase.TakingOff;
                    m.Timer = Rules.TakeoffTicks;
                }
            }
        }
    }

    private int Ground(int tile) => FixedMath.TilesToUnits(Map.SurfaceHeightAt(tile % Map.Width, tile / Map.Width));
    private int Speed(IntermodalVehicle v) => Math.Max(1, _game.RoadVehicles!.Rules.SpeedFromKmh(Rules.Models[v.Model].SpeedKmh));

    private void Place(IntermodalVehicle v, int tile)
    {
        ref var m = ref v.Motion;
        m.Tile = tile;
        m.X = Center(tile % Map.Width);
        m.Z = Center(tile / Map.Width);
        m.Altitude = Ground(tile);
    }

    private static int Center(int coordinate) => FixedMath.TilesToUnits(coordinate) + FixedMath.UnitsPerTile / 2;

    private void BeginService(IntermodalVehicle v)
    {
        v.Motion.Phase = IntermodalPhase.Servicing;
        v.Motion.ServiceStarted = 0;
        v.Motion.Timer = Rules.ServiceTicks;
    }

    private void Arrive(IntermodalVehicle v)
    {
        ref var m = ref v.Motion;
        m.Station = m.Target;
        m.Target = -1;
        BeginService(v);
    }

    private void Service(IntermodalVehicle v, long tick)
    {
        ref var m = ref v.Motion;
        var count = Lists.StopCount(m.List);
        if (count < 2 || !ValidStops(v, m.List))
        {
            Park(v);
            return;
        }

        if ((uint)m.StopIndex >= (uint)count || Lists.StopAt(m.List, m.StopIndex).StationId != m.Station)
        {
            m.StopIndex = -1;
            for (var i = 0; i < count; i++)
            {
                if (Lists.StopAt(m.List, i).StationId == m.Station)
                {
                    m.StopIndex = i;
                    break;
                }
            }
        }

        var next = (m.StopIndex + 1) % count;
        var destination = Lists.StopAt(m.List, next).StationId;
        var rule = m.StopIndex < 0 ? StopRule.NoLoading : Lists.StopAt(m.List, m.StopIndex).Rule;
        var model = Rules.Models[v.Model];
        if (m.ServiceStarted == 0)
        {
            m.ServiceStarted = 1;
            if (m.StopIndex == 0 && v.LastLoopStart >= 0)
            {
                Lists.RecordLoop(m.List, tick - v.LastLoopStart); // Back at the first destination (research R7).
                v.LastLoopStart = -1;
            }

            if (rule != StopRule.NoLoading && v.Hold.Count != 0)
            {
                var paid = _game.Finance!.TotalPaid;
                var mode = rule == StopRule.UnloadOnly ? UnloadMode.Transfer : UnloadMode.Normal;
                var result = _game.Stations!.Unload(m.Station, v.Hold, mode, destination);
                RecordProfit(v, _game.Finance.TotalPaid - paid - result.CreditDelivered + result.CreditEarned);
            }
        }

        if (m.Timer > 0 && --m.Timer > 0) return;
        if (rule is StopRule.LoadIfAvailable or StopRule.FullLoad && v.Hold.Total < model.Capacity)
        {
            var amount = _game.Stations!.Load(m.Station, v.Cargo, model.Capacity - v.Hold.Total, v.Hold, model.SpeedKmh, destination);
            v.Traffic = v.Traffic.WithBoarding(amount, _game.Content.Cargo(v.Cargo).Category == Content.CargoCategory.Passenger);
            if (rule == StopRule.FullLoad && v.Hold.Total < model.Capacity) return;
        }

        if (m.StopIndex == 0)
        {
            // Automatic spacing at the first destination (spec FR-017a/b, research R7).
            // While waiting, the timer holds the vehicle; it loads once more when the wait ends.
            var wait = Lists.SpacingWait(m.List, tick);
            if (wait > 0)
            {
                m.Timer = (int)Math.Min(wait, int.MaxValue);
                return;
            }

            Lists.RecordDeparture(m.List, tick);
            v.LastLoopStart = tick;
        }

        m.StopIndex = next;
        m.Target = destination;
        if (model.IsAircraft)
        {
            Terminals.TryGetStation(destination, out var target);
            EnsureAirport(target);
            m.LegLength = Math.Max(1, (int)FixedMath.Length(Center(target.AccessTile % Map.Width) - (long)m.X, Center(target.AccessTile / Map.Width) - (long)m.Z));
            m.LegProgress = 0;
            m.Phase = IntermodalPhase.WaitingForDeparture;
            v.RequestTick = tick;
            _airports[m.Station].Request(v.Id, tick, false);
        }
        else
        {
            PlanWater(v);
        }
    }

    private void PlanWater(IntermodalVehicle v)
    {
        ref var m = ref v.Motion;
        Terminals.Water.CancelPassage(v.Id);
        m.RouteVersion = Terminals.Water.Version;
        m.OrderVersion = Lists.Version;
        m.RoutePos = 0;
        m.SegmentProgress = 0;
        if (!Terminals.TryGetStation(m.Target, out var target) || !Terminals.Water.TryFindRoute(m.Tile, target.AccessTile, v.Route))
        {
            m.Phase = IntermodalPhase.NoRoute;
            return;
        }

        Place(v, m.Tile);
        m.Phase = IntermodalPhase.Sailing;
    }

    private void Sail(IntermodalVehicle v, long tick)
    {
        ref var m = ref v.Motion;
        if (m.RouteVersion != Terminals.Water.Version && m.SegmentProgress == 0 && m.Phase != IntermodalPhase.WaitingForLock)
        {
            PlanWater(v);
            if (m.Phase == IntermodalPhase.NoRoute) return;
        }

        if (m.RoutePos + 1 >= v.Route.Count)
        {
            Arrive(v);
            return;
        }

        var next = v.Route[m.RoutePos + 1];
        var progress = Math.Min(FixedMath.UnitsPerTile, m.SegmentProgress + Speed(v));
        m.Phase = IntermodalPhase.Sailing;
        if (Terminals.Water.HasLock(m.Tile, next))
        {
            // The maneuver moves the ship across the edge while it owns the chamber.
            // The next admission can only occur after this ship reaches the far end.
            var complete = Terminals.Water.TryPassLock(m.Tile, next, v.Id, tick, Rules.LockTicks, out var elapsed);
            progress = (int)((long)FixedMath.UnitsPerTile * elapsed / Rules.LockTicks);
            if (!complete)
                m.Phase = IntermodalPhase.WaitingForLock;
        }

        var step = progress - m.SegmentProgress;
        m.SegmentProgress = progress;
        m.X = Center(m.Tile % Map.Width) + (next % Map.Width - m.Tile % Map.Width) * m.SegmentProgress;
        m.Z = Center(m.Tile / Map.Width) + (next / Map.Width - m.Tile / Map.Width) * m.SegmentProgress;
        m.Altitude = Ground(m.Tile) + (int)((long)(Ground(next) - Ground(m.Tile)) * m.SegmentProgress / FixedMath.UnitsPerTile);
        v.Traffic = v.Traffic.WithDistance(step, v.Hold.Total, Rules.Models[v.Model].Capacity);
        if (m.SegmentProgress == FixedMath.UnitsPerTile)
        {
            Place(v, next);
            m.RoutePos++;
            m.SegmentProgress = 0;
            if (m.RoutePos + 1 == v.Route.Count) Arrive(v);
        }
    }

    private void Fly(IntermodalVehicle v, long tick)
    {
        ref var m = ref v.Motion;
        Terminals.TryGetStation(m.Station, out var origin);
        Terminals.TryGetStation(m.Target, out var target);
        var step = Math.Min(Speed(v), m.LegLength - m.LegProgress);
        m.LegProgress += step;
        var x0 = Center(origin.AccessTile % Map.Width);
        var z0 = Center(origin.AccessTile / Map.Width);
        m.X = x0 + (int)((long)(Center(target.AccessTile % Map.Width) - x0) * m.LegProgress / m.LegLength);
        m.Z = z0 + (int)((long)(Center(target.AccessTile / Map.Width) - z0) * m.LegProgress / m.LegLength);
        m.Tile = Map.Index(m.X / FixedMath.UnitsPerTile, m.Z / FixedMath.UnitsPerTile);
        var height = Math.Min(FixedMath.TilesToUnits(Rules.CruiseHeight), m.LegProgress);
        m.Altitude = Ground(m.Tile) + height;
        v.Traffic = v.Traffic.WithDistance(step, v.Hold.Total, Rules.Models[v.Model].Capacity);
        if (m.LegProgress == m.LegLength)
        {
            m.Phase = IntermodalPhase.WaitingForLanding;
            v.RequestTick = tick;
            _airports[m.Target].Request(v.Id, tick, true);
        }
    }
}
