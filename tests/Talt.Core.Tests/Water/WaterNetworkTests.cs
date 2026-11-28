using Talt.Core.Determinism;
using Talt.Core.Maps;
using Talt.Core.Saves;
using Talt.Core.Water;
using Talt.Tests.Support;

namespace Talt.Core.Tests.Water;

public sealed class WaterNetworkTests
{
    [Fact]
    public void MixedSectorsFollowCoastAndInvalidateCanalRoutes()
    {
        const int width = 64;
        var map = MakeMap(width, 32, (x, z) => x == 32 ? (byte)0 : (byte)10);
        var water = new WaterNetwork(map);
        var path = new List<int>();
        var a = map.Index(1, 0);
        var b = map.Index(62, 0);
        Assert.False(water.TryFindRoute(a, b, path));
        var gap = map.Index(32, 29);
        Assert.True(water.SetCanal(gap, true));
        Assert.True(water.TryFindRoute(a, b, path));
        Assert.Equal(a, path[0]);
        Assert.Equal(b, path[^1]);
        Assert.Contains(gap, path);
        for (var i = 1; i < path.Count; i++)
        {
            Assert.True(water.CanNavigate(path[i]));
            Assert.Equal(1, Math.Abs(path[i] % width - path[i - 1] % width) + Math.Abs(path[i] / width - path[i - 1] / width));
        }

        AllocationAssert.NoSteadyStateAllocations(() => water.TryFindRoute(a, b, path), 32, "cached water routes");
        Assert.True(water.SetCanal(gap, false));
        Assert.False(water.TryFindRoute(a, b, path));
        Assert.Empty(path);
    }

    [Fact]
    public void LocksSpanOneLevelAndAreBidirectional()
    {
        var map = MakeMap(8, 2, (_, _) => 0);
        var water = new WaterNetwork(map);
        map.SetHeight(3, 11);
        map.SetHeight(4, 12);
        var path = new List<int>();
        Assert.True(water.SetCanal(2, true));
        Assert.True(water.SetCanal(3, true));
        Assert.False(water.TryFindRoute(2, 3, path));
        Assert.False(water.SetLock(2, 4, true));
        Assert.False(water.SetLock(3, 2, true));
        Assert.True(water.SetLock(2, 3, true));
        Assert.True(water.SetLock(3, 4, true));
        Assert.True(water.TryFindRoute(4, 2, path));
        Assert.Equal([4, 3, 2], path);
        Assert.True(water.SetLock(2, 3, false));
        Assert.False(water.TryFindRoute(2, 4, path));
    }

    [Fact]
    public void SameTickArrivalsUseShipIdAndResumeMidPassage()
    {
        var map = MakeMap(4, 2, (_, _) => 0);
        map.SetHeight(2, 11);
        var water = new WaterNetwork(map);
        Assert.True(water.SetLock(1, 2, true));
        Assert.False(water.TryPassLock(1, 2, 9, 20, 3));
        Assert.False(water.TryPassLock(2, 1, 5, 20, 3));
        Assert.False(water.TryPassLock(1, 2, 9, 21, 3));
        Assert.False(water.TryPassLock(2, 1, 5, 21, 3));
        Assert.True(water.IsLockBusy(1, 2));
        Assert.False(water.SetLock(1, 2, false));
        using var buffer = new SaveBuffer();
        using var writer = new SaveWriter(buffer);
        water.WriteState(writer);
        var restored = new WaterNetwork(map);
        restored.ReadState(new SaveReader(buffer, SaveSectionId.Of("WATR")));
        for (var tick = 22; tick <= 28; tick++)
        {
            Assert.Equal(Digest(water), Digest(restored));
            if (tick <= 24)
            {
                Assert.Equal(tick == 24, water.TryPassLock(2, 1, 5, tick, 3));
                Assert.Equal(tick == 24, restored.TryPassLock(2, 1, 5, tick, 3));
            }

            Assert.Equal(tick == 28, water.TryPassLock(1, 2, 9, tick, 3));
            Assert.Equal(tick == 28, restored.TryPassLock(1, 2, 9, tick, 3));
        }

        Assert.False(restored.IsLockBusy(2, 1));
    }

    [Fact]
    public void UncachedHierarchyMatchesReferenceConnectivityAndAllocatesNothingWhenWarm()
    {
        const int width = 53;
        const int depth = 43;
        var random = new Random(21);
        var map = MakeMap(width, depth, (x, z) =>
            (x < 16 && z < 32) || random.Next(100) < 61 ? (byte)10 : (byte)0);
        var water = new WaterNetwork(map, useCache: false);
        var visited = new bool[width * depth];
        var queue = new Queue<int>();
        var steps = new List<int>();
        visited[0] = true;
        queue.Enqueue(0);
        while (queue.TryDequeue(out var tile))
        {
            Visit(tile, tile - 1);
            Visit(tile, tile + 1);
            Visit(tile, tile - width);
            Visit(tile, tile + width);
        }

        for (var goal = 0; goal < visited.Length; goal += 3)
        {
            Assert.Equal(visited[goal], water.TryFindRoute(0, goal, steps));
            for (var i = 1; i < steps.Count; i++)
            {
                Assert.True(water.CanTraverse(steps[i - 1], steps[i]));
            }
        }

        AllocationAssert.NoSteadyStateAllocations(() => water.TryFindRoute(0, width * 30 + 13, steps),
            64, "uncached water searches");

        void Visit(int from, int to)
        {
            if ((uint)to < (uint)visited.Length && !visited[to] && water.CanTraverse(from, to))
            {
                visited[to] = true;
                queue.Enqueue(to);
            }
        }
    }
    private static ulong Digest(WaterNetwork network)
    {
        var hash = new StateHasher();
        network.AppendTo(hash);
        return hash.GetFingerprint();
    }

    private static MapData MakeMap(int width, int depth, Func<int, int, byte> level)
    {
        var count = width * depth;
        var levels = new byte[count];
        var heights = new byte[count];
        for (var tile = 0; tile < count; tile++)
        {
            levels[tile] = level(tile % width, tile / width);
            heights[tile] = levels[tile] == 0 ? (byte)10 : (byte)(levels[tile] - 1);
        }

        return new MapData(new MapSettings(width, depth, 3), heights, new byte[count], levels,
            new byte[count], new byte[count], [], default);
    }
}
