using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Gives test vehicles destination lists through the player's commands (feature 023).</summary>
internal static class DestinationsKit
{
    /// <summary>
    /// The first vehicle gets <paramref name="stations"/> by edits, the others copy it; each then starts when
    /// <paramref name="start"/>. Returns the shared list id (the route), −1 without vehicles.
    /// </summary>
    public static int Give(Talt.Core.Simulation.GameSimulation simulation, Func<ISimulationCommand, CommandResult> run, FleetKind kind, int[] stations, int[] ids, bool start = true)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            var self = new VehicleRef(kind, ids[i]);
            if (i == 0)
            {
                foreach (var edit in EditDestinationsCommand.Append(Company.PlayerId, self, stations))
                {
                    Ok(run(edit));
                }
            }
            else
            {
                Ok(run(new CopyDestinationsCommand(Company.PlayerId, self, new VehicleRef(kind, ids[0]))));
            }

            if (start)
            {
                Ok(run(kind switch
                {
                    FleetKind.Road => new StartVehicleCommand(Company.PlayerId, ids[i], Start: true),
                    FleetKind.Train => new Talt.Core.Rails.StartTrainCommand(Company.PlayerId, ids[i], Start: true),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind)),
                }));
            }
        }

        return ids.Length == 0 ? -1 : VehicleDestinations.ListIdOf(simulation, new VehicleRef(kind, ids[0]));

        static void Ok(CommandResult result) => Assert.True(result.Succeeded, result.ReasonCode);
    }

    /// <summary>Clears the destinations of every vehicle.</summary>
    public static void Clear(Func<ISimulationCommand, CommandResult> run, FleetKind kind, params int[] ids)
    {
        foreach (var id in ids)
        {
            var result = run(new EditDestinationsCommand(Company.PlayerId, new VehicleRef(kind, id), DestinationEdit.Clear));
            Assert.True(result.Succeeded, result.ReasonCode);
        }
    }
}
