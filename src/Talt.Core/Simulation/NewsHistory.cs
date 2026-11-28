using Talt.Core.Determinism;
using Talt.Core.Saves;

namespace Talt.Core.Simulation;

/// <summary>Persistent event kinds. Numeric values are part of the NEWS section format.</summary>
public enum NewsKind
{
    VehicleReleased,
    IndustryOpened,
    IndustryClosed,
    FirstRoadArrival,
    FirstRailArrival,
    DeliveryRecord,
}

/// <summary>One dated event. NameKey snapshots the content's localizable name when applicable.</summary>
public readonly record struct NewsEntry(NewsKind Kind, int DayNumber, long Value, string? NameKey)
{
    /// <summary>Category bit used by the player's display preferences.</summary>
    public int Category => Kind switch
    {
        NewsKind.VehicleReleased => 1,
        NewsKind.IndustryOpened or NewsKind.IndustryClosed => 2,
        NewsKind.FirstRoadArrival or NewsKind.FirstRailArrival => 4,
        _ => 8,
    };

    /// <summary>Milestones take precedence when several messages arrive during one frame.</summary>
    public int Priority => Kind switch
    {
        NewsKind.FirstRoadArrival or NewsKind.FirstRailArrival => 3,
        NewsKind.DeliveryRecord or NewsKind.IndustryClosed => 2,
        _ => 1,
    };
}

/// <summary>Dated company news, oldest first. Recording also continues when the client hides a category.</summary>
public sealed class NewsHistory : IStateHashable
{
    /// <summary>Maximum number of historical events retained for display.</summary>
    public const int Capacity = 128;
    private readonly NewsEntry[] _entries = new NewsEntry[Capacity];
    private bool _arrived;
    private long _deliveryRecord;

    /// <summary>Lifetime event count, used as the reader cursor even after ring wraparound.</summary>
    public long Published { get; private set; }

    /// <summary>Number of events currently retained.</summary>
    public int Count => (int)Math.Min(Capacity, Published);

    /// <summary>Gets the retained event at the given chronological index.</summary>
    public NewsEntry At(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count);
        return _entries[(int)((Published - Count + index) % Capacity)];
    }

    internal void FirstArrival(int day, int station, bool rail)
    {
        if (!_arrived)
        {
            _arrived = true;
            Publish(new(rail ? NewsKind.FirstRailArrival : NewsKind.FirstRoadArrival, day, station, null));
        }
    }

    internal void MonthlyDeliveries(int day, long volume)
    {
        if (volume > _deliveryRecord)
        {
            _deliveryRecord = volume;
            Publish(new(NewsKind.DeliveryRecord, day, volume, null));
        }
    }

    internal void IndustryChanged(int day, int id, string nameKey, bool opened) =>
        Publish(new(opened ? NewsKind.IndustryOpened : NewsKind.IndustryClosed, day, id, nameKey));

    internal void ModelReleased(int day, string nameKey) => Publish(new(NewsKind.VehicleReleased, day, 0, nameKey));

    private void Publish(NewsEntry entry)
    {
        _entries[(int)(Published % Capacity)] = entry;
        Published++;
    }

    /// <inheritdoc/>
    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        if (Published == 0)
        {
            return;
        }

        hasher.Append(Published);
        hasher.Append(_arrived ? 1 : 0);
        hasher.Append(_deliveryRecord);
        for (var i = 0; i < Count; i++)
        {
            var entry = At(i);
            hasher.Append((int)entry.Kind);
            hasher.Append(entry.DayNumber);
            hasher.Append(entry.Value);
            hasher.Append(entry.NameKey ?? string.Empty);
        }
    }

    internal void WriteState(SaveWriter writer)
    {
        writer.WriteLong(Published);
        writer.WriteBool(_arrived);
        writer.WriteLong(_deliveryRecord);
        for (var i = 0; i < Count; i++)
        {
            var entry = At(i);
            writer.WriteByte((byte)entry.Kind);
            writer.WriteInt(entry.DayNumber);
            writer.WriteLong(entry.Value);
            writer.WriteString(entry.NameKey);
        }
    }

    internal void ReadState(SaveReader reader)
    {
        var total = reader.ReadLong();
        _arrived = reader.ReadBool();
        _deliveryRecord = reader.ReadLong();
        if (total < 0 || total > long.MaxValue / 2 || _deliveryRecord < 0)
        {
            throw reader.Fail("invalid news counters");
        }

        Published = Math.Max(0, total - Capacity);
        while (Published < total)
        {
            var kind = (NewsKind)reader.ReadByte();
            var day = reader.ReadInt(0, DateOnly.MaxValue.DayNumber);
            var value = reader.ReadLong();
            var key = reader.ReadString();
            var needsKey = kind is NewsKind.VehicleReleased or NewsKind.IndustryOpened or NewsKind.IndustryClosed;
            if (!Enum.IsDefined(kind) || value < 0 || needsKey != (key is not null))
            {
                throw reader.Fail("invalid news entry");
            }

            Publish(new(kind, day, value, key));
        }
    }
}
