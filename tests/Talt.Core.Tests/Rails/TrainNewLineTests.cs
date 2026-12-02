using System.Text.Json;
using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Rails;

/// <summary>
/// The train window's new-line button (playtest 2026-12-01): the new line is assigned to the train, which then leaves
/// its depot. Before, the line was only created and the started train waited in the depot with no orders.
/// </summary>
public sealed class TrainNewLineTests
{
    [Fact]
    public void ANewLineForATrainAssignsItAndTheTrainLeavesTheDepot()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        var a = kit.Station(10, 20, 0, 1, 5);
        var b = kit.Station(30, 20, 0, 1, 5);
        var depot = kit.Depot(4, 20, Dir8.E);
        var id = kit.Train(depot, wagons: 2);

        kit.Ok(new CreateLineCommand(Company.PlayerId, [a, b], TrainId: id));
        var train = kit.Trains.Find(id)!;
        Assert.True(train.Line >= 0);
        kit.Ticks(200);
        Assert.NotEqual(TrainMode.InDepot, train.Mode);
        Assert.True(train.Speed > 0 || train.Mode == TrainMode.Loading, kit.Describe());
    }

    [Fact]
    public void ANewLineRefusesSomeoneElsesTrainOrTwoVehicles()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        var a = kit.Station(10, 20, 0, 1, 5);
        Assert.False(kit.Run(new CreateLineCommand(Company.PlayerId, [a], TrainId: 999)).Succeeded);
        var id = kit.Train(kit.Depot(4, 20, Dir8.E));
        Assert.False(kit.Run(new CreateLineCommand(Company.PlayerId, [a], VehicleId: 0, TrainId: id)).Succeeded);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void TheTrainIdIsWrittenOnlyWhenSet(int trainId)
    {
        var original = new CreateLineCommand(1, [11, 17], TrainId: trainId);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            CommandSerializer.Write(writer, original);
        }

        stream.Position = 0;
        using var document = JsonDocument.Parse(stream);
        Assert.Equal(trainId >= 0, document.RootElement.TryGetProperty("trainId", out _));
        Assert.Equal(original, CommandSerializer.Read(document.RootElement));
    }

    [Fact]
    public void StartingATrainWithNoLineIsRefusedWithAReason()
    {
        var kit = new RailKit();
        Assert.True(kit.Track(5, 20, 40, 20).Succeeded, kit.Last.ReasonCode);
        var a = kit.Station(10, 20, 0, 1, 5);
        var b = kit.Station(30, 20, 0, 1, 5);
        var id = kit.Train(kit.Depot(4, 20, Dir8.E));
        Assert.Equal(ConstructionReasons.NoOrders, kit.Run(new StartTrainCommand(Company.PlayerId, id, true)).ReasonCode);
        Assert.True(kit.Run(new StartTrainCommand(Company.PlayerId, id, false)).Succeeded, "stopping is always allowed");
        kit.Line([a, b], id);
        Assert.True(kit.Run(new StartTrainCommand(Company.PlayerId, id, true)).Succeeded, kit.Last.ReasonCode);
    }
}
