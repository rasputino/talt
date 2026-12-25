using System.Text.Json;
using Talt.Core.Simulation;

namespace Talt.Core.Construction;

/// <summary>
/// Clears a rectangle (data-model.md ConstructionAction.ClearAreaCommand, contracts/commands.md
/// <c>clearArea</c>): removes trees and demolishes the company's own construction, paying the removal costs:
/// roads, track and signals, station pieces and warehouses, road and rail depots, and terminals such as
/// canals, locks, docks and airports. Construction of other companies is left standing (shown as
/// problems in the preview), and town streets go only while the town allows it and its streets stay connected.
/// </summary>
public sealed record ClearAreaCommand(int CompanyId, int X0, int Z0, int X1, int Z1) : ConstructionCommand(CompanyId)
{
    public const string Type = "clearArea";

    public override string TypeName => Type;

    public TileRect Area => new(X0, Z0, X1, Z1);

    public override void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("x0", X0);
        writer.WriteNumber("z0", Z0);
        writer.WriteNumber("x1", X1);
        writer.WriteNumber("z1", Z1);
    }

    /// <summary>
    /// Keeps the registries that do not live in the tiles (station pieces, road and rail depots and terminals)
    /// in step with the demolished tiles, as their own removal actions do. Undo restores tiles but not those
    /// registries, so it is cleared whenever one of them changed.
    /// </summary>
    protected override void Committed(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var state = simulation.Construction!;
        var map = state.Map;
        var registriesChanged = false;
        foreach (var change in state.Plan.Changes)
        {
            var tile = change.Index;
            var x = tile % map.Width;
            var z = tile / map.Width;
            if (change.StopRemoved)
            {
                // A drive-through stop stands on a road tile, whose object does not tell that the stop went.
                state.Stations!.RemovePieceAt(x, z);
                registriesChanged = true;
                continue;
            }

            if (change.OldObject == change.NewObject)
            {
                continue;
            }

            switch (change.OldObject)
            {
                case TileObjectKind.Station:
                    if (state.Terminals.TryGetAt(tile, out _))
                    {
                        // A terminal owns its station part: removing the facility removes both.
                        state.Terminals.Remove(state, x, z);
                        registriesChanged = true;
                    }
                    else if (state.Stations?.HasPiece(tile) == true)
                    {
                        // A whole warehouse goes with its first tile; the rest find nothing left.
                        state.Stations.RemovePieceAt(x, z);
                        registriesChanged = true;
                    }

                    break;
                case TileObjectKind.Depot:
                    if (state.Depots is not null && state.Depots.TryGetAt(tile, out var depotId))
                    {
                        state.Depots.Remove(depotId);
                        registriesChanged = true;
                    }

                    break;
                case TileObjectKind.RailDepot:
                    var depot = state.RailDepots.IndexAtTile(tile);
                    if (depot >= 0)
                    {
                        state.RailDepots.Remove(state.RailDepots.IdAt(depot));
                        registriesChanged = true;
                    }

                    break;
            }
        }

        if (registriesChanged)
        {
            state.Undo.Clear();
        }
    }

    protected override void Plan(ConstructionState state, ConstructionPlanner planner, ConstructionPlan plan) =>
        planner.PlanClear(state, CompanyId, Area, plan);

    internal static ClearAreaCommand Read(JsonElement element) => new(
        element.GetProperty("companyId").GetInt32(),
        element.GetProperty("x0").GetInt32(),
        element.GetProperty("z0").GetInt32(),
        element.GetProperty("x1").GetInt32(),
        element.GetProperty("z1").GetInt32());
}
