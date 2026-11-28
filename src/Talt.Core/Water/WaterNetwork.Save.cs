using Talt.Core.Determinism;
using Talt.Core.Saves;

namespace Talt.Core.Water;

public sealed partial class WaterNetwork
{
    /// <summary>Hashes waterways in tile/edge order, including the waiting order and remaining lock time.</summary>
    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        if (Version == 0)
        {
            return;
        }

        hasher.Append(Version);
        hasher.Append(_canals.Count);
        for (var i = 0; i < _canals.Count; i++)
        {
            hasher.Append(_canals.Keys[i]);
        }

        hasher.Append(_locks.Count);
        for (var i = 0; i < _locks.Count; i++)
        {
            hasher.Append(_locks.Keys[i]);
            var lockState = _locks.Values[i];
            hasher.Append(lockState.Owner);
            hasher.Append(lockState.Finish);
            hasher.Append(lockState.LastRelease);
            hasher.Append(lockState.Queue.Count);
            foreach (var ship in lockState.Queue)
            {
                hasher.Append(ship.Arrival);
                hasher.Append(ship.Id);
            }
        }
    }

    internal void WriteState(SaveWriter writer)
    {
        writer.WriteInt(Version);
        writer.WriteInt(_canals.Count);
        for (var i = 0; i < _canals.Count; i++)
        {
            writer.WriteInt(_canals.Keys[i]);
        }

        writer.WriteInt(_locks.Count);
        for (var i = 0; i < _locks.Count; i++)
        {
            writer.WriteLong(_locks.Keys[i]);
            var lockState = _locks.Values[i];
            writer.WriteInt(lockState.Owner);
            writer.WriteLong(lockState.Finish);
            writer.WriteLong(lockState.LastRelease);
            writer.WriteInt(lockState.Queue.Count);
            foreach (var ship in lockState.Queue)
            {
                writer.WriteLong(ship.Arrival);
                writer.WriteInt(ship.Id);
            }
        }
    }

    internal void ReadState(SaveReader reader)
    {
        _canals.Clear();
        _locks.Clear();
        _lockEnds.Clear();
        _router.Reset();
        var version = reader.ReadInt(0, int.MaxValue);
        var tiles = _map.Heights.Length;
        var canals = reader.ReadInt(0, tiles);
        for (var i = 0; i < canals; i++)
        {
            if (!SetCanal(reader.ReadInt(0, tiles - 1), true))
            {
                throw reader.Fail("invalid or duplicate canal");
            }
        }

        var lockCount = reader.ReadInt(0, 2 * tiles);
        for (var i = 0; i < lockCount; i++)
        {
            var key = reader.ReadLong();
            var a = (int)(key >> 32);
            var b = (int)key;
            if (a < 0 || b <= a || b >= tiles)
            {
                throw reader.Fail("invalid lock endpoints");
            }

            var lowFirst = SurfaceLevel(a) < SurfaceLevel(b);
            if (!SetLock(lowFirst ? a : b, lowFirst ? b : a, true))
            {
                throw reader.Fail("invalid or duplicate lock");
            }

            var passage = _locks[key];
            passage.Owner = reader.ReadInt(-1, int.MaxValue);
            passage.Finish = reader.ReadLong();
            passage.LastRelease = reader.ReadLong();
            if (passage.Finish < 0 || (passage.Owner < 0) != (passage.Finish == 0) || passage.LastRelease < -1)
            {
                throw reader.Fail("invalid lock reservation");
            }

            var count = reader.ReadInt(0, (int)Math.Min(int.MaxValue, reader.Remaining / (sizeof(long) + sizeof(int))));
            var ids = new HashSet<int>();
            var previous = new WaitingShip(-1, -1);
            for (var j = 0; j < count; j++)
            {
                var ship = new WaitingShip(reader.ReadLong(), reader.ReadInt(0, int.MaxValue));
                if (ship.Id == passage.Owner || !ids.Add(ship.Id) || ship.Arrival < 0 || ship.Arrival < previous.Arrival
                    || (ship.Arrival == previous.Arrival && ship.Id <= previous.Id))
                {
                    throw reader.Fail("invalid lock waiting order");
                }

                passage.Queue.Add(ship);
                previous = ship;
            }
        }

        if ((long)canals + lockCount > version)
        {
            throw reader.Fail("waterway version precedes its construction");
        }

        Version = version;
    }
}
