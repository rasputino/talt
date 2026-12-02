using System.Buffers.Binary;
using System.IO.Hashing;
using Talt.Core.Determinism;

namespace Talt.Core.Vehicles;

/// <summary>
/// The destination lists of every vehicle (feature 023, data-model.md DestinationList, research R1–R2, R7–R8). Each
/// vehicle owns its list as far as the player can tell; internally, identical lists of one owner and mode are stored
/// once and shared (copy on write) with a reference count, so the shared id is also the derived route used by cargo
/// routing links, automatic spacing, route numbers and the routes overview. Ids of removed lists are reused lowest
/// first, which keeps per-list arrays small and the state deterministic.
/// </summary>
public sealed partial class DestinationListRegistry : IStateHashable
{
    /// <summary>Most destinations of one list.</summary>
    public const int MaxDestinations = 64;

    private readonly List<DestinationList?> _byId = [];
    private readonly List<int> _live = [];
    private readonly Dictionary<ulong, int> _firstByHash = [];
    private readonly Dictionary<int, List<bool>> _numbersByOwner = [];

    /// <summary>Live lists.</summary>
    public int Count => _live.Count;

    /// <summary>Incremented on every change (cargo links, client caches).</summary>
    public int Version { get; private set; }

    /// <summary>Whether a list ever existed in this game (the fingerprint and saves include the registry from then on).</summary>
    public bool EverUsed { get; private set; }

    /// <summary>One past the highest id in use: sizes arrays indexed by list id.</summary>
    public int NextId => _byId.Count;

    /// <summary>Live list ids in ascending order.</summary>
    public int IdAt(int index) => _live[index];

    public bool Exists(int id) => (uint)id < (uint)_byId.Count && _byId[id] is not null;

    public int OwnerOf(int id) => Get(id).Owner;

    public ServiceMode ModeOf(int id) => Get(id).Mode;

    /// <summary>The automatic route number, unique per owner among live lists (spec FR-013a).</summary>
    public int NumberOf(int id) => Get(id).Number;

    /// <summary>The content hash: stable for equal lists, seeds the derived colour (research R9).</summary>
    public ulong HashOf(int id) => Get(id).Hash;

    /// <summary>Vehicles holding the list.</summary>
    public int RefCountOf(int id) => Get(id).RefCount;

    /// <summary>Destinations of a list; 0 for −1 or a missing id.</summary>
    public int StopCount(int id) => Exists(id) ? _byId[id]!.Rows.Length : 0;

    public Destination StopAt(int id, int index) => Get(id).Rows[index];

    /// <summary>The rows of a list (empty for −1).</summary>
    public ReadOnlySpan<Destination> RowsOf(int id) => Exists(id) ? _byId[id]!.Rows : [];

    /// <summary>
    /// Takes a reference to the list with these rows for <paramref name="owner"/> and <paramref name="mode"/>, creating
    /// it when it does not exist; −1 for no rows. <paramref name="rows"/> must already be normalized.
    /// </summary>
    public int Acquire(int owner, ServiceMode mode, ReadOnlySpan<Destination> rows)
    {
        if (rows.IsEmpty)
        {
            return -1;
        }

        if (rows.Length > MaxDestinations)
        {
            throw new ArgumentException("Too many destinations.", nameof(rows));
        }

        var hash = Hash(owner, mode, rows);
        if (_firstByHash.TryGetValue(hash, out var id))
        {
            for (var list = _byId[id]; list is not null; list = list.NextSameHash >= 0 ? _byId[list.NextSameHash] : null)
            {
                if (list.Owner == owner && list.Mode == mode && list.Rows.AsSpan().SequenceEqual(rows))
                {
                    list.RefCount++;
                    Version++;
                    return list.Id;
                }
            }
        }

        var created = new DestinationList(LowestFreeId(), owner, mode, rows.ToArray(), hash) { RefCount = 1, Number = TakeNumber(owner) };
        if (created.Id == _byId.Count)
        {
            _byId.Add(created);
        }
        else
        {
            _byId[created.Id] = created;
        }

        var at = _live.BinarySearch(created.Id);
        _live.Insert(~at, created.Id);
        if (_firstByHash.TryGetValue(hash, out var first))
        {
            created.NextSameHash = first;
        }

        _firstByHash[hash] = created.Id;
        EverUsed = true;
        Version++;
        return created.Id;
    }

    /// <summary>One more vehicle holds the list (clone); −1 is ignored.</summary>
    public void Retain(int id)
    {
        if (id >= 0)
        {
            Get(id).RefCount++;
            Version++;
        }
    }

    /// <summary>One vehicle less holds the list; the list is removed at zero. −1 is ignored.</summary>
    public void Release(int id)
    {
        if (id < 0)
        {
            return;
        }

        var list = Get(id);
        Version++;
        if (--list.RefCount > 0)
        {
            return;
        }

        if (list.InService > 0)
        {
            list.InService = 0;
        }

        // Unlink from the hash chain.
        if (_firstByHash[list.Hash] == id)
        {
            if (list.NextSameHash >= 0)
            {
                _firstByHash[list.Hash] = list.NextSameHash;
            }
            else
            {
                _firstByHash.Remove(list.Hash);
            }
        }
        else
        {
            var previous = _byId[_firstByHash[list.Hash]]!;
            while (previous.NextSameHash != id)
            {
                previous = _byId[previous.NextSameHash]!;
            }

            previous.NextSameHash = list.NextSameHash;
        }

        _numbersByOwner[list.Owner][list.Number] = false;
        _byId[id] = null;
        _live.RemoveAt(_live.BinarySearch(id));
        while (_byId.Count > 0 && _byId[^1] is null)
        {
            _byId.RemoveAt(_byId.Count - 1);
        }
    }

    /// <summary>
    /// Moves a vehicle from <paramref name="oldId"/> to the list with <paramref name="rows"/> (normalized), releasing
    /// first so a lone vehicle keeps its route number (research R8). <paramref name="newIndex"/> is where the vehicle
    /// heads next (research R5). Returns the new id (−1 for no rows).
    /// </summary>
    public int Replace(int oldId, int owner, ServiceMode mode, ReadOnlySpan<Destination> rows, int oldIndex, out int newIndex)
    {
        Span<Destination> old = stackalloc Destination[MaxDestinations];
        var oldRows = RowsOf(oldId);
        oldRows.CopyTo(old);
        old = old[..oldRows.Length];
        newIndex = DestinationSequence.Retarget(old, oldIndex, rows);
        if (oldId >= 0 && Exists(oldId) && StopCount(oldId) == rows.Length && RowsOf(oldId).SequenceEqual(rows))
        {
            return oldId;
        }

        Release(oldId);
        return Acquire(owner, mode, rows);
    }

    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        hasher.Append(_live.Count);
        foreach (var id in _live)
        {
            var list = _byId[id]!;
            hasher.Append(list.Id);
            hasher.Append(list.Owner);
            hasher.Append((int)list.Mode);
            hasher.Append(list.Number);
            hasher.Append(list.RefCount);
            hasher.Append(list.InService);
            hasher.Append(list.LastDeparture);
            hasher.Append(list.RoundTripTicks);
            hasher.Append(list.Rows.Length);
            foreach (var row in list.Rows)
            {
                hasher.Append(row.StationId);
                hasher.Append((int)row.Rule);
            }
        }
    }

    private DestinationList Get(int id) =>
        (uint)id < (uint)_byId.Count && _byId[id] is { } list ? list : throw new KeyNotFoundException($"No destination list {id}.");

    private int LowestFreeId()
    {
        for (var i = 0; i < _byId.Count; i++)
        {
            if (_byId[i] is null)
            {
                return i;
            }
        }

        return _byId.Count;
    }

    private int TakeNumber(int owner)
    {
        if (!_numbersByOwner.TryGetValue(owner, out var used))
        {
            used = [false]; // Numbers start at 1.
            _numbersByOwner.Add(owner, used);
        }

        for (var n = 1; n < used.Count; n++)
        {
            if (!used[n])
            {
                used[n] = true;
                return n;
            }
        }

        used.Add(true);
        return used.Count - 1;
    }

    private void MarkNumber(int owner, int number)
    {
        if (!_numbersByOwner.TryGetValue(owner, out var used))
        {
            used = [false];
            _numbersByOwner.Add(owner, used);
        }

        while (used.Count <= number)
        {
            used.Add(false);
        }

        used[number] = true;
    }

    /// <summary>XxHash3 of (owner, mode, stations, rules): identical on every platform (research R2).</summary>
    internal static ulong Hash(int owner, ServiceMode mode, ReadOnlySpan<Destination> rows)
    {
        Span<byte> bytes = stackalloc byte[5 + (rows.Length * 5)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, owner);
        bytes[4] = (byte)mode;
        for (var i = 0; i < rows.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes[(5 + (i * 5))..], rows[i].StationId);
            bytes[9 + (i * 5)] = (byte)rows[i].Rule;
        }

        return XxHash3.HashToUInt64(bytes);
    }

    private sealed class DestinationList(int id, int owner, ServiceMode mode, Destination[] rows, ulong hash)
    {
        public int Id { get; } = id;

        public int Owner { get; } = owner;

        public ServiceMode Mode { get; } = mode;

        public Destination[] Rows { get; } = rows;

        public ulong Hash { get; } = hash;

        public int RefCount;
        public int Number;
        public int NextSameHash = -1;

        // Automatic spacing (research R7).
        public int InService;
        public long LastDeparture = -1;
        public long RoundTripTicks;
    }
}
