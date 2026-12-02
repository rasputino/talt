namespace Talt.Core.Vehicles;

/// <summary>What vehicles do at a destination (feature 012 FR-012, feature 023).</summary>
public enum StopRule : byte
{
    /// <summary>Unload, then load what is waiting and leave (default).</summary>
    LoadIfAvailable = 0,

    /// <summary>Unload, then wait until full.</summary>
    FullLoad = 1,

    /// <summary>Unload and load nothing.</summary>
    UnloadOnly = 2,

    /// <summary>Neither unload nor load.</summary>
    NoLoading = 3,
}

/// <summary>The kind of vehicle a destination list belongs to (feature 023, data-model.md ServiceMode, research R3).</summary>
public enum ServiceMode : byte
{
    Road = 0,
    Rail = 1,
    Ship = 2,
    Aircraft = 3,
}

/// <summary>One destination of a vehicle: a station of its company and the load rule there (data-model.md Destination).</summary>
public readonly record struct Destination(int StationId, StopRule Rule);

/// <summary>Pure helpers on destination sequences shared by commands, the registry and the client.</summary>
public static class DestinationSequence
{
    /// <summary>
    /// Merges consecutive repeats in place (keeping the first row's rule) and, with two or more rows left, drops a last
    /// row equal to the first (data-model.md DestinationList.Destinations). Returns the new count.
    /// </summary>
    public static int Normalize(Span<Destination> rows, int count)
    {
        var kept = 0;
        for (var i = 0; i < count; i++)
        {
            if (kept == 0 || rows[kept - 1].StationId != rows[i].StationId)
            {
                rows[kept++] = rows[i];
            }
        }

        while (kept > 1 && rows[kept - 1].StationId == rows[0].StationId)
        {
            kept--;
        }

        return kept;
    }

    /// <summary>
    /// True when inserting <paramref name="stationId"/> at <paramref name="index"/> would put it next to the same
    /// station (wrap-around neighbours count only when the result has two or more rows).
    /// </summary>
    public static bool InsertWouldDuplicate(ReadOnlySpan<Destination> rows, int index, int stationId)
    {
        if (rows.Length == 0)
        {
            return false;
        }

        var before = rows[(index - 1 + rows.Length) % rows.Length].StationId;
        var after = rows[index % rows.Length].StationId;
        return before == stationId || after == stationId;
    }

    /// <summary>
    /// The index a vehicle heads to after its list changed (research R5, spec FR-007): the occurrence of its target
    /// station at or after <paramref name="oldIndex"/> (wrapping), otherwise the row now at that position (wrapping to
    /// the first past the end); −1 for an empty list.
    /// </summary>
    public static int Retarget(ReadOnlySpan<Destination> oldRows, int oldIndex, ReadOnlySpan<Destination> newRows)
    {
        if (newRows.Length == 0)
        {
            return -1;
        }

        if (oldIndex < 0)
        {
            return 0;
        }

        if (oldIndex < oldRows.Length)
        {
            var station = oldRows[oldIndex].StationId;
            for (var k = 0; k < newRows.Length; k++)
            {
                var i = (oldIndex + k) % newRows.Length;
                if (newRows[i].StationId == station)
                {
                    return i;
                }
            }
        }

        return oldIndex < newRows.Length ? oldIndex : 0;
    }
}
