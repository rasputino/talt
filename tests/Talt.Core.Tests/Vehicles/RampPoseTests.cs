using Talt.Core.Simulation;
using Talt.Core.Tests.Construction;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Road vehicle poses follow the road's ramps instead of stepping up a whole tile height at once.</summary>
public class RampPoseTests
{
    [Fact]
    public void Bus_CrossingAHill_ClimbsSmoothlyAlongTheRamps()
    {
        // The corridor road on z = 20 crosses a ridge rising one step per tile from x = 32 to x = 36 and back to x = 40,
        // away from the depot at x = 28.
        var hill = new TestMap();
        for (var z = 0; z < 64; z++)
        {
            for (var x = 33; x <= 39; x++)
            {
                hill.Height(x, z, 10 + (4 - Math.Abs(x - 36)));
            }
        }

        var kit = VehicleKit.On(hill);
        var (west, east, depot) = kit.Corridor();
        var bus = kit.Buy(depot);
        kit.Line([west, east], bus);

        var map = kit.State.Map;
        var poses = new VehiclePose[1];
        var heights = new float[1];
        var flags = new byte[1];
        float? previous = null;
        var maxStep = 0f;
        var top = 0f;
        for (var tick = 0; tick < 60 * 40; tick++)
        {
            kit.Ticks(1);
            kit.Vehicles.CopyPoses(poses, heights, flags, parallel: false);
            if ((flags[0] & RoadVehicleSystem.PoseVisible) == 0)
            {
                previous = null;
                continue;
            }

            // What the client draws: the pose height when given, otherwise the ground of the tile under the vehicle.
            var p = poses[0].Position;
            var height = (flags[0] & RoadVehicleSystem.PoseHeight) != 0
                ? heights[0]
                : map.Heights[map.Index((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y))];
            if (previous is { } last)
            {
                maxStep = Math.Max(maxStep, Math.Abs(height - last));
            }

            top = Math.Max(top, height);
            previous = height;
        }

        Assert.Equal(14f, top);
        Assert.True(maxStep < 0.5f, $"the pose height jumped by {maxStep} in one tick");
    }
}
