using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Talt.Client.Audio;

/// <summary>
/// Decides when an engine is heard in the modes that are not continuous (<see cref="VehicleSoundMode"/>):
/// a vehicle near the camera that starts moving or brakes to a stop, one the camera came close to, or
/// one whose window the player opened gets a <i>burst</i>, a couple of seconds with a fade in and out.
/// It only reads the scene, works in real time (frozen while paused) and allocates nothing after construction.
/// Vehicles are identified by the voice keys of <see cref="AudioMixer"/>.
/// </summary>
internal sealed class VehicleSoundTriggers
{
    /// <summary>Speed of a vehicle that cannot tell it; it never starts or brakes.</summary>
    public const int UnknownSpeed = -1;

    /// <summary>Bursts running at once. The mixer gives the voices to the nearest ones.</summary>
    internal const int MaxBursts = 64;

    /// <summary>Nearby vehicles remembered at once; more are ignored until some leave.</summary>
    private const int MaxTracked = 4096;

    private const int FilterSize = 1024; // A power of two.

    /// <summary>A vehicle stops being close a little farther away than it became close.</summary>
    private const float LeaveFactor = 1.25f;

    /// <summary>A vehicle first seen this far inside the hearing distance did not drive into it: it left a depot.</summary>
    private const float RimTiles = 5f;

    private readonly VehicleBurstDefinition _definition;
    private readonly Dictionary<int, Tracked> _tracked = new(MaxTracked);
    private readonly Burst[] _bursts = new Burst[MaxBursts];
    private readonly bool[] _filter = new bool[FilterSize];
    private int _burstCount;
    private double _time;
    private double _nextScan;
    private int _scan;
    private bool _paused;
    private bool _hasCamera;
    private float _cameraX;
    private float _cameraZ;
    private float _cameraDistance;

    public VehicleSoundTriggers(VehicleBurstDefinition definition) =>
        _definition = definition ?? throw new ArgumentNullException(nameof(definition));

    /// <summary>Bursts running now, heard or not.</summary>
    public int ActiveBursts => _burstCount;

    /// <summary>Forgets every vehicle and burst (another game or another mode).</summary>
    public void Clear()
    {
        _tracked.Clear();
        _burstCount = 0;
        Array.Clear(_filter);
        _hasCamera = false;
        _nextScan = _time;
    }

    /// <summary>Whether a vehicle has a burst running.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsActive(int key) => _filter[key & (FilterSize - 1)] && Find(key) >= 0;

    /// <summary>Fade level of a vehicle's burst, 0–1; 0 without one.</summary>
    public float LevelOf(int key)
    {
        var index = Find(key);
        return index < 0 ? 0f : _bursts[index].Level;
    }

    /// <summary>Starts or prolongs a vehicle's burst at once, whatever its cooldown (the player asked for it).</summary>
    public void TriggerNow(int key)
    {
        if (_paused)
        {
            return; // Vehicles are silent while paused, and a late sound on resuming would be confusing.
        }

        if (Find(key) < 0 && _burstCount == MaxBursts)
        {
            var oldest = 0;
            for (var i = 1; i < _burstCount; i++)
            {
                if (_bursts[i].Remaining < _bursts[oldest].Remaining)
                {
                    oldest = i;
                }
            }

            RemoveBurst(oldest);
        }

        StartBurst(key);
        ref var tracked = ref CollectionsMarshal.GetValueRefOrNullRef(_tracked, key);
        if (!Unsafe.IsNullRef(ref tracked))
        {
            tracked.QuietUntil = _time + _definition.CooldownSeconds;
        }
    }

    /// <summary>Once per frame, before the mixer.</summary>
    /// <param name="approach">Whether the camera coming close to a vehicle also starts a burst.</param>
    public void Update(in AudioScene scene, float delta, bool approach)
    {
        if (!scene.InGame)
        {
            Clear();
            return;
        }

        _paused = scene.Paused;
        if (_paused)
        {
            return;
        }

        _time += delta;
        AdvanceBursts(delta);
        if (_time >= _nextScan)
        {
            _nextScan = _time + _definition.ScanSeconds;
            Scan(scene, approach);
        }

        Array.Clear(_filter);
        for (var i = 0; i < _burstCount; i++)
        {
            _filter[_bursts[i].Key & (FilterSize - 1)] = true;
        }
    }

    private void Scan(in AudioScene scene, bool approach)
    {
        var target = scene.CameraTarget;
        var cameraMoved = !_hasCamera
            || MathF.Abs(target.X - _cameraX) + MathF.Abs(target.Z - _cameraZ) > 0.05f
            || MathF.Abs(scene.CameraDistance - _cameraDistance) > 0.05f;
        _hasCamera = true;
        _cameraX = target.X;
        _cameraZ = target.Z;
        _cameraDistance = scene.CameraDistance;
        _scan++;

        var look = new Look(scene.CameraDistance, cameraMoved, approach);
        var maxSquared = _definition.MotionDistanceTiles * _definition.MotionDistanceTiles;
        var vehicles = scene.Vehicles;
        var ids = scene.VehicleIds;
        var road = scene.RoadVehicles;
        var count = Math.Min(vehicles.Length, ids.Length);
        for (var i = 0; i < count; i++)
        {
            var position = vehicles[i].Position;
            var dx = position.X - target.X;
            var dz = position.Z - target.Z;
            var distanceSquared = (dx * dx) + (dz * dz);
            if (distanceSquared > maxSquared || position.Y <= GameSession.HiddenY)
            {
                continue; // Too far, or inside a depot.
            }

            var slot = road?.SlotOf(ids[i]) ?? -1;
            Observe(ids[i], MathF.Sqrt(distanceSquared), slot < 0 ? UnknownSpeed : road!.SpeedKmhAt(slot), look);
        }

        foreach (ref readonly var train in scene.Trains)
        {
            var dx = train.Position.X - target.X;
            var dz = train.Position.Z - target.Z;
            var distanceSquared = (dx * dx) + (dz * dz);
            if (distanceSquared <= maxSquared)
            {
                Observe(AudioMixer.TrainKey(train.TrainId), MathF.Sqrt(distanceSquared), train.Speed, look);
            }
        }

        // Forget vehicles that are gone, once their cooldown is over. Removing while enumerating is allowed.
        foreach (var (key, tracked) in _tracked)
        {
            if (tracked.LastScan != _scan && tracked.QuietUntil <= _time)
            {
                _tracked.Remove(key);
            }
        }
    }

    private void Observe(int key, float distance, int speed, in Look look)
    {
        ref var tracked = ref CollectionsMarshal.GetValueRefOrNullRef(_tracked, key);
        var appeared = false;
        if (Unsafe.IsNullRef(ref tracked))
        {
            if (_tracked.Count >= MaxTracked)
            {
                return;
            }

            tracked = ref CollectionsMarshal.GetValueRefOrAddDefault(_tracked, key, out _);
            appeared = true;
        }
        else if (tracked.LastScan != _scan - 1)
        {
            appeared = true;
        }

        bool trigger;
        if (appeared)
        {
            // Speeds before now are unknown. Appearing in full view of a still camera means leaving a depot.
            trigger = speed > 0 && !look.CameraMoved && distance < _definition.MotionDistanceTiles - RimTiles;
            tracked.Near = false;
            tracked.Braking = false;
            tracked.TopSpeed = speed;
        }
        else
        {
            trigger = Moves(ref tracked, speed);
        }

        tracked.LastScan = _scan;
        tracked.Speed = speed;

        // Only the camera coming close counts, not a vehicle driving past a camera that stays still.
        var leave = tracked.Near ? LeaveFactor : 1f;
        var near = distance <= _definition.ApproachDistanceTiles * leave && look.CameraDistance <= _definition.ApproachCameraDistance * leave;
        trigger |= look.Approach && near && !tracked.Near && look.CameraMoved;
        tracked.Near = near;

        if (trigger && _time >= tracked.QuietUntil && (_burstCount < MaxBursts || Find(key) >= 0))
        {
            StartBurst(key);
            tracked.QuietUntil = _time + _definition.CooldownSeconds;
        }
    }

    /// <summary>Whether a vehicle started moving or began to brake to a stop since the last scan.</summary>
    private bool Moves(ref Tracked tracked, int speed)
    {
        var before = tracked.Speed;
        if (speed < 0 || before < 0)
        {
            return false;
        }

        if (before == 0)
        {
            tracked.TopSpeed = speed;
            tracked.Braking = false;
            return speed > 0;
        }

        tracked.TopSpeed = Math.Max(tracked.TopSpeed, speed);
        var slow = speed <= tracked.TopSpeed * _definition.BrakeSpeedFraction;
        if (!slow)
        {
            tracked.Braking = false;
            return false;
        }

        if (speed >= before || tracked.Braking)
        {
            return false;
        }

        tracked.Braking = true;
        return true;
    }

    private void StartBurst(int key)
    {
        var index = Find(key);
        if (index < 0)
        {
            index = _burstCount++;
            _bursts[index] = new Burst { Key = key };
            _filter[key & (FilterSize - 1)] = true;
        }

        _bursts[index].Remaining = _definition.Seconds; // A running burst goes on from its present level.
    }

    private void AdvanceBursts(float delta)
    {
        for (var i = _burstCount - 1; i >= 0; i--)
        {
            ref var burst = ref _bursts[i];
            burst.Remaining -= delta;
            if (burst.Remaining <= 0f)
            {
                RemoveBurst(i);
            }
            else if (burst.Remaining > _definition.FadeOutSeconds)
            {
                burst.Level = MathF.Min(1f, burst.Level + (delta / _definition.FadeInSeconds));
            }
            else
            {
                burst.Level = MathF.Min(burst.Level, burst.Remaining / _definition.FadeOutSeconds);
            }
        }
    }

    private void RemoveBurst(int index) => _bursts[index] = _bursts[--_burstCount];

    private int Find(int key)
    {
        for (var i = 0; i < _burstCount; i++)
        {
            if (_bursts[i].Key == key)
            {
                return i;
            }
        }

        return -1;
    }

    private struct Burst
    {
        public int Key;
        public float Remaining;
        public float Level;
    }

    /// <summary>What is remembered of a nearby vehicle between scans.</summary>
    private struct Tracked
    {
        public int LastScan;
        public int Speed;
        public int TopSpeed;
        public double QuietUntil;
        public bool Near;
        public bool Braking;
    }

    /// <summary>The camera of one scan.</summary>
    private readonly record struct Look(float CameraDistance, bool CameraMoved, bool Approach);
}
