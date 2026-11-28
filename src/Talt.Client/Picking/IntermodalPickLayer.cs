using System.Numerics;
using Talt.Core.Voxels;

namespace Talt.Client.Picking;

/// <summary>Tests the same interpolated world poses used to draw ships and aircraft.</summary>
internal sealed class IntermodalPickLayer : IPickLayer
{
    public int Priority => 100;

    internal static (Vector3 Min, Vector3 Max) Bounds(GameSession session, IntermodalPose pose)
    {
        var extents = session.IntermodalExtents(pose);
        var sin = Math.Abs(MathF.Sin(pose.Yaw));
        var cos = Math.Abs(MathF.Cos(pose.Yaw));
        var radius = new Vector3(extents.X * cos + extents.Z * sin, 0, extents.X * sin + extents.Z * cos);
        return (pose.Position - radius, pose.Position + radius + new Vector3(0, extents.Y, 0));
    }

    public bool TryPick(in Ray ray, PickContext context, out PickResult result)
    {
        result = PickResult.None;
        if (context.Session is not { } session)
        {
            return false;
        }

        foreach (var pose in session.IntermodalPoses)
        {
            var (min, max) = Bounds(session, pose);
            if (TerrainPickLayer.ClipToBox(ray, min, max, out var hit, out _) && hit < result.Distance)
            {
                result = new(PickKind.IntermodalVehicle, (int)pose.Position.X, (int)pose.Position.Z, (int)pose.Position.Y,
                    VoxelMaterial.Air, pose.Id, -1, min, max, hit);
            }
        }

        return result.Kind != PickKind.None;
    }
}
