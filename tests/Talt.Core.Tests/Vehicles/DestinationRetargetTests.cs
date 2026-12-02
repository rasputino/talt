using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>
/// Where a vehicle heads after its list changed (T005, research R5, spec FR-007), exhaustively over normalized lists
/// of up to five rows from three stations, every edit and every position.
/// </summary>
public sealed class DestinationRetargetTests
{
    [Fact]
    public void EveryEditOfEverySmallList_FollowsTheRule()
    {
        var checkedCases = 0;
        foreach (var old in Lists())
        {
            for (var oldIndex = 0; oldIndex < old.Length; oldIndex++)
            {
                foreach (var edited in Edits(old))
                {
                    var actual = DestinationSequence.Retarget(old, oldIndex, edited);
                    Assert.Equal(Expected(old, oldIndex, edited), actual);
                    checkedCases++;
                }
            }
        }

        Assert.True(checkedCases > 1000, $"only {checkedCases} cases");
    }

    [Fact]
    public void SpecialCases()
    {
        Destination[] ab = [D(1), D(2)];
        Assert.Equal(-1, DestinationSequence.Retarget(ab, 1, []));
        Assert.Equal(0, DestinationSequence.Retarget([], -1, ab)); // A vehicle without a list starts at the top.
        Assert.Equal(1, DestinationSequence.Retarget(ab, 1, [D(1), D(2), D(3)])); // Its target is kept.
        Assert.Equal(2, DestinationSequence.Retarget([D(1), D(2), D(3)], 1, [D(1), D(3), D(2)])); // The target moved.
        Assert.Equal(1, DestinationSequence.Retarget([D(1), D(2), D(3)], 1, [D(1), D(3)])); // Target removed: same position.
        Assert.Equal(0, DestinationSequence.Retarget([D(1), D(2), D(3)], 2, [D(1), D(2)])); // Past the end: first row.
        Assert.Equal(3, DestinationSequence.Retarget([D(1), D(2), D(1), D(3)], 3, [D(1), D(2), D(1), D(3)])); // Later occurrence.
    }

    private static Destination D(int station) => new(station, StopRule.LoadIfAvailable);

    /// <summary>The rule written out: the first occurrence of the old target at or after the old index (wrapping), else the same position, else 0.</summary>
    private static int Expected(Destination[] old, int oldIndex, Destination[] edited)
    {
        if (edited.Length == 0)
        {
            return -1;
        }

        for (var k = 0; k < edited.Length; k++)
        {
            var i = (oldIndex + k) % edited.Length;
            if (edited[i].StationId == old[oldIndex].StationId)
            {
                return i;
            }
        }

        return oldIndex < edited.Length ? oldIndex : 0;
    }

    private static IEnumerable<Destination[]> Lists()
    {
        for (var length = 1; length <= 5; length++)
        {
            var total = (int)Math.Pow(3, length);
            for (var code = 0; code < total; code++)
            {
                var rows = new Destination[length];
                for (int i = 0, c = code; i < length; i++, c /= 3)
                {
                    rows[i] = D(1 + (c % 3));
                }

                if (DestinationSequence.Normalize(rows.ToArray(), length) == length)
                {
                    yield return rows;
                }
            }
        }
    }

    /// <summary>Every Add (each station at each position), Remove, Move and Clear, normalized as the command does.</summary>
    private static IEnumerable<Destination[]> Edits(Destination[] old)
    {
        for (var at = 0; at <= old.Length; at++)
        {
            for (var station = 1; station <= 4; station++)
            {
                if (!DestinationSequence.InsertWouldDuplicate(old, at, station))
                {
                    yield return Normalized([.. old[..at], D(station), .. old[at..]]);
                }
            }
        }

        for (var at = 0; at < old.Length; at++)
        {
            yield return Normalized([.. old[..at], .. old[(at + 1)..]]);
            for (var to = 0; to < old.Length; to++)
            {
                var list = old.ToList();
                var moved = list[at];
                list.RemoveAt(at);
                list.Insert(to, moved);
                yield return Normalized([.. list]);
            }
        }

        yield return [];
    }

    private static Destination[] Normalized(Destination[] rows) => rows[..DestinationSequence.Normalize(rows, rows.Length)];
}
