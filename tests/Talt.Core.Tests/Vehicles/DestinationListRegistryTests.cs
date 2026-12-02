using Talt.Core.Determinism;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Vehicles;

/// <summary>Interning, reference counts, ids and route numbers of destination lists (feature 023, T004, research R1–R2, R8).</summary>
public sealed class DestinationListRegistryTests
{
    private static Destination D(int station, StopRule rule = StopRule.LoadIfAvailable) => new(station, rule);

    [Fact]
    public void IdenticalListsOfOneOwnerAndMode_ShareOneId()
    {
        var lists = new DestinationListRegistry();
        var a = lists.Acquire(1, ServiceMode.Road, [D(10), D(20)]);
        var b = lists.Acquire(1, ServiceMode.Road, [D(10), D(20)]);
        Assert.Equal(a, b);
        Assert.Equal(2, lists.RefCountOf(a));
        Assert.Equal(1, lists.Count);

        // Other owner, mode, order or rule: other lists.
        Assert.NotEqual(a, lists.Acquire(2, ServiceMode.Road, [D(10), D(20)]));
        Assert.NotEqual(a, lists.Acquire(1, ServiceMode.Rail, [D(10), D(20)]));
        Assert.NotEqual(a, lists.Acquire(1, ServiceMode.Road, [D(20), D(10)]));
        Assert.NotEqual(a, lists.Acquire(1, ServiceMode.Road, [D(10), D(20, StopRule.FullLoad)]));
        Assert.Equal(5, lists.Count);
    }

    [Fact]
    public void EmptyListsAreNeverInterned_AndSingleDestinationsAreValid()
    {
        var lists = new DestinationListRegistry();
        Assert.Equal(-1, lists.Acquire(1, ServiceMode.Road, []));
        Assert.Equal(0, lists.Count);
        Assert.False(lists.EverUsed);
        var single = lists.Acquire(1, ServiceMode.Road, [D(7)]);
        Assert.Equal(1, lists.StopCount(single));
        Assert.Equal(0, lists.StopCount(-1));
        Assert.True(lists.RowsOf(-1).IsEmpty);
    }

    [Fact]
    public void ReleasedIds_AreReusedLowestFirst_AndTheTableShrinks()
    {
        var lists = new DestinationListRegistry();
        var ids = new int[4];
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = lists.Acquire(1, ServiceMode.Road, [D(i + 1)]);
        }

        Assert.Equal([0, 1, 2, 3], ids);
        lists.Release(ids[1]);
        lists.Release(ids[0]);
        Assert.False(lists.Exists(0));
        Assert.Equal(0, lists.Acquire(1, ServiceMode.Road, [D(50)]));
        Assert.Equal(1, lists.Acquire(1, ServiceMode.Road, [D(51)]));
        lists.Release(ids[3]);
        Assert.Equal(3, lists.NextId); // Trailing free ids are trimmed.
        lists.Release(-1); // Ignored.
    }

    [Fact]
    public void RouteNumbersAreLowestFreePerOwner_AndALoneVehicleKeepsItsNumber()
    {
        var lists = new DestinationListRegistry();
        var a = lists.Acquire(1, ServiceMode.Road, [D(1), D(2)]);
        var b = lists.Acquire(1, ServiceMode.Rail, [D(3), D(4)]);
        var other = lists.Acquire(2, ServiceMode.Road, [D(1), D(2)]);
        Assert.Equal(1, lists.NumberOf(a));
        Assert.Equal(2, lists.NumberOf(b));
        Assert.Equal(1, lists.NumberOf(other));

        // Release before acquire (research R8): the only vehicle of route 1 edits its list and stays route 1.
        var edited = lists.Replace(a, 1, ServiceMode.Road, [D(1), D(2), D(5)], 0, out _);
        Assert.Equal(1, lists.NumberOf(edited));

        lists.Release(b);
        var c = lists.Acquire(1, ServiceMode.Road, [D(9), D(8)]);
        Assert.Equal(2, lists.NumberOf(c));
    }

    [Fact]
    public void ReplaceWithTheSameContent_KeepsTheId_AndRetargets()
    {
        var lists = new DestinationListRegistry();
        var a = lists.Acquire(1, ServiceMode.Road, [D(1), D(2), D(3)]);
        var version = lists.Version;
        Assert.Equal(a, lists.Replace(a, 1, ServiceMode.Road, [D(1), D(2), D(3)], 2, out var index));
        Assert.Equal(2, index);
        Assert.Equal(version, lists.Version);
        Assert.Equal(1, lists.RefCountOf(a));
        Assert.Equal(-1, lists.Replace(a, 1, ServiceMode.Road, [], 1, out index));
        Assert.Equal(-1, index);
        Assert.Equal(0, lists.Count);
    }

    [Fact]
    public void Normalize_MergesRepeats_AndAppliesTheWrapRuleOnlyWithTwoOrMoreRows()
    {
        Destination[] rows = [D(1, StopRule.FullLoad), D(1), D(2), D(2), D(1)];
        Assert.Equal(2, DestinationSequence.Normalize(rows, rows.Length));
        Assert.Equal(D(1, StopRule.FullLoad), rows[0]);
        Assert.Equal(D(2), rows[1]);
        Destination[] single = [D(4), D(4)];
        Assert.Equal(1, DestinationSequence.Normalize(single, 2));
        Assert.True(DestinationSequence.InsertWouldDuplicate([D(1), D(2)], 2, 1)); // Wraps next to the first row.
        Assert.False(DestinationSequence.InsertWouldDuplicate([D(1), D(2)], 1, 3));
        Assert.False(DestinationSequence.InsertWouldDuplicate([], 0, 3));
    }

    [Fact]
    public void RandomEditSequences_KeepTheInvariants()
    {
        var random = new DeterministicRandom(23);
        var lists = new DestinationListRegistry();
        var holders = new List<(int Owner, ServiceMode Mode, int List, int Index)>();
        Span<Destination> rows = stackalloc Destination[8];
        for (var step = 0; step < 4000; step++)
        {
            var choice = random.NextInt(0, 3);
            if (choice == 0 || holders.Count == 0)
            {
                var owner = random.NextInt(0, 2);
                var mode = (ServiceMode)random.NextInt(0, 2);
                var count = Fill(random, rows);
                holders.Add((owner, mode, lists.Acquire(owner, mode, rows[..count]), 0));
            }
            else if (choice == 1)
            {
                var at = random.NextInt(0, holders.Count);
                lists.Release(holders[at].List);
                holders.RemoveAt(at);
            }
            else
            {
                var at = random.NextInt(0, holders.Count);
                var h = holders[at];
                var count = Fill(random, rows);
                var id = lists.Replace(h.List, h.Owner, h.Mode, rows[..count], h.Index, out var index);
                holders[at] = (h.Owner, h.Mode, id, index);
            }

            if (step % 50 == 0)
            {
                Check(lists, holders);
            }
        }

        Check(lists, holders);
    }

    [Fact]
    public void HashAndFingerprint_DependOnContentOnly()
    {
        var a = new DestinationListRegistry();
        var b = new DestinationListRegistry();
        var x = a.Acquire(1, ServiceMode.Ship, [D(1), D(2, StopRule.UnloadOnly)]);
        var y = b.Acquire(1, ServiceMode.Ship, [D(1), D(2, StopRule.UnloadOnly)]);
        Assert.Equal(a.HashOf(x), b.HashOf(y));
        Assert.Equal(Fingerprint(a), Fingerprint(b));
        b.RecordDeparture(y, 100);
        Assert.NotEqual(Fingerprint(a), Fingerprint(b));
    }

    private static ulong Fingerprint(DestinationListRegistry lists)
    {
        var hasher = new StateHasher();
        lists.AppendTo(hasher);
        return hasher.GetFingerprint();
    }

    private static int Fill(DeterministicRandom random, Span<Destination> rows)
    {
        var count = random.NextInt(0, 5);
        for (var i = 0; i < count; i++)
        {
            rows[i] = D(random.NextInt(1, 4), (StopRule)random.NextInt(0, 2));
        }

        return DestinationSequence.Normalize(rows, count);
    }

    private static void Check(DestinationListRegistry lists, List<(int Owner, ServiceMode Mode, int List, int Index)> holders)
    {
        var counts = new int[lists.NextId];
        foreach (var h in holders)
        {
            if (h.List < 0)
            {
                continue;
            }

            counts[h.List]++;
            Assert.Equal(h.Owner, lists.OwnerOf(h.List));
            Assert.Equal(h.Mode, lists.ModeOf(h.List));
            Assert.InRange(h.Index, 0, lists.StopCount(h.List) - 1);
        }

        Assert.Null(lists.Verify(counts));
        var seen = new HashSet<(int, ServiceMode, string)>();
        var numbers = new HashSet<(int, int)>();
        for (var i = 0; i < lists.Count; i++)
        {
            var id = lists.IdAt(i);
            var rows = lists.RowsOf(id).ToArray();
            Assert.Equal(rows.Length, DestinationSequence.Normalize(rows.ToArray(), rows.Length));
            Assert.Equal(DestinationListRegistry.Hash(lists.OwnerOf(id), lists.ModeOf(id), rows), lists.HashOf(id));
            Assert.True(seen.Add((lists.OwnerOf(id), lists.ModeOf(id), string.Join(',', rows))), "two live lists with equal content");
            Assert.True(numbers.Add((lists.OwnerOf(id), lists.NumberOf(id))), "two routes of one owner with one number");
        }
    }
}
