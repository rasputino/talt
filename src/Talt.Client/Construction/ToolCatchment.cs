using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Stations;

namespace Talt.Client.Construction;

/// <summary>
/// The catchment a station tool's placement would cover (feature 010, FR-011; feature 021 for docks and
/// airports), so the client can draw it while the player moves the cursor. Moved out of the screen so the
/// tool-to-piece choice is unit-tested without a GPU.
/// </summary>
internal static class ToolCatchment
{
    /// <summary>
    /// Fills <paramref name="into"/> with the station tool's catchment and its received and accepted cargo.
    /// Returns false for a tool or plan without a catchment (roads, depots, canals and locks).
    /// </summary>
    public static bool TryPreview(ConstructionTool? tool, ConstructionState state, StationRegistry? stations,
        ConstructionPlan plan, CatchmentPreview into)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(into);
        if (tool is null || stations is null || !plan.HasArea)
        {
            return false;
        }

        var area = plan.Area;
        if (tool == ConstructionTool.RailStation)
        {
            // Feature 015: the catchment of the whole platform rectangle.
            var type = stations.Rules.FindPiece(StationPieceKind.Rail, StationPieceForm.Platform);
            stations.PreviewArea(state.Player.Id, type, area.X0, area.Z0, area.X1, area.Z1, into);
            return true;
        }

        if (tool is { IsStationTerminal: true } terminal)
        {
            // Feature 021: a dock or airport is a station too, with the catchment of its whole footprint.
            var kind = terminal.TerminalType == TerminalKind.Dock ? StationPieceKind.Dock : StationPieceKind.Airport;
            var type = stations.Rules.FindPiece(kind, StationPieceForm.Terminal);
            stations.PreviewTerminal(type, area.X0, area.Z0, area.X1, area.Z1, into);
            return true;
        }

        if (tool is { IsStation: true, Removes: false })
        {
            // Feature 010: the piece a stop would build (or the chosen warehouse size) and what it would cover.
            var warehouse = tool == ConstructionTool.Warehouse;
            var kind = tool == ConstructionTool.BusStop ? StationPieceKind.Bus : StationPieceKind.Truck;
            var type = warehouse
                ? StationToolOptions.SizeIndex(stations.Rules)
                : StationPlanner.ChoosePiece(state, kind, area.X0, area.Z0);
            stations.PreviewCatchment(state.Player.Id, warehouse, type, area.X0, area.Z0, into);
            return true;
        }

        return false;
    }
}
