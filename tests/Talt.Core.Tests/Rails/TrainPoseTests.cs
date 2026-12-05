using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Tests.Construction;

namespace Talt.Core.Tests.Rails;

/// <summary>Render poses of train parts (playtest 2026-12-01): locomotives lead after reversing, parts tilt on ramps.</summary>
public sealed class TrainPoseTests
{
    [Fact]
    public void AReversedTrainRunsItsLocomotiveRoundToTheFront()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        var a = kit.Station(10, 20, 0, 1, 5);
        var b = kit.Station(30, 20, 0, 1, 5);
        var id = kit.Train(kit.Depot(4, 20, Dir8.E), wagons: 3);
        kit.Line([a, b], id);
        var train = kit.Trains.Find(id)!;
        var poses = new TrainPartPose[8];
        var sawReversed = false;
        kit.Ticks(3000, each: () =>
        {
            if (sawReversed || (train.Flags & TrainBits.Reversed) == 0 || train.Mode == TrainMode.InDepot)
            {
                return;
            }

            sawReversed = true;
            var n = kit.Trains.CopyPoses(poses);
            Assert.Equal(4, n);
            Assert.Equal(train.Parts[0].Model, poses[0].Model);
            Assert.False(poses[0].Reversed, "the locomotive faces the way the train runs");
            Assert.Equal(train.Parts[3].Model, poses[1].Model);
            Assert.True(poses[1].Reversed);
        });

        Assert.True(sawReversed, kit.Describe());
    }

    [Theory]
    [InlineData(false, 0, 0, false)]
    [InlineData(true, 0, 0, false)] // Loco, wagon, wagon, wagon reversed: the loco still leads.
    [InlineData(true, 1, 3, true)]
    [InlineData(true, 3, 1, true)]
    public void PartsAreCountedFromTheHead(bool reversed, int place, int expected, bool backwards)
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        var train = kit.Trains.Find(kit.Train(kit.Depot(4, 20, Dir8.E), wagons: 3))!;
        if (reversed)
        {
            train.Flags |= TrainBits.Reversed;
        }

        var lead = kit.Trains.LeadingLocomotives(train);
        Assert.Equal(1, lead);
        Assert.Equal(expected, TrainSystem.PartAtPlace(train, place, lead, out var b));
        Assert.Equal(backwards, b);
    }

    [Fact]
    public void PartsTiltOnARamp()
    {
        var map = new TestMap();
        for (var x = 20; x < 64; x++)
        {
            for (var z = 0; z < 64; z++)
            {
                map.Height(x, z, 10 + Math.Min((x - 19) / 2, 4));
            }
        }

        var kit = new RailKit(map);
        kit.Path((5, 20), (60, 20));
        var a = kit.Station(6, 20, 0, 1, 3);
        var b = kit.Station(56, 20, 0, 1, 3);
        var id = kit.Train(kit.Depot(4, 20, Dir8.E), wagons: 2);
        kit.Line([a, b], id);
        var poses = new TrainPartPose[8];
        var tilted = false;
        var level = false;
        kit.Ticks(2000, each: () =>
        {
            var n = kit.Trains.CopyPoses(poses);
            for (var i = 0; i < n; i++)
            {
                tilted |= poses[i].Slope > 0f;
                level |= poses[i].Slope == 0f;
                // Never below the drawn track: on the ramp tile (20, 20), rising east from 10 to 11, the track is at
                // 10.5 + (x − 20.5); a part's centre sits at that height or above it.
                var p = poses[i].Position;
                if (p.X >= 20.1f && p.X <= 20.9f)
                {
                    Assert.True(p.Y >= 10f + (p.X - 20f) - 0.001f, $"part at x {p.X} y {p.Y}");
                }
            }
        });

        Assert.True(tilted, "a part climbing the ramp has a slope");
        Assert.True(level);
    }

    [Fact]
    public void PartsRideOverARailBridgeAtDeckHeight()
    {
        var map = new TestMap();
        for (var z = 0; z < 64; z++)
        {
            for (var x = 20; x <= 22; x++)
            {
                map.Water(x, z, 7, 9);
            }
        }

        var kit = new RailKit(map);
        kit.Path((5, 20), (19, 20));
        kit.Ok(new BuildRailBridgeCommand(Company.PlayerId, "normal", 19, 20, 23, 20));
        kit.Path((23, 20), (40, 20));
        var a = kit.Station(6, 20, 0, 1, 3);
        var b = kit.Station(36, 20, 0, 1, 3);
        var id = kit.Train(kit.Depot(4, 20, Dir8.E), wagons: 2);
        kit.Line([a, b], id);
        var poses = new TrainPartPose[8];
        var over = false;
        kit.Ticks(2500, each: () =>
        {
            var n = kit.Trains.CopyPoses(poses);
            for (var i = 0; i < n; i++)
            {
                var p = poses[i].Position;
                if (p.X > 20.1f && p.X < 22.9f)
                {
                    Assert.True(p.Y >= 10.95f, $"part at x {p.X} y {p.Y}");
                    over = true;
                }
            }
        });

        Assert.True(over, "the train should cross the bridge");
    }
}
