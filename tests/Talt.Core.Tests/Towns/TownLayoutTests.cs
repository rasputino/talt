using Talt.Core.Construction;
using Talt.Core.Roads;
using Talt.Core.Simulation;
using Talt.Core.Towns;
using Xunit.Abstractions;

namespace Talt.Core.Tests.Towns;

/// <summary>
/// Playtest review: towns grow in regular blocks. Over several seeds, town sizes and years of growth, every
/// town's street network is measured: no 2 × 2 all-road squares, no adjacent parallel streets, no 1-tile
/// stubs, a junction share within bounds, and every building reachable from a street. The same seed must give
/// the same layout, and parallel ticks must equal sequential ones.
/// </summary>
public class TownLayoutTests(ITestOutputHelper output)
{
    public static TheoryData<int, TownSize> Layouts => new()
    {
        { 7, TownSize.Large },
        { 8, TownSize.Normal },
        { 31, TownSize.Large },
        { -5, TownSize.Small },
        { 12, TownSize.Normal },
        { 40, TownSize.Large },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Streets_GrowInRegularBlocks(int seed, TownSize size)
    {
        var simulation = GameSimulation.Create(TownTestKit.Scenario(seed, towns: new TownSettings(Size: size, DebugServicePercent: 70)));
        TownTestKit.RunMonths(simulation, 24);

        var towns = simulation.Towns!;
        Assert.True(towns.Count > 0);
        for (var town = 0; town < towns.Count; town++)
        {
            var stats = TownLayoutProbe.Measure(simulation.Construction!, towns, town);
            output.WriteLine($"seed {seed} {size} town {town} ({towns.NameOf(town)}, {towns.PatternOf(town)}, {towns.GridOf(town).BlockX}x{towns.GridOf(town).BlockZ}): {stats}");
            Assert.True(stats.Roads > 0, $"town {town} has no streets");
            Assert.True(stats.Squares == 0, $"town {town} has {stats.Squares} 2 × 2 all-road squares");
            Assert.True(stats.ParallelRuns == 0, $"town {town} has {stats.ParallelRuns} adjacent parallel streets");
            Assert.True(stats.Stubs == 0, $"town {town} has {stats.Stubs} 1-tile stubs");
            Assert.True(stats.UnreachableBuildings == 0, $"town {town} has {stats.UnreachableBuildings} buildings away from a street");
            var junctionShare = (double)stats.Junctions / stats.Roads;
            Assert.True(junctionShare >= 0.03 && junctionShare <= 0.30,
                $"town {town} has {stats.Junctions} junctions for {stats.Roads} road tiles ({junctionShare:F3})");
        }

        Assert.Null(TownTestKit.CheckInvariants(simulation));
    }

    [Fact]
    public void SameSeed_LaysTheSameStreets()
    {
        var settings = TownTestKit.Scenario(8, towns: new TownSettings(DebugServicePercent: 80));
        var a = GameSimulation.Create(settings);
        var b = GameSimulation.Create(settings);
        TownTestKit.RunMonths(a, 12);
        TownTestKit.RunMonths(b, 12);

        Assert.Equal(a.ComputeFingerprint(), b.ComputeFingerprint());
        Assert.Equal(a.Construction!.Roads.RoadTileCount, b.Construction!.Roads.RoadTileCount);
        for (var town = 0; town < a.Towns!.Count; town++)
        {
            Assert.Equal(a.Towns.GridOf(town), b.Towns!.GridOf(town));
            Assert.Equal(a.Towns.PopulationOf(town), b.Towns.PopulationOf(town));
        }
    }

    [Fact]
    public void StreetGrowth_IsTheSameInParallelAndSequentialRuns()
    {
        var settings = TownTestKit.Scenario(31, towns: new TownSettings(Size: TownSize.Large, DebugServicePercent: 100));
        var parallel = GameSimulation.Create(settings);
        var sequential = GameSimulation.Create(settings);
        TownTestKit.RunMonths(parallel, 12, parallel: true);
        TownTestKit.RunMonths(sequential, 12, parallel: false);

        Assert.Equal(sequential.Construction!.Roads.RoadTileCount, parallel.Construction!.Roads.RoadTileCount);
        Assert.Equal(sequential.ComputeFingerprint(), parallel.ComputeFingerprint());
    }

    [Fact]
    public void Streets_KeepTheirGridWhileTownsGrow()
    {
        // Ten years of service: the network grows many blocks and must stay regular all the way.
        var simulation = GameSimulation.Create(TownTestKit.Scenario(8, towns: new TownSettings(Size: TownSize.Large, DebugServicePercent: 100)));
        var roads = simulation.Construction!.Roads.RoadTileCount;
        TownTestKit.RunMonths(simulation, 120);

        var towns = simulation.Towns!;
        output.WriteLine($"roads {roads} → {simulation.Construction.Roads.RoadTileCount}, population {TownTestKit.TotalPopulation(towns)}");
        Assert.True(simulation.Construction.Roads.RoadTileCount > roads, "served towns keep laying streets");
        for (var town = 0; town < towns.Count; town++)
        {
            var stats = TownLayoutProbe.Measure(simulation.Construction, towns, town);
            output.WriteLine($"  town {town} ({towns.NameOf(town)}) after 10 years: {stats}");
            Assert.True(stats.Squares == 0, $"town {town} has {stats.Squares} 2 × 2 all-road squares");
            Assert.True(stats.ParallelRuns == 0, $"town {town} has {stats.ParallelRuns} adjacent parallel streets");
            Assert.True(stats.Stubs == 0, $"town {town} has {stats.Stubs} 1-tile stubs");
            Assert.True(stats.UnreachableBuildings == 0, $"town {town} has {stats.UnreachableBuildings} buildings away from a street");
        }
    }
}

/// <summary>Measures the street quality of one town (playtest review; the invariants the layout must keep).</summary>
internal static class TownLayoutProbe
{
    internal readonly record struct LayoutStats(
        int Roads,
        int Junctions,
        int Squares,
        int ParallelRuns,
        int Stubs,
        string StubTiles,
        int Buildings,
        int UnreachableBuildings)
    {
        public override string ToString() =>
            $"streets {Roads}, junctions {Junctions}, 2x2 squares {Squares}, parallel {ParallelRuns}, stubs {Stubs} {StubTiles}, "
            + $"buildings {Buildings}, unreachable {UnreachableBuildings}";
    }

    /// <summary>Counts the layout defects of a town's own streets and buildings.</summary>
    public static LayoutStats Measure(ConstructionState state, TownRegistry towns, int town)
    {
        var map = state.Map;
        var owner = TileOwner.Town(town);
        var (centreX, centreZ) = towns.CentreOf(town);
        var reach = towns.RadiusOf(town) + 16;
        var minX = Math.Max(0, centreX - reach);
        var maxX = Math.Min(map.Width - 1, centreX + reach);
        var minZ = Math.Max(0, centreZ - reach);
        var maxZ = Math.Min(map.Depth - 1, centreZ + reach);

        bool IsRoad(int x, int z) =>
            map.Contains(x, z) && state.Roads.HasRoad(map.Index(x, z)) && state.Objects.OwnerAt(map.Index(x, z)) == owner;

        var roads = 0;
        var junctions = 0;
        var squares = 0;
        var parallel = 0;
        var stubs = 0;
        var stubTiles = new System.Text.StringBuilder();
        var buildings = 0;
        for (var z = minZ; z <= maxZ; z++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (state.Objects.KindAt(map.Index(x, z)) == TileObjectKind.TownBuilding && state.Objects.OwnerAt(map.Index(x, z)) == owner)
                {
                    buildings++;
                }

                if (!IsRoad(x, z))
                {
                    continue;
                }

                roads++;
                var links = state.Roads.LinksAt(map.Index(x, z));
                if (Dir8.Count(links) >= 3)
                {
                    junctions++;
                }

                if (x < maxX && z < maxZ && IsRoad(x + 1, z) && IsRoad(x, z + 1) && IsRoad(x + 1, z + 1))
                {
                    squares++;
                }

                if (Dir8.Count(links) == 1)
                {
                    var direction = 0;
                    while ((links & Dir8.Bit(direction)) == 0)
                    {
                        direction++;
                    }

                    var spur = SpurLength(state, map, x, z, direction, owner);
                    if (spur < 2)
                    {
                        stubs++;
                        var nx0 = x + Dir8.OffsetX(direction);
                        var nz0 = z + Dir8.OffsetZ(direction);
                        var nl = map.Contains(nx0, nz0) ? state.Roads.LinksAt(map.Index(nx0, nz0)) : (byte)0;
                        stubTiles.Append(System.Globalization.CultureInfo.InvariantCulture, $" ({x},{z}) link {links} next {nl} spur {spur}");
                    }
                }
            }
        }

        // Parallel streets: two rows (or two columns) of roads running side by side for two tiles or more.
        for (var z = minZ; z < maxZ; z++)
        {
            var run = 0;
            for (var x = minX; x <= maxX; x++)
            {
                if (IsRoad(x, z) && IsRoad(x, z + 1))
                {
                    run++;
                }
                else
                {
                    if (run >= 2)
                    {
                        parallel++;
                    }

                    run = 0;
                }
            }

            if (run >= 2)
            {
                parallel++;
            }
        }

        for (var x = minX; x < maxX; x++)
        {
            var run = 0;
            for (var z = minZ; z <= maxZ; z++)
            {
                if (IsRoad(x, z) && IsRoad(x + 1, z))
                {
                    run++;
                }
                else
                {
                    if (run >= 2)
                    {
                        parallel++;
                    }

                    run = 0;
                }
            }

            if (run >= 2)
            {
                parallel++;
            }
        }

        var unreachable = UnreachableBuildings(state, towns, town, minX, maxX, minZ, maxZ);
        return new LayoutStats(roads, junctions, squares, parallel, stubs, stubTiles.ToString(), buildings, unreachable);
    }

    /// <summary>
    /// Tiles of street between a dead end and the junction it hangs from: 0 when the dead end is attached
    /// straight to a junction (a 1-tile stub).
    /// </summary>
    private static int SpurLength(ConstructionState state, Talt.Core.Maps.MapData map, int x, int z, int direction, TileOwner owner)
    {
        var walked = 0;
        var cx = x + Dir8.OffsetX(direction);
        var cz = z + Dir8.OffsetZ(direction);
        var cameFrom = Dir8.Opposite(direction);
        while (map.Contains(cx, cz))
        {
            var tile = map.Index(cx, cz);
            if (!state.Roads.HasRoad(tile) || state.Objects.OwnerAt(tile) != owner)
            {
                return walked; // A piece that leads nowhere: the street ends against something else.
            }

            var links = state.Roads.LinksAt(tile);
            if (Dir8.Count(links) >= 3 || (links & Dir8.Bit(cameFrom)) == 0)
            {
                return walked;
            }

            var next = -1;
            for (var d = 0; d < 8; d += 2)
            {
                if (d != cameFrom && (links & Dir8.Bit(d)) != 0)
                {
                    next = d;
                    break;
                }
            }

            if (next < 0)
            {
                return walked; // A dead end against a dead end.
            }

            walked++;
            cx += Dir8.OffsetX(next);
            cz += Dir8.OffsetZ(next);
            cameFrom = Dir8.Opposite(next);
        }

        return walked;
    }

    /// <summary>Buildings whose tiles cannot be reached from a town street through other streets and buildings.</summary>
    private static int UnreachableBuildings(ConstructionState state, TownRegistry towns, int town, int minX, int maxX, int minZ, int maxZ)
    {
        var map = state.Map;
        var owner = TileOwner.Town(town);
        var width = maxX - minX + 1;
        var depth = maxZ - minZ + 1;
        var seen = new bool[width * depth];
        var queue = new Queue<int>();

        bool Road(int x, int z) =>
            map.Contains(x, z) && state.Roads.HasRoad(map.Index(x, z)) && state.Objects.OwnerAt(map.Index(x, z)) == owner;

        bool Building(int x, int z) =>
            map.Contains(x, z) && state.Objects.KindAt(map.Index(x, z)) == TileObjectKind.TownBuilding
            && state.Objects.OwnerAt(map.Index(x, z)) == owner;

        for (var z = minZ; z <= maxZ; z++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (!Road(x, z))
                {
                    continue;
                }

                var slot = ((z - minZ) * width) + (x - minX);
                if (!seen[slot])
                {
                    seen[slot] = true;
                    queue.Enqueue(map.Index(x, z));
                }
            }
        }

        while (queue.Count > 0)
        {
            var tile = queue.Dequeue();
            var x = tile % map.Width;
            var z = tile / map.Width;
            for (var d = 0; d < 8; d += 2)
            {
                var nx = x + Dir8.OffsetX(d);
                var nz = z + Dir8.OffsetZ(d);
                if (nx < minX || nx > maxX || nz < minZ || nz > maxZ || (!Road(nx, nz) && !Building(nx, nz)))
                {
                    continue;
                }

                var slot = ((nz - minZ) * width) + (nx - minX);
                if (!seen[slot])
                {
                    seen[slot] = true;
                    queue.Enqueue(map.Index(nx, nz));
                }
            }
        }

        var unreachable = 0;
        for (var z = minZ; z <= maxZ; z++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (Building(x, z) && !seen[((z - minZ) * width) + (x - minX)])
                {
                    unreachable++;
                }
            }
        }

        return unreachable;
    }
}
