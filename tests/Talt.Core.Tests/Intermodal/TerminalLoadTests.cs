using Talt.Core.Intermodal;
using Talt.Core.Saves;
using Talt.Core.Tests.Stations;

namespace Talt.Core.Tests.Intermodal;

/// <summary>Damaged terminal data is refused with a save error instead of an unrelated exception.</summary>
public sealed class TerminalLoadTests
{
    private static readonly SaveSectionId Term = SaveSectionId.Of("TERM");

    [Fact]
    public void OverlappingFootprintsAreRefusedAsADamagedSection()
    {
        var kit = StationKit.Flat();
        using var buffer = new SaveBuffer();
        var writer = new SaveWriter(buffer);
        writer.WriteInt(2);
        writer.WriteInt(2);
        var tile = kit.Tile(12, 9);
        for (var station = 1; station <= 2; station++)
        {
            writer.WriteByte((byte)TerminalKind.Dock);
            writer.WriteInt(0);
            writer.WriteInt(station);
            writer.WriteInt(tile);
            writer.WriteInt(tile);
            writer.WriteInt(1);
            writer.WriteInt(1);
        }

        writer.WriteInt(0); // Waterway version, canals and locks.
        writer.WriteInt(0);
        writer.WriteInt(0);
        var error = Assert.Throws<SaveFormatException>(() => kit.State.Terminals.ReadState(new SaveReader(buffer, Term)));
        Assert.Contains("overlapping", error.Message, StringComparison.Ordinal);
    }
}
