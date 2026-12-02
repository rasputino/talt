using Talt.Core.Intermodal;
using Talt.Core.Rails;
using Talt.Core.Vehicles;

namespace Talt.Core.Simulation;

public sealed partial class GameSimulation
{
    /// <summary>
    /// Recounts every destination list's vehicles in service (started and not in a depot, stopped or broken down) for
    /// automatic spacing (research R7). Runs once a day in the sequential day phase, in slot order.
    /// </summary>
    internal void RecountInService()
    {
        if (RoadVehicles is not { } road)
        {
            return;
        }

        var lists = road.Lists;
        if (lists.Count == 0)
        {
            return;
        }

        lists.BeginInServiceRecount();
        for (var slot = 0; slot < road.Count; slot++)
        {
            if (road.InServiceAt(slot))
            {
                lists.CountInService(road.ListAt(slot));
            }
        }

        if (Trains is { } trains)
        {
            for (var slot = 0; slot < trains.Count; slot++)
            {
                var train = trains.TrainAt(slot);
                if (train.Mode != TrainMode.InDepot && (train.Flags & TrainBits.Started) != 0 && !train.IsBrokenDown)
                {
                    lists.CountInService(train.ListId);
                }
            }
        }

        if (Intermodal is { } fleet)
        {
            for (var slot = 0; slot < fleet.Count; slot++)
            {
                var v = fleet.At(slot);
                if (v.Phase is not (IntermodalPhase.Parked or IntermodalPhase.NoRoute))
                {
                    lists.CountInService(v.ListId);
                }
            }
        }
    }

    /// <summary>
    /// After every section of a save was read: drops the pre-023 line table and checks the reference counts against
    /// the vehicles (contracts/save-sections.md); null when consistent, otherwise the problem.
    /// </summary>
    internal string? FinishDestinationListLoad()
    {
        if (RoadVehicles is not { } road)
        {
            return null;
        }

        var lists = road.Lists;
        var migrated = lists.MigratingLegacy;
        lists.EndLegacy();
        var holders = new int[lists.NextId];
        for (var slot = 0; slot < road.Count; slot++)
        {
            Hold(holders, road.ListAt(slot));
        }

        if (Trains is { } trains)
        {
            for (var slot = 0; slot < trains.Count; slot++)
            {
                Hold(holders, trains.TrainAt(slot).ListId);
            }
        }

        if (Intermodal is { } fleet)
        {
            for (var slot = 0; slot < fleet.Count; slot++)
            {
                Hold(holders, fleet.At(slot).ListId);
            }
        }

        var problem = lists.Verify(holders);
        if (problem is null && migrated)
        {
            RecountInService();
        }

        return problem;

        static void Hold(int[] holders, int id)
        {
            if ((uint)id < (uint)holders.Length)
            {
                holders[id]++;
            }
            else if (id >= 0)
            {
                throw new Saves.SaveFormatException($"A vehicle holds the unknown destination list {id}.");
            }
        }
    }
}
