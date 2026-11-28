using Talt.Core.Construction;
using Talt.Core.Finance;

namespace Talt.Core.Simulation;

public sealed partial class GameSimulation
{
    /// <summary>Recent dated news and lifetime milestones of the player's company.</summary>
    public NewsHistory? News { get; private set; }

    private void InitializeNews()
    {
        if (Construction is null || RoadVehicles is null || Trains is null)
        {
            return;
        }

        var news = News = new NewsHistory();
        Industries.LifecycleNews = (id, nameKey, opened) => news.IndustryChanged(Date.DayNumber, id, nameKey, opened);
        RoadVehicles.StationArrival = (owner, station) => OnStationArrival(owner, station, rail: false);
        Trains.StationArrival = (owner, station) => OnStationArrival(owner, station, rail: true);
        Events.OnMonthEnded(simulation =>
        {
            var ledger = simulation.Construction!.Player.Ledger!;
            long units = 0;
            for (var i = 0; i < simulation.Content.CargoCount; i++)
            {
                units = Money.Add(units, ledger.MonthDelivered(1, i));
            }

            simulation.News!.MonthlyDeliveries(simulation.Date.DayNumber, units);
        });
        Events.OnYearEnded(simulation =>
        {
            var date = simulation.Date;
            var roadModels = simulation.RoadVehicles!.Rules.Models;
            for (var i = 0; i < roadModels.Count; i++)
            {
                if (roadModels[i].FirstYear == date.Year)
                {
                    simulation.News!.ModelReleased(date.DayNumber, roadModels[i].NameKey);
                }
            }

            var railModels = simulation.Trains!.Rules.Models;
            for (var i = 0; i < railModels.Count; i++)
            {
                if (railModels[i].FirstYear == date.Year)
                {
                    simulation.News!.ModelReleased(date.DayNumber, railModels[i].NameKey);
                }
            }

            foreach (var model in simulation.Construction!.Terminals.Rules.Models)
            {
                if (model.Introduced == date.Year)
                {
                    simulation.News!.ModelReleased(date.DayNumber, model.NameKey);
                }
            }
        });
    }

    private void OnStationArrival(int owner, int station, bool rail)
    {
        if (owner == Company.PlayerId)
        {
            News!.FirstArrival(Date.DayNumber, station, rail);
            // Only the player's first service arrival matters, regardless of transport mode.
            RoadVehicles!.StationArrival = null;
            Trains!.StationArrival = null;
        }
    }
}
