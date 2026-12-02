using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Tests.Saves;

namespace Talt.Core.Tests.Rails;

/// <summary>Sharp 90° corners (playtest 2026-11-30): building, signals, train speed, saves and determinism.</summary>
public sealed class SharpCornerTests
{
    /// <summary>
    /// The playtest case: one track ends at (10, 10) heading south, another starts two tiles east at (12, 10) heading
    /// east. With 45° turns only they cannot be joined.
    /// </summary>
    private static RailKit TwoCloseEnds()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(10, 2, 10, 10).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Track(12, 10, 20, 10).Succeeded, kit.Last.ReasonCode);
        return kit;
    }

    private static RailRules RulesWithCorners(bool allowed) => RailRules.FromJson(
        RailRules.ReadResource().Replace("\"allowed\": true", $"\"allowed\": {(allowed ? "true" : "false")}", StringComparison.Ordinal),
        Content.GameContent.Default);

    [Fact]
    public void CornerShapeRules()
    {
        var corner = (byte)(Dir8.Bit(Dir8.N) | Dir8.Bit(Dir8.E));
        Assert.True(RailGeometry.IsCorner(corner));
        Assert.True(RailGeometry.IsValidShape(corner));
        Assert.False(RailGeometry.IsSmoothShape(corner));
        Assert.Equal(Dir8.Bit(Dir8.E), RailGeometry.Exits(corner, Dir8.S));
        Assert.Equal(Dir8.Bit(Dir8.N), RailGeometry.Exits(corner, Dir8.W));
        Assert.True(RailGeometry.IsCorner((byte)(Dir8.Bit(Dir8.NE) | Dir8.Bit(Dir8.SE))));
        // A corner is never a switch: a third link makes the turn a kink again.
        Assert.False(RailGeometry.IsValidShape((byte)(corner | Dir8.Bit(Dir8.S))));
        // Junction tiles keep their 45° rule (NE and SE 90° apart on a four-link tile do not connect).
        var junction = (byte)(Dir8.Bit(Dir8.N) | Dir8.Bit(Dir8.S) | Dir8.Bit(Dir8.NE) | Dir8.Bit(Dir8.SW));
        Assert.Equal(0, RailGeometry.Exits(junction, Dir8.SW) & Dir8.Bit(Dir8.SE));
    }

    [Fact]
    public void CloseTrackEndsAreJoinedWithACorner()
    {
        var kit = TwoCloseEnds();
        var result = kit.Track(10, 10, 12, 10);
        Assert.True(result.Succeeded, $"{result.ReasonCode}{Environment.NewLine}{kit.Dump(6, 6, 16, 14)}");
        Assert.Null(kit.Rails.Validate());
        var corners = 0;
        for (var tile = 0; tile < kit.Rails.Width * kit.Rails.Depth; tile++)
        {
            corners += RailGeometry.IsCorner(kit.Rails.LinksAt(tile)) ? 1 : 0;
        }

        Assert.Equal(1, corners);
    }

    [Fact]
    public void RealisticModeRefusesCorners()
    {
        var kit = TwoCloseEnds();
        kit.State.RailRules = RulesWithCorners(false);
        Assert.False(kit.Track(10, 10, 12, 10).Succeeded);
        Assert.False(RailGeometry.IsCorner(kit.Rails.LinksAt(kit.Tile(10, 10))));
        Assert.True(RulesWithCorners(true).SharpCornersAllowed);
        Assert.True(RailRules.Default.SharpCornersAllowed);
    }

    [Fact]
    public void GentleCurvesArePreferredWhenThereIsRoom()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(10, 10, 20, 10).Succeeded);
        Assert.True(kit.Track(20, 10, 20, 0).Succeeded, kit.Last.ReasonCode);
        for (var tile = 0; tile < kit.Rails.Width * kit.Rails.Depth; tile++)
        {
            Assert.False(RailGeometry.IsCorner(kit.Rails.LinksAt(tile)), kit.Dump(8, 0, 26, 12));
        }
    }

    [Fact]
    public void SignalsAreRefusedOnCorners()
    {
        var kit = TwoCloseEnds();
        Assert.True(kit.Track(10, 10, 12, 10).Succeeded);
        var corner = kit.Tile(10, 10);
        Assert.True(RailGeometry.IsCorner(kit.Rails.LinksAt(corner)));
        var result = kit.Signal(10, 10, SignalKind.Block, RailSignal.FaceLow | RailSignal.FaceHigh);
        Assert.False(result.Succeeded);
        Assert.Equal(0, kit.Rails.SignalAt(corner));
    }

    [Fact]
    public void InvalidCornerRulesNameTheField()
    {
        var json = RailRules.ReadResource().Replace("\"speedKmh\": 40 }", "\"speedKmh\": 0 }", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidDataException>(() => RailRules.FromJson(json, Content.GameContent.Default));
        Assert.Contains("sharpCorners.speedKmh", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Track x 5–40 on z 20 turning north at a corner on (40, 20) up to (40, 2); station A at x 10–14, station B at
    /// z 3–7 on x 40; a depot at x 4 facing east.
    /// </summary>
    private static (RailKit Kit, int A, int B, int Depot, int Corner) CornerLine()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Track(40, 2, 40, 19).Succeeded, kit.Last.ReasonCode);
        Assert.True(kit.Track(40, 20, 40, 19).Succeeded, kit.Last.ReasonCode);
        var corner = kit.Tile(40, 20);
        Assert.True(RailGeometry.IsCorner(kit.Rails.LinksAt(corner)), kit.Dump(36, 16, 44, 22));
        var a = kit.Station(10, 20, 0, 1, 5);
        var b = kit.Station(40, 3, 1, 1, 5);
        var depot = kit.Depot(4, 20, Dir8.E);
        return (kit, a, b, depot, corner);
    }

    [Fact]
    public void TrainSlowsThroughACornerAndSpeedsUpAfter()
    {
        var (kit, a, b, depot, corner) = CornerLine();
        var id = kit.Train(depot, wagons: 2);
        kit.Line([a, b], id);
        var train = kit.Trains.Find(id)!;
        var rules = kit.Trains.Rules;
        var cornerLimit = (long)rules.SpeedFromKmh(rules.SharpCornerSpeedKmh) * RailRules.SpeedScale;
        long fastestBefore = 0, fastestOnCorner = 0, fastestAfter = 0;
        var passed = false;
        var visitedB = false;
        kit.Ticks(4000, each: () =>
        {
            if (train.Mode == TrainMode.Loading && train.TargetId == b)
            {
                visitedB = true;
            }

            if (visitedB || train.Mode != TrainMode.Running || train.StepCount == 0)
            {
                return;
            }

            var from = train.StepFrom(train.HeadStep);
            var z = from / kit.Rails.Width;
            var x = from % kit.Rails.Width;
            if (from == corner)
            {
                passed = true;
                fastestOnCorner = Math.Max(fastestOnCorner, train.Speed);
            }
            else if (!passed && x > 16 && x < 34)
            {
                fastestBefore = Math.Max(fastestBefore, train.Speed);
            }
            else if (passed && x == 40 && z < 18 && z > 9)
            {
                fastestAfter = Math.Max(fastestAfter, train.Speed);
            }
        });

        Assert.True(visitedB, kit.Describe());
        Assert.True(passed);
        Assert.True(fastestOnCorner <= cornerLimit + rules.Braking, $"corner {fastestOnCorner} limit {cornerLimit}");
        Assert.True(fastestBefore > cornerLimit * 3 / 2, $"before {fastestBefore} limit {cornerLimit}");
        Assert.True(fastestAfter > cornerLimit * 5 / 4, $"after {fastestAfter} limit {cornerLimit}");
    }

    [Fact]
    public void CornersSurviveASaveAndContinueIdentically()
    {
        var (kit, a, b, depot, corner) = CornerLine();
        var id = kit.Train(depot, wagons: 2);
        kit.Line([a, b], id);
        kit.Ticks(300);
        // RailKit games use the test map's construction rules, which a save does not carry: pass them on load.
        var result = Talt.Core.Saves.SaveGame.Load(new MemoryStream(RoundTrip.SaveBytes(kit.Simulation)), new Talt.Core.Saves.SaveLoadOptions(Rules: kit.State.Rules));
        Assert.True(result.Status == Talt.Core.Saves.SaveLoadStatus.Loaded, result.Problem);
        var loaded = result.Simulation!;
        Assert.Equal(kit.Rails.LinksAt(corner), loaded.Construction!.Rails.LinksAt(corner));
        Assert.Null(loaded.Construction.Rails.Validate());
        RoundTrip.AssertContinuesIdentically(kit.Simulation, loaded, 1500);
    }

    [Fact]
    public void ParallelAndSequentialTicksAreIdenticalThroughCorners()
    {
        var fingerprints = new List<ulong>[2];
        for (var run = 0; run < 2; run++)
        {
            var (kit, a, b, depot, _) = CornerLine();
            var trains = new int[3];
            for (var i = 0; i < trains.Length; i++)
            {
                trains[i] = kit.Train(depot, wagons: 1);
            }

            kit.Line([a, b], trains);
            fingerprints[run] = [];
            for (var k = 0; k < 8; k++)
            {
                kit.Ticks(400, parallel: run == 0);
                fingerprints[run].Add(kit.Simulation.ComputeFingerprint());
            }
        }

        Assert.Equal(fingerprints[0], fingerprints[1]);
    }
}
