using Talt.Core.Commands;

namespace Talt.Client.Tests.Saves;

/// <summary>Unsaved-progress detection after a save or load (feature 014, FR-006).</summary>
public class GameSessionSaveTests
{
    [Fact]
    public void Commands_queued_before_the_save_are_part_of_the_save()
    {
        var game = GameSetup.Create(new NewGameOptions(ChunksPerSide: 2, VehicleCount: 0));
        var session = new GameSession(game, new SessionOptions(), fastForwardUnlocked: false);
        session.Submit(new RemoveVehicleCommand(999));
        Assert.True(session.HasUnsavedProgress);

        session.MarkSaved(session.Simulation.CurrentTick);
        Assert.False(session.HasUnsavedProgress);

        session.Submit(new RemoveVehicleCommand(998));
        Assert.True(session.HasUnsavedProgress);
    }
}
