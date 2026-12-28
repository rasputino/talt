using System.Numerics;
using Talt.Client.Audio;
using Talt.Client.Rendering;
using Talt.Core.Rails;
using Talt.Tests.Support;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>Short engine sounds: when a vehicle starts, brakes, is approached by the camera or is opened.</summary>
public class VehicleSoundTriggersTests
{
    private const float Frame = 0.05f;
    private const float FarCamera = 200f;
    private const float CloseCamera = 30f;
    private static readonly int Key = AudioMixer.TrainKey(1);

    private readonly VehicleBurstDefinition _definition = new();

    [Fact]
    public void SteadyVehicle_IsSilent()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 20f, speed: 100);
        Assert.False(triggers.IsActive(Key));
    }

    [Fact]
    public void StartingVehicle_SoundsBrieflyWithFades()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 0);
        Assert.False(triggers.IsActive(Key));

        var levels = new List<float>();
        for (var t = 0f; t < 5f; t += Frame)
        {
            Step(triggers, speed: 50);
            levels.Add(triggers.LevelOf(Key));
        }

        var heard = levels.Count(l => l > 0f) * Frame;
        Assert.InRange(heard, _definition.Seconds - 0.2f, _definition.Seconds + 0.1f);
        Assert.Equal(1f, levels.Max());
        var steps = levels.Zip(levels.Skip(1), (a, b) => MathF.Abs(a - b)).Max();
        Assert.True(steps <= (Frame / _definition.FadeInSeconds) + 0.01f, $"jump of {steps}");
        Assert.Equal(0f, levels[^1]);
    }

    [Fact]
    public void BrakingToAStop_SoundsOnce_ButSlowingDownDoesNot()
    {
        _definition.CooldownSeconds = 0f;
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 100);
        Run(triggers, 1f, speed: 60);
        Assert.False(triggers.IsActive(Key));

        Run(triggers, 0.2f, speed: 30);
        Assert.True(triggers.IsActive(Key));
        Run(triggers, 0.2f, speed: 10);
        Run(triggers, 4f, speed: 0);
        Assert.False(triggers.IsActive(Key)); // Stopping itself did not start a second one.
    }

    [Fact]
    public void Cooldown_SilencesStopAndGoTraffic()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 0);
        Run(triggers, 0.5f, speed: 50);
        Assert.True(triggers.IsActive(Key));
        Run(triggers, 3f, speed: 0);
        Run(triggers, 1f, speed: 50);
        Assert.False(triggers.IsActive(Key));

        Run(triggers, 5f, speed: 0);
        Run(triggers, 0.5f, speed: 50);
        Assert.True(triggers.IsActive(Key));
    }

    [Fact]
    public void ApproachingCamera_SoundsOnlyInItsMode()
    {
        foreach (var approach in new[] { true, false })
        {
            var triggers = new VehicleSoundTriggers(_definition);
            Run(triggers, 1f, speed: 100, approach: approach);
            Run(triggers, 0.3f, speed: 100, camera: CloseCamera, approach: approach);
            Assert.Equal(approach, triggers.IsActive(Key));

            // Staying close does not repeat it.
            Run(triggers, 30f, speed: 100, camera: CloseCamera, approach: approach);
            Assert.False(triggers.IsActive(Key));
        }
    }

    [Fact]
    public void VehiclePassingAStillCamera_IsSilent()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 100, x: 40f, camera: CloseCamera);
        Run(triggers, 1f, speed: 100, x: 2f, camera: CloseCamera);
        Assert.False(triggers.IsActive(Key));
    }

    [Fact]
    public void VehicleLeavingADepot_Sounds_ButOneDrivingIntoEarshotDoesNot()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 0, x: 1000f);
        Run(triggers, 0.3f, speed: 100, x: _definition.MotionDistanceTiles - 1f);
        Assert.False(triggers.IsActive(Key));

        triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 0, x: 1000f);
        Run(triggers, 0.3f, speed: 100, x: 20f);
        Assert.True(triggers.IsActive(Key));
    }

    [Fact]
    public void Pause_FreezesTheBurst()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        Run(triggers, 1f, speed: 0);
        Run(triggers, 1f, speed: 50);
        var level = triggers.LevelOf(Key);
        for (var i = 0; i < 200; i++)
        {
            triggers.Update(Scene(50, 1f, FarCamera, paused: true), Frame, approach: true);
        }

        Assert.Equal(level, triggers.LevelOf(Key));
        triggers.TriggerNow(77);
        Assert.False(triggers.IsActive(77));
    }

    [Fact]
    public void ManyOpenedVehicles_KeepTheNewest()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        for (var i = 0; i < VehicleSoundTriggers.MaxBursts + 10; i++)
        {
            triggers.TriggerNow(i);
        }

        Assert.Equal(VehicleSoundTriggers.MaxBursts, triggers.ActiveBursts);
        Assert.True(triggers.IsActive(VehicleSoundTriggers.MaxBursts + 9));
    }

    [Theory]
    [InlineData(VehicleSoundMode.Continuous, true, true)]
    [InlineData(VehicleSoundMode.StartStop, false, false)]
    [InlineData(VehicleSoundMode.StartStopAndApproach, true, false)]
    public void OpeningAVehicle_IsHeardAccordingToTheMode(VehicleSoundMode mode, bool heard, bool heardLater)
    {
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, AudioTestData.Definition(), new PlayerSettings { VehicleSounds = mode });
        Play(audio, 1f);
        audio.PlayVehicleOpened(Key);
        Play(audio, 1f);
        Assert.Equal(heard, EngineHeard(backend));
        Play(audio, 4f);
        Assert.Equal(heardLater, EngineHeard(backend));
    }

    [Fact]
    public void ChangingTheMode_AppliesAtOnce()
    {
        var backend = new FakeAudioBackend();
        var settings = new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous };
        using var audio = new AudioSystem(backend, AudioTestData.Definition(), settings);
        Play(audio, 1f);
        Assert.True(EngineHeard(backend));
        settings.VehicleSounds = VehicleSoundMode.StartStop;
        audio.ApplySettings(settings);
        Play(audio, 0.5f);
        Assert.False(EngineHeard(backend));
    }

    [Theory]
    [InlineData("seconds")]
    [InlineData("fades")]
    [InlineData("approachDistanceTiles")]
    [InlineData("brakeSpeedFraction")]
    public void InvalidBurst_IsRejected(string field)
    {
        var definition = AudioTestData.Definition();
        var burst = definition.Vehicle.Burst;
        switch (field)
        {
            case "seconds": burst.Seconds = 0f; break;
            case "fades": burst.FadeOutSeconds = burst.Seconds; break;
            case "approachDistanceTiles": burst.ApproachDistanceTiles = burst.MotionDistanceTiles + 1f; break;
            default: burst.BrakeSpeedFraction = 1f; break;
        }

        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
        Assert.Contains(field, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SimulatedVehicle_SoundsWhenItMovesOff_ButNotAllTheTime(bool rail)
    {
        var session = new GameSession(
            GameSetup.Create(new NewGameOptions(ChunksPerSide: 8, VehicleCount: 0, Seed: rail ? 3 : 2, SeedVehicles: rail ? 0 : 4, SeedTrains: rail ? 2 : 0)),
            new SessionOptions(),
            fastForwardUnlocked: true);
        session.Simulation.ProcessPendingCommands();
        if (rail)
        {
            var trains = session.Simulation.Trains!;
            session.Submit(new StartTrainCommand(session.Construction.Player.Id, trains.TrainAt(0).Id, true));
        }

        var id = rail ? session.Simulation.Trains!.TrainAt(0).Id : session.RoadVehicles!.IdAt(0);
        var key = rail ? AudioMixer.TrainKey(id) : id;
        var triggers = new VehicleSoundTriggers(_definition);
        var bursts = 0;
        var activeTicks = 0;
        var wasActive = false;
        const int Ticks = 6000; // Five minutes at normal speed.
        for (var i = 0; i < Ticks; i++)
        {
            session.Advance(0.05); // One tick.
            session.BuildInstances();
            var target = Vector3.Zero;
            if (rail)
            {
                _ = session.TryGetTrainPosition(id, out target);
            }
            else
            {
                var position = session.Instances[session.InstanceIds.IndexOf(id)].Position;
                target = new Vector3(position.X, position.Y, position.Z);
            }

            triggers.Update(
                new AudioScene
                {
                    InGame = true,
                    CameraTarget = target,
                    CameraDistance = FarCamera,
                    Vehicles = session.Instances,
                    VehicleIds = session.InstanceIds,
                    RoadVehicles = session.RoadVehicles,
                    Trains = session.TrainSounds,
                },
                0.05f,
                approach: false);
            var active = triggers.IsActive(key);
            bursts += active && !wasActive ? 1 : 0;
            activeTicks += active ? 1 : 0;
            wasActive = active;
        }

        Assert.True(bursts >= 1, "the vehicle was never heard");
        Assert.InRange(activeTicks, 1, Ticks / 2);
    }

    [Fact]
    public void Update_DoesNotAllocate()
    {
        var triggers = new VehicleSoundTriggers(_definition);
        var vehicles = new VehicleInstance[3000];
        var ids = new int[vehicles.Length];
        for (var i = 0; i < vehicles.Length; i++)
        {
            vehicles[i] = new VehicleInstance(new Vector4(i % 50, 0f, i / 50f, 0f), default);
            ids[i] = i;
        }

        var trains = new TrainAudioSource[200];
        var tick = 0;
        AllocationAssert.NoSteadyStateAllocations(
            () =>
            {
                tick++;
                for (var i = 0; i < trains.Length; i++)
                {
                    trains[i] = new TrainAudioSource(i + (tick / 50 % 7 * 200), new Vector3(i % 20, 0f, i / 20), "railDiesel", tick % 40 < 20 ? 0 : 50);
                }

                triggers.Update(
                    new AudioScene { InGame = true, CameraDistance = 30f, CameraTarget = new Vector3(tick % 30, 0, 0), Vehicles = vehicles, VehicleIds = ids, Trains = trains },
                    0.1f,
                    approach: true);
            },
            iterationsPerRound: 500,
            "500 vehicle sound scans");
    }

    private static bool EngineHeard(FakeAudioBackend backend) => backend.Voices.Any(v => v.IsPlaying && v.Bus == AudioBus.Effects && v.Loop);

    private static void Play(AudioSystem audio, float seconds)
    {
        for (var t = 0f; t < seconds; t += Frame)
        {
            audio.Update(Scene(100, 1f, FarCamera));
        }
    }

    private static void Run(VehicleSoundTriggers triggers, float seconds, int speed, float x = 1f, float camera = FarCamera, bool approach = true)
    {
        for (var t = 0f; t < seconds; t += Frame)
        {
            Step(triggers, speed, x, camera, approach);
        }
    }

    private static void Step(VehicleSoundTriggers triggers, int speed, float x = 1f, float camera = FarCamera, bool approach = true) =>
        triggers.Update(Scene(speed, x, camera), Frame, approach);

    private static AudioScene Scene(int speed, float x, float camera, bool paused = false) => new()
    {
        InGame = true,
        Paused = paused,
        CameraForward = Vector3.UnitZ,
        CameraRight = Vector3.UnitX,
        CameraDistance = camera,
        Trains = new[] { new TrainAudioSource(1, new Vector3(x, 0, 0), "railDiesel", speed) },
        SelectedVehicleId = -1,
        HoveredVehicleId = -1,
        DeltaSeconds = Frame,
    };
}
