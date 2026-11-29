using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Stations;

namespace Talt.Core.Intermodal;

/// <summary>Shared site validation and construction quotes for water and air infrastructure.</summary>
public static class TerminalPlanner
{
    public static void PlanBuild(ConstructionState state, int companyId, TerminalKind kind, int x, int z,
        int endX, int endZ, ConstructionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plan);
        plan.Reset();
        var map = state.Map;
        if (!Enum.IsDefined(kind) || state.Stations is null || !map.Contains(x, z) || !map.Contains(endX, endZ))
        {
            plan.Reason = ConstructionReasons.InvalidValue;
            return;
        }

        var type = state.Terminals.Rules.Facility(kind);
        var waterway = kind is TerminalKind.Lock or TerminalKind.Canal;
        var area = waterway ? new TileRect(x, z, endX, endZ) : new TileRect(x, z, x + type.Width - 1, z + type.Depth - 1);
        plan.Area = area;
        plan.HasArea = true;
        if (!map.Contains(area.X1, area.Z1) || area.TileCount > state.Rules.MaxTilesPerAction)
        {
            plan.Reason = ConstructionReasons.TooLarge;
            return;
        }

        var origin = map.Index(x, z);
        if (waterway && area.Width > 1 && area.Depth > 1)
            plan.Reason = ConstructionReasons.NotStraight;
        else if (kind == TerminalKind.Lock && !TryLockEnds(state, x, z, endX, endZ, out _, out _))
            plan.Reason = ConstructionReasons.LockOneLevel;
        else if (kind == TerminalKind.Dock && DockAccess(state, origin) < 0)
            plan.Reason = ConstructionReasons.NoPath;
        if (plan.Reason is not null)
            return;

        plan.Cost = kind == TerminalKind.Canal ? type.Price * area.TileCount : type.Price;
        for (var tz = area.Z0; tz <= area.Z1; tz++)
        {
            for (var tx = area.X0; tx <= area.X1; tx++)
            {
                var tile = map.Index(tx, tz);
                var reason = StationPlanner.FreeLand(state, companyId, tile, tx, tz);
                if (kind == TerminalKind.Lock && reason == ConstructionReasons.Water)
                {
                    reason = state.Objects.KindAt(tile) != TileObjectKind.None || state.IsIndustry(tx, tz)
                        || state.Roads.HasRoad(tile) || state.Rails.HasRail(tile) ? ConstructionReasons.ObjectInTheWay : null;
                }

                if (kind != TerminalKind.Lock && map.Heights[tile] != map.Heights[origin])
                    reason ??= ConstructionReasons.NotFlat;
                if (state.Rails.HasRail(tile) || (state.Rails.FlagsAt(tile) & Rails.RailFeatures.Passing) != 0 ||
                    (state.Roads.FlagsAt(tile) & Roads.RoadFeatures.Passing) != 0)
                    reason ??= ConstructionReasons.ObjectInTheWay;
                reason ??= StationPlanner.TownRule(state, companyId, tx, tz);
                if (reason is not null)
                {
                    plan.AddProblem(tile, reason);
                    continue;
                }

                var h = map.Heights[tile];
                var scenery = map.SceneryData[tile];
                if (Scenery.Kind(scenery) != 0)
                    plan.Cost += state.Rules.ClearTreeCost;
                plan.AddChange(new TileChange(tile, h, h, scenery, Scenery.None, TileObjectKind.None,
                    TileObjectKind.Station, TileOwner.None, TileOwner.Company(companyId)));
            }
        }

        if (plan.Cost > state.Rules.MaxActionCost)
            plan.Reason = ConstructionReasons.TooLarge;
    }

    /// <summary>
    /// Orders the two tiles of a lock drag as low and high end, in whichever direction the player dragged.
    /// False unless the tiles are adjacent and their water surfaces are exactly one level apart.
    /// </summary>
    internal static bool TryLockEnds(ConstructionState state, int x, int z, int endX, int endZ, out int low, out int high)
    {
        var map = state.Map;
        low = map.Index(x, z);
        high = map.Index(endX, endZ);
        if (Math.Abs(endX - x) + Math.Abs(endZ - z) != 1)
            return false;
        var water = state.Terminals.Water;
        var fromLevel = water.SurfaceLevel(low);
        var toLevel = water.SurfaceLevel(high);
        if (toLevel == fromLevel + 1)
            return true;
        if (fromLevel != toLevel + 1)
            return false;
        (low, high) = (high, low);
        return true;
    }

    /// <summary>True when a dock reaches the water through <paramref name="tile"/>, so the waterway there must stay.</summary>
    internal static bool IsDockAccess(ConstructionState state, int tile)
    {
        var facilities = state.Terminals.Facilities;
        for (var i = 0; i < facilities.Count; i++)
        {
            if (facilities[i].Kind == TerminalKind.Dock && facilities[i].AccessTile == tile)
                return true;
        }

        return false;
    }

    internal static int DockAccess(ConstructionState state, int tile)
    {
        for (var d = 0; d < 8; d += 2)
        {
            var next = state.Roads.Neighbour(tile, d);
            if (state.Terminals.Water.CanNavigate(next))
                return next;
        }

        return -1;
    }

    public static void PlanRemoval(ConstructionState state, int companyId, int x, int z, ConstructionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plan);
        plan.Reset();
        var map = state.Map;
        if (!map.Contains(x, z) || !state.Terminals.TryGetAt(map.Index(x, z), out var facility))
        {
            plan.Reason = ConstructionReasons.NoStation;
            return;
        }

        var start = facility.Kind == TerminalKind.Lock ? Math.Min(facility.Tile, facility.AccessTile) : facility.Tile;
        var area = new TileRect(start % map.Width, start / map.Width,
            start % map.Width + facility.Width - 1, start / map.Width + facility.Depth - 1);
        plan.Area = area;
        plan.HasArea = true;
        if (facility.Owner != companyId)
            plan.Reason = ConstructionReasons.OwnedByOther;
        else if ((facility.StationId >= 0 && state.Terminals.Fleet?.CanRemoveTerminal(facility.StationId) == false) ||
            (facility.Kind == TerminalKind.Lock && state.Terminals.Water.IsLockBusy(facility.Tile, facility.AccessTile)))
            plan.Reason = ConstructionReasons.VehicleInTheWay;
        if (plan.Reason is not null)
            return;
        plan.Cost = state.Terminals.Rules.Facility(facility.Kind).RemoveCost;
        for (var tz = area.Z0; tz <= area.Z1; tz++)
        {
            for (var tx = area.X0; tx <= area.X1; tx++)
            {
                var tile = map.Index(tx, tz);
                if (facility.StationId < 0 && state.Terminals.Fleet?.BlocksWaterTile(tile) == true)
                {
                    plan.AddProblem(tile, ConstructionReasons.VehicleInTheWay);
                    continue;
                }

                // Natural water stays navigable after a lock is removed; a built waterway does not.
                if (facility.StationId < 0 && !map.IsWater(tile) && IsDockAccess(state, tile))
                {
                    plan.AddProblem(tile, ConstructionReasons.DockAccess);
                    continue;
                }

                var h = map.Heights[tile];
                var scenery = map.SceneryData[tile];
                plan.AddChange(new TileChange(tile, h, h, scenery, scenery, TileObjectKind.Station,
                    TileObjectKind.None, TileOwner.Company(companyId), TileOwner.None));
            }
        }
    }
}
