using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Finance;
using Talt.Core.Simulation;
using Talt.Core.Stations;

namespace Talt.Core.Vehicles;

/// <summary>
/// Debug and benchmark placements (<c>--seed-vehicles</c>, research R14, contracts/cli.md): bus bays beside roads on a
/// lattice of <paramref name="spacing"/> tiles, a depot near each, a line between every bay and its east and south
/// neighbours, and the vehicles spread round-robin over the lines. Returned as recorded commands (infinite money first,
/// then stations, depots, purchases, lines), whose ids are predicted from the registries' next ids, so recordings
/// replay them. Deterministic: lattice points in row order.
/// </summary>
public static class VehicleSeeder
{
    /// <summary>Most seeded vehicles on one line.</summary>
    public const int MaxPerLine = 8;

    /// <summary>Longest line the seeder pairs, in tiles.</summary>
    private const int MaxLineTiles = 120;

    /// <summary>A seeded bay: its station, its depot (−1 when none fits), the road component of its bay and its tile.</summary>
    private readonly record struct SeedSite(int Station, int Depot, int Component, int X, int Z)
    {
        public bool HasDepot => Depot >= 0;
    }

    public static IReadOnlyList<ISimulationCommand> Plan(GameSimulation simulation, int vehicles, int spacing = 40, int companyId = Company.PlayerId)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var commands = new List<ISimulationCommand>();
        var state = simulation.Construction;
        var system = simulation.RoadVehicles;
        if (state?.Stations is not { } stations || system is null || vehicles <= 0)
        {
            return commands;
        }

        if (!state.Player.HasInfiniteMoney)
        {
            commands.Add(new EnableInfiniteMoneyCommand(companyId));
        }

        var bus = system.Rules.Models.First(m => m.CargoCategory == "passengers" && m.AvailableIn(simulation.Date.Year));
        var map = state.Map;
        var plan = new ConstructionPlan();
        var bay = stations.Rules.FindPiece("bus-bay");
        var columns = map.Width / spacing;
        var rows = map.Depth / spacing;
        var components = new Dictionary<int, int>();
        var used = new HashSet<int>();
        var nextStation = stations.NextStationId;
        var nextDepot = system.Depots.NextId;
        var depotCommands = new List<ISimulationCommand>();
        var sites = new List<SeedSite>(); // Seeded bays, with their road component so lines only join connected ones.
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var cx = (column * spacing) + (spacing / 2);
                var cz = (row * spacing) + (spacing / 2);
                TrySeedBay(cx, cz, 14);
            }
        }

        // A town whose streets touch only one sampling point still gets a partner bay in its own network, so a
        // compact town seeds a line too (the sampling lattice alone left lone bays on them).
        var seeded = sites.Count;
        for (var i = 0; i < seeded; i++)
        {
            var site = sites[i];
            var alone = true;
            foreach (var other in sites)
            {
                if (other.Station != site.Station && other.Component == site.Component)
                {
                    alone = false;
                    break;
                }
            }

            if (alone)
            {
                TrySeedBay(site.X, site.Z, 18, separation: 5, component: site.Component);
            }
        }

        commands.AddRange(depotCommands);

        // A line from every station with a depot to its nearest other seeded station of its own road component.
        var lines = new List<(int A, int B, int Depot)>();
        var paired = new HashSet<long>();
        for (var i = 0; i < sites.Count; i++)
        {
            var a = sites[i].Station;
            if (a < 0 || !sites[i].HasDepot)
            {
                continue;
            }

            var best = -1;
            var bestDistance = int.MaxValue;
            for (var j = 0; j < sites.Count; j++)
            {
                if (j == i || sites[j].Component != sites[i].Component)
                {
                    continue;
                }

                var distance = Math.Abs(sites[j].X - sites[i].X) + Math.Abs(sites[j].Z - sites[i].Z);
                if (distance < bestDistance && distance <= MaxLineTiles)
                {
                    bestDistance = distance;
                    best = j;
                }
            }

            if (best >= 0 && paired.Add(((long)Math.Min(i, best) << 32) | (uint)Math.Max(i, best)))
            {
                lines.Add((a, sites[best].Station, sites[i].Depot));
            }
        }

        if (lines.Count == 0)
        {
            return commands;
        }

        // At most this many vehicles per line, so seeded games do not start out gridlocked.
        vehicles = Math.Min(vehicles, lines.Count * MaxPerLine);
        var nextVehicle = system.NextId;
        var assignments = new List<(int Vehicle, int Line)>();
        for (var v = 0; v < vehicles; v++)
        {
            var line = v % lines.Count;
            commands.Add(new BuyVehicleCommand(companyId, lines[line].Depot, bus.Id));
            assignments.Add((nextVehicle++, line));
        }

        // Feature 023: the first bus of each pair of stops gets both, the others copy it (one shared route), then all start.
        var firstOf = new int[lines.Count];
        Array.Fill(firstOf, -1);
        foreach (var (vehicle, line) in assignments)
        {
            var self = new VehicleRef(FleetKind.Road, vehicle);
            if (firstOf[line] < 0)
            {
                firstOf[line] = vehicle;
                commands.Add(new EditDestinationsCommand(companyId, self, DestinationEdit.Add, 0, lines[line].A));
                commands.Add(new EditDestinationsCommand(companyId, self, DestinationEdit.Add, 1, lines[line].B));
            }
            else
            {
                commands.Add(new CopyDestinationsCommand(companyId, self, new VehicleRef(FleetKind.Road, firstOf[line])));
            }

            commands.Add(new StartVehicleCommand(companyId, vehicle, Start: true));
        }

        return commands;

        // Places one bay, and a depot beside it when one fits, and records the site.
        bool TrySeedBay(int x, int z, int radius, int separation = 2, int component = -1)
        {
            if (!TryFind(x, z, radius, (tx, tz) =>
                {
                    if (stations.JoinTarget(companyId, tx, tz) != -1 || Near(used, map.Width, tx, tz, separation)
                        || (component >= 0 && RoadComponent(state, components, map.Index(tx, tz)) != component))
                    {
                        return false;
                    }

                    StationPlanner.PlanPiece(state, companyId, bay, tx, tz, plan);
                    return plan.IsValid;
                }, out var bx, out var bz))
            {
                return false;
            }

            used.Add(map.Index(bx, bz));
            commands.Add(new BuildStationCommand(companyId, "bus-bay", bx, bz));
            var stationId = nextStation++;
            var depot = -1;
            if (TryFind(bx, bz, 6, (tx, tz) =>
                {
                    if (Near(used, map.Width, tx, tz, 1))
                    {
                        return false;
                    }

                    DepotPlanner.PlanDepot(state, companyId, system.Rules, tx, tz, plan);
                    return plan.IsValid;
                }, out var dx, out var dz))
            {
                used.Add(map.Index(dx, dz));
                depotCommands.Add(new BuildDepotCommand(companyId, dx, dz));
                depot = nextDepot++;
            }

            sites.Add(new SeedSite(stationId, depot, RoadComponent(state, components, map.Index(bx, bz)), bx, bz));
            return true;
        }
    }

    /// <summary>
    /// A label for the road component next to a planned bay tile: the smallest road tile index reachable from its road
    /// neighbours over road links (flood fill over the road layer, memoised per component).
    /// </summary>
    private static int RoadComponent(ConstructionState state, Dictionary<int, int> labels, int bayTile)
    {
        var roads = state.Roads;
        for (var d = 0; d < 8; d += 2)
        {
            var start = roads.Neighbour(bayTile, d);
            if (start < 0 || !roads.HasRoad(start))
            {
                continue;
            }

            if (labels.TryGetValue(start, out var known))
            {
                return known;
            }

            var visited = new List<int> { start };
            var seen = new HashSet<int> { start };
            var label = start;
            for (var i = 0; i < visited.Count; i++)
            {
                var tile = visited[i];
                label = Math.Min(label, tile);
                var links = roads.LinksAt(tile);
                for (var dir = 0; dir < 8; dir++)
                {
                    if ((links & (1 << dir)) != 0 && roads.Follow(tile, dir) is var next and >= 0 && seen.Add(next))
                    {
                        visited.Add(next);
                    }
                }
            }

            foreach (var tile in visited)
            {
                labels[tile] = label;
            }

            return label;
        }

        return -1 - bayTile;
    }

    /// <summary>The first tile in growing square rings around (cx, cz) that passes <paramref name="fits"/>.</summary>
    private static bool TryFind(int cx, int cz, int radius, Func<int, int, bool> fits, out int fx, out int fz)
    {
        for (var r = 0; r <= radius; r++)
        {
            for (var z = cz - r; z <= cz + r; z++)
            {
                for (var x = cx - r; x <= cx + r; x++)
                {
                    if ((Math.Abs(x - cx) == r || Math.Abs(z - cz) == r) && x >= 0 && z >= 0 && fits(x, z))
                    {
                        fx = x;
                        fz = z;
                        return true;
                    }
                }
            }
        }

        fx = fz = -1;
        return false;
    }

    private static bool Near(HashSet<int> used, int width, int x, int z, int distance)
    {
        for (var dz = -distance; dz <= distance; dz++)
        {
            for (var dx = -distance; dx <= distance; dx++)
            {
                if (used.Contains(((z + dz) * width) + x + dx))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
