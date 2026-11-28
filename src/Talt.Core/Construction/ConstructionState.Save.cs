using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Saves;

namespace Talt.Core.Construction;

public sealed partial class ConstructionState
{
    /// <summary>
    /// The <c>CNST</c> section (feature 014): year, cost level, action version, the companies with every finance field,
    /// owned-tile counters, the tile objects and the undo record. Road and rail layers have their own sections.
    /// </summary>
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(Year);
        writer.WriteLong(CostLevel);
        writer.WriteInt(Version);
        writer.WriteArray(_ownedRoads);
        writer.WriteArray(_ownedRails);
        writer.WriteInt(_companies.Count);
        foreach (var company in _companies)
        {
            company.WriteState(writer);
        }

        Objects.WriteState(writer);
        Undo.WriteState(writer);
    }

    internal void ReadState(SaveReader reader, int version)
    {
        Year = reader.ReadInt();
        CostLevel = reader.ReadLong();
        Version = reader.ReadInt();
        _ownedRoads = reader.Content.Rows(ContentTable.RoadType, reader.ReadRequiredArray<int>());
        _ownedRails = reader.Content.Rows(ContentTable.RailType, reader.ReadRequiredArray<int>());
        var count = reader.ReadInt(1, 1);
        for (var i = 0; i < count; i++)
        {
            _companies[i].ReadState(reader, version);
        }

        Objects.ReadState(reader);
        Undo.ReadState(reader);
    }
}

public sealed partial class Company
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(Id);
        writer.WriteLong(Balance);
        writer.WriteLong(Loan);
        writer.WriteLong(Value);
        writer.WriteInt(BankruptMonths);
        writer.WriteBool(IsGameOver);
        writer.WriteBool(HasInfiniteMoney);
        writer.WriteLong(InfiniteMoneySinceTick);
        writer.WriteLong(InterestCarry);
        writer.WriteLong(MaintenanceCarry);
        writer.WriteLong(RunningCarry);
        writer.WriteBool(Ledger is not null);
        Ledger?.WriteState(writer);
    }

    internal void ReadState(SaveReader reader, int version)
    {
        if (reader.ReadInt() != Id)
        {
            throw reader.Fail("company id mismatch");
        }

        Balance = reader.ReadLong();
        Loan = reader.ReadLong();
        Value = reader.ReadLong();
        BankruptMonths = reader.ReadInt();
        IsGameOver = reader.ReadBool();
        HasInfiniteMoney = reader.ReadBool();
        InfiniteMoneySinceTick = reader.ReadLong();
        InterestCarry = reader.ReadLong();
        MaintenanceCarry = reader.ReadLong();
        RunningCarry = reader.ReadLong();
        var hasLedger = reader.ReadBool();
        if (hasLedger != Ledger is not null)
        {
            throw reader.Fail("company ledger presence differs from the game's");
        }

        Ledger?.ReadState(reader, version);
    }
}

public sealed partial class TileObjects
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteArray(_kinds);
        writer.WriteArray(_owners);
    }

    internal void ReadState(SaveReader reader)
    {
        reader.ReadInto<byte>(_kinds);
        reader.ReadInto<ushort>(_owners);
    }
}

public sealed partial class UndoRecord
{
    internal void WriteState(SaveWriter writer)
    {
        writer.WriteBool(HasValue);
        writer.WriteInt(CompanyId);
        writer.WriteLong(AppliedAtTick);
        writer.WriteLong(Cost);
        writer.WriteInt(TileCount);
        writer.WriteArray(_tiles);
        WriteSnapshots(writer, _before);
        WriteSnapshots(writer, _after);
    }

    internal void ReadState(SaveReader reader)
    {
        HasValue = reader.ReadBool();
        CompanyId = reader.ReadInt();
        AppliedAtTick = reader.ReadLong();
        Cost = reader.ReadLong();
        var count = reader.ReadInt();
        _tiles = reader.ReadRequiredArray<int>();
        _before = ReadSnapshots(reader);
        _after = ReadSnapshots(reader);
        if (count < 0 || count > _tiles.Length || count > _before.Length || count > _after.Length)
        {
            throw reader.Fail("undo tile count outside its buffers");
        }

        TileCount = count;
        if (!reader.Content.IsIdentityFor(ContentTable.RoadType) || !reader.Content.IsIdentityFor(ContentTable.RailType))
        {
            for (var i = 0; i < count; i++)
            {
                _before[i] = Remap(_before[i]);
                _after[i] = Remap(_after[i]);
            }
        }

        TileSnapshot Remap(TileSnapshot tile) => tile with
        {
            Road = tile.Road with { Type = reader.Content.PieceType(ContentTable.RoadType, tile.Road.Type) },
            Rail = tile.Rail with { Type = reader.Content.PieceType(ContentTable.RailType, tile.Rail.Type) },
        };
    }

    // TileSnapshot has one padding byte (the owner is 2-byte aligned after the byte fields), so writing the array raw
    // would copy uninitialized bytes. The fields are written at the same offsets and the padding as zero, which keeps
    // the v2 section layout readable by older and newer builds on every platform.
    private static void WriteSnapshots(SaveWriter writer, TileSnapshot[] snapshots)
    {
        writer.WriteInt(snapshots.Length);
        foreach (var snapshot in snapshots)
        {
            writer.WriteByte(snapshot.Height);
            writer.WriteByte(snapshot.Terrain);
            writer.WriteByte(snapshot.Flags);
            writer.WriteByte(snapshot.Scenery);
            writer.WriteByte((byte)snapshot.Kind);
            writer.WriteByte(0); // Padding: the former raw struct's byte at offset 5.
            writer.Write(snapshot.Owner);
            writer.Write(snapshot.Road);
            writer.Write(snapshot.Rail);
        }
    }

    private static TileSnapshot[] ReadSnapshots(SaveReader reader)
    {
        var count = reader.ReadCount(20);
        var snapshots = new TileSnapshot[count];
        for (var i = 0; i < count; i++)
        {
            var height = reader.ReadByte();
            var terrain = reader.ReadByte();
            var flags = reader.ReadByte();
            var scenery = reader.ReadByte();
            var kind = (TileObjectKind)reader.ReadByte();
            reader.ReadByte(); // Padding.
            var owner = reader.Read<TileOwner>();
            var road = reader.Read<RoadPiece>();
            var rail = reader.Read<RailPiece>();
            snapshots[i] = new TileSnapshot(height, terrain, flags, scenery, kind, owner, road, rail);
        }

        return snapshots;
    }
}
