using Talt.Client.Localization;
using Talt.Core.Rails;
using Talt.Core.Vehicles;

namespace Talt.Client.Tests;

/// <summary>Start/stop messages say which one happened (playtest 2026-12-01), in both languages.</summary>
public sealed class CommandMessageTests
{
    [Theory]
    [InlineData(true, "command.startTrain.started")]
    [InlineData(false, "command.startTrain.stopped")]
    public void TrainStartAndStopHaveTheirOwnMessage(bool start, string key) =>
        Assert.Equal(key, GameSession.AppliedKey(new StartTrainCommand(0, 1, start)));

    [Theory]
    [InlineData(true, "command.startVehicle.started")]
    [InlineData(false, "command.startVehicle.stopped")]
    public void VehicleStartAndStopHaveTheirOwnMessage(bool start, string key) =>
        Assert.Equal(key, GameSession.AppliedKey(new StartVehicleCommand(0, 1, start)));

    [Fact]
    public void OtherCommandsKeepTheirTypeKey() =>
        Assert.Equal("command.sendTrainToDepot", GameSession.AppliedKey(new SendTrainToDepotCommand(0, 1)));

    [Fact]
    public void ANewLineGoesOnlyToATrainWithoutOne()
    {
        Assert.Equal(-1, Talt.Client.Screens.InGameScreen.NewLineTrain(null, 4));
        Assert.Equal(-1, Talt.Client.Screens.InGameScreen.NewLineTrain(null, -1));
    }
}
