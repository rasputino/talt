using System.Numerics;
using Talt.Client.Rendering;
using Talt.Client.Ui;
using Talt.Core.Construction;
using Talt.Core.Maps;

namespace Talt.Client.Construction;

/// <summary>
/// Turns a construction plan into the ghost preview (US1, research R12): a thin translucent slab on each
/// affected tile at its height after the action, green when the action is allowed, red where it is
/// blocked (or everywhere when the whole action is refused, for example for money), orange where the
/// action leaves a tile out, and a neutral colour on the rest of the dragged area so its whole extent is
/// visible (hand test 2026-11-23). Reuses its buffers.
/// </summary>
internal sealed class PreviewBoxes
{
    private const float Thickness = 0.12f;
    private const float Inset = 0.04f;

    /// <summary>Above this many tiles the unchanged part of the area is not drawn tile by tile.</summary>
    public const int MaxAreaTiles = 16_384;

    private readonly TileSet _marked = new(1024);
    private readonly TileSet _catchment = new(1024);
    private BoxInstance[] _boxes = new BoxInstance[1024];
    private int _count;

    public ReadOnlySpan<BoxInstance> Boxes => _boxes.AsSpan(0, _count);

    public void Clear() => _count = 0;

    /// <param name="removes">
    /// A removal action (feature 007 hand test, 2026-11-24): only the tiles that lose something are marked, so
    /// the preview shows exactly what disappears and not the neighbours that only lose a link.
    /// </param>
    /// <param name="path">
    /// A road or rail tool (play-test review): the planned path is filled in the path blue and outlined in
    /// dark, so it reads over grass as clearly as a station catchment does over snow.
    /// </param>
    public void Build(ConstructionPlan plan, bool allowed, MapData map, Theme theme, bool removes = false, bool path = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(theme);
        _count = 0;
        var valid = Linear(removes ? theme.PreviewRemove : path ? theme.PathFill : theme.PreviewValid);
        var invalid = Linear(theme.PreviewInvalid);
        var skipped = Linear(theme.PreviewSkipped);
        var neutral = Linear(theme.PreviewArea);
        var width = map.Width;
        _marked.Clear();
        foreach (var change in plan.Changes)
        {
            var i = change.Index;
            if (removes && allowed && !Loses(change))
            {
                continue; // Keeps its piece (only a link goes away).
            }

            _marked.Add(i, out _);
            Add(i % width, i / width, Math.Max(change.NewHeight, map.WaterLevels[i]), allowed ? valid : invalid);
        }

        foreach (var problem in plan.Problems)
        {
            var i = problem.Index;
            _marked.Add(i, out _);
            Add(i % width, i / width, map.SurfaceHeightAt(i % width, i / width), problem.Blocking ? invalid : skipped);
        }

        if (path && !removes)
        {
            OutlinePath(plan, map, theme);
        }

        // The rest of the area: neutral, or red when the whole action is refused with nothing
        // tile-specific to show (for example nothing to do).
        var rest = _count == 0 && !allowed ? invalid : neutral;
        if (plan.HasArea && plan.Area.TileCount <= MaxAreaTiles)
        {
            var area = plan.Area;
            for (var z = area.Z0; z <= area.Z1; z++)
            {
                for (var x = area.X0; x <= area.X1; x++)
                {
                    if (_marked.Find(map.Index(x, z)) < 0)
                    {
                        Add(x, z, map.SurfaceHeightAt(x, z), rest);
                    }
                }
            }
        }

        if (_count == 0 && plan.HasArea && !allowed)
        {
            // Larger than drawn tile by tile (only possible when refused as too large): one box for the area.
            var area = plan.Area;
            var height = map.SurfaceHeightAt(area.X0, area.Z0);
            Grow(1);
            _boxes[_count++] = BoxInstance.Create(
                new Vector3(area.X0 + Inset, height, area.Z0 + Inset),
                new Vector3(area.X1 + 1 - Inset, height + Thickness, area.Z1 + 1 - Inset),
                invalid);
        }
    }

    /// <summary>
    /// Adds a station's catchment (feature 010, FR-011): a thin slab in the catchment colour on every tile
    /// not already marked by the plan, with a dark edge around its border so it reads on snow and other
    /// white ground (play-test review).
    /// </summary>
    public void AppendArea(IReadOnlyList<int> tiles, MapData map, Theme theme)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(theme);
        var fill = Linear(theme.CatchmentFill);
        var edge = Linear(theme.CatchmentEdge);
        var width = map.Width;
        _catchment.Clear();
        for (var i = 0; i < tiles.Count; i++)
        {
            _catchment.Add(tiles[i], out _);
        }

        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            var x = tile % width;
            var z = tile / width;
            var height = map.SurfaceHeightAt(x, z);
            if (_marked.Find(tile) < 0)
            {
                Add(x, z, height, fill);
            }

            // The catchment's border: a dark strip along each side that leaves the set, so the shape is
            // clear over any ground colour (snow, sand, grass).
            if (z == 0 || _catchment.Find(tile - width) < 0)
            {
                AddEdge(x, z, x + 1, z, height, edge);
            }

            if (x == 0 || _catchment.Find(tile - 1) < 0)
            {
                AddEdge(x, z, x, z + 1, height, edge);
            }

            if (z == map.Depth - 1 || _catchment.Find(tile + width) < 0)
            {
                AddEdge(x, z + 1, x + 1, z + 1, height, edge);
            }

            if (x == width - 1 || _catchment.Find(tile + 1) < 0)
            {
                AddEdge(x + 1, z, x + 1, z + 1, height, edge);
            }
        }
    }

    /// <summary>A thin dark strip along one side of a tile, slightly above the catchment slab.</summary>
    private void AddEdge(int x0, int z0, int x1, int z1, int height, Vector4 color)
    {
        const float Edge = 0.12f;
        var minX = x0 == x1 ? x0 - (Edge / 2) : x0;
        var maxX = x0 == x1 ? x0 + (Edge / 2) : x1;
        var minZ = z0 == z1 ? z0 - (Edge / 2) : z0;
        var maxZ = z0 == z1 ? z0 + (Edge / 2) : z1;
        Grow(_count + 1);
        _boxes[_count++] = BoxInstance.Create(
            new Vector3(minX, height - 0.02f, minZ),
            new Vector3(maxX, height + (Thickness * 1.4f), maxZ),
            color);
    }

    /// <summary>The dark outline of a planned road or rail path: every side that leaves the marked tiles.</summary>
    private void OutlinePath(ConstructionPlan plan, MapData map, Theme theme)
    {
        var edge = Linear(theme.PathEdge);
        var width = map.Width;
        foreach (var change in plan.Changes)
        {
            var i = change.Index;
            var x = i % width;
            var z = i / width;
            var height = Math.Max(change.NewHeight, map.WaterLevels[i]);
            if (z == 0 || _marked.Find(i - width) < 0)
            {
                AddEdge(x, z, x + 1, z, height, edge);
            }

            if (x == 0 || _marked.Find(i - 1) < 0)
            {
                AddEdge(x, z, x, z + 1, height, edge);
            }

            if (z == map.Depth - 1 || _marked.Find(i + width) < 0)
            {
                AddEdge(x, z + 1, x + 1, z + 1, height, edge);
            }

            if (x == width - 1 || _marked.Find(i + 1) < 0)
            {
                AddEdge(x + 1, z, x + 1, z + 1, height, edge);
            }
        }
    }

    /// <summary>
    /// True when the action takes something away from the tile: its object, a tree, its road, its track or the stop on it.
    /// A neighbour that only loses a link keeps its piece and is not marked as removed.
    /// </summary>
    private static bool Loses(in TileChange change) =>
        change.StopRemoved
        || change.OldObject != change.NewObject
        || (change.OldRoad.HasRoad && !change.NewRoad.HasRoad)
        || (change.OldRail.HasRail && !change.NewRail.HasRail)
        || (change.OldScenery != Scenery.None && change.NewScenery == Scenery.None);

    private void Add(int x, int z, int height, Vector4 color)
    {
        Grow(_count + 1);
        _boxes[_count++] = BoxInstance.Create(
            new Vector3(x + Inset, height - 0.02f, z + Inset),
            new Vector3(x + 1 - Inset, height + Thickness, z + 1 - Inset),
            color);
    }

    private void Grow(int needed)
    {
        if (needed > _boxes.Length)
        {
            Array.Resize(ref _boxes, Math.Max(needed, _boxes.Length * 2));
        }
    }

    private static Vector4 Linear(UiColor color)
    {
        static float Channel(byte value)
        {
            var c = value / 255f;
            return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        return new Vector4(Channel(color.R), Channel(color.G), Channel(color.B), color.A / 255f);
    }
}
