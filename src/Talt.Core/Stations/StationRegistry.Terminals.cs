using Talt.Core.Intermodal;

namespace Talt.Core.Stations;

public sealed partial class StationRegistry
{
    internal int AddTerminal(int owner, TerminalKind kind, int x, int z, int width, int depth)
    {
        var dock = kind == TerminalKind.Dock;
        var piece = Rules.FindPiece(dock ? StationPieceKind.Dock : StationPieceKind.Airport, StationPieceForm.Terminal);
        var slot = CreateStation(owner, dock ? StationKind.Dock : StationKind.Airport, 0,
            x, z, x + width - 1, z + depth - 1, dock ? StationNameKind.Dock : StationNameKind.Airport);
        for (var dz = 0; dz < depth; dz++)
        {
            for (var dx = 0; dx < width; dx++)
            {
                var tile = _map.Index(x + dx, z + dz);
                _tiles[slot].Add(tile);
                _pieces.Add(tile, new StationPiece(_id[slot], checked((byte)piece), 0));
            }
        }

        _categories[slot] = Rules.Pieces[piece].CategoryMask;
        _radius[slot] = Rules.Pieces[piece].CatchmentRadius;
        AfterStationChange(slot);
        return _id[slot];
    }
}
