using Talt.Client.Rendering;
using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Rails;

namespace Talt.Client.Tests.Rendering;

/// <summary>Rail meshes on top of the terrain, GPU-free (playtest review, group D: ramps carry an earth embankment).</summary>
public class RailMesherTests
{
    private const int Size = 64;

    /// <summary>A flat map at height 10 whose tiles from column 30 on are one level higher.</summary>
    private static ConstructionState SlopedMap()
    {
        var count = Size * Size;
        var heights = new byte[count];
        for (var z = 0; z < Size; z++)
        {
            for (var x = 0; x < Size; x++)
            {
                heights[x + (z * Size)] = (byte)(x >= 30 ? 11 : 10);
            }
        }

        var flags = new byte[count];
        Array.Fill(flags, (byte)TileTraits.Buildable);
        var map = new MapData(new MapSettings(Size, Size, 1), heights, new byte[count], new byte[count], flags, new byte[count], [], default);
        return new ConstructionState(ConstructionRules.Default with { StartingBalance = 100_000_000 }, map);
    }

    /// <summary>Applies a plan to the state the way a command does (through the planner's plan).</summary>
    private static void Build(ConstructionState state, ConstructionCommand command)
    {
        var plan = new ConstructionPlan();
        Assert.True(command.Preview(state, new ConstructionPlanner(), plan).Succeeded);
        foreach (var change in plan.Changes)
        {
            if (change.RailChanged)
            {
                state.Rails.Set(change.Index, change.NewRail);
            }

            if (change.OldObject != change.NewObject || change.OldOwner != change.NewOwner)
            {
                state.Objects.Set(change.Index, change.NewObject, change.NewOwner);
            }
        }
    }

    [Fact]
    public void Ramp_HasAnEarthFillDownToTheGround()
    {
        var state = SlopedMap();
        Build(state, new BuildRailCommand(0, "normal", 20, 5, 40, 5));
        var mesher = new RailMesher(state.Rails, state.Map, state.RailRules);

        // The ramp is the lower tile before the step (column 29, height 10).
        mesher.BuildDetail(29, 5, 30, 6);
        var ramp = mesher.Vertices.ToArray();
        Assert.Contains(ramp, v => MathF.Abs(v.Position.Y - 10f) < 0.001f); // The fill reaches the ground...
        Assert.Contains(ramp, v => v.Position.Y > 10.9f); // ...and climbs to the higher level.

        // A flat tile draws only the bed just above the terrain, so the fill was not drawn everywhere.
        mesher.BuildDetail(20, 5, 21, 6);
        Assert.All(mesher.Vertices.ToArray(), v => Assert.True(v.Position.Y > 10.05f));
    }

    [Theory]
    [InlineData(10, 18)]
    [InlineData(18, 10)]
    public void Bridge_RisesOneStepAtTheEndsAndStaysLevelOnTheDeck(int fromX, int toX)
    {
        var state = SlopedMap();
        Build(state, new BuildRailCommand(0, "normal", 2, 5, 10, 5));
        Build(state, new BuildRailCommand(0, "normal", 18, 5, 26, 5));
        Build(state, new BuildRailBridgeCommand(0, "normal", fromX, 5, toX, 5));
        var mesher = new RailMesher(state.Rails, state.Map, state.RailRules);

        mesher.BuildDetail(0, 0, 32, 32);
        var vertices = mesher.Vertices.ToArray();

        // The deck and its rails sit one step (plus the drawing lift) above the end tiles.
        Assert.Contains(vertices, v => v.Position.Y > 11.0f && v.Position.Y < 11.2f);

        // Both approach ramps come down to the ground at the outer edges of the end tiles.
        Assert.Contains(vertices, v => v.Position.X <= 10.01f && MathF.Abs(v.Position.Y - 10.07f) < 0.001f);
        Assert.Contains(vertices, v => v.Position.X >= 18.99f && MathF.Abs(v.Position.Y - 10.07f) < 0.001f);
    }

    [Fact]
    public void FlatTrack_LiesJustAboveTheTerrain()
    {
        var state = SlopedMap();
        Build(state, new BuildRailCommand(0, "normal", 5, 5, 20, 5));
        var mesher = new RailMesher(state.Rails, state.Map, state.RailRules);

        mesher.BuildDetail(0, 0, 32, 32);

        Assert.True(mesher.VertexCount > 0);
        Assert.Equal(0, mesher.VertexCount % 3);
        Assert.All(mesher.Vertices.ToArray(), v => Assert.InRange(v.Position.Y, 10f, 10.2f));
        Assert.InRange(mesher.Min.X, 5f, 5.5f);
        Assert.InRange(mesher.Max.X, 20.5f, 21f);
    }
}
