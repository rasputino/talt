using System.Numerics;
using BenchmarkDotNet.Attributes;
using Talt.Client;
using Talt.Client.Audio;
using Talt.Client.Rendering;

namespace Talt.Benchmarks;

/// <summary>
/// Cost of the audio mixer for the reference vehicle count (feature 019 SC-002: under 0.5 ms per
/// frame and zero allocations after warm-up), and with a thousand trains sharing the voice budget
/// (feature 016 follow-up: trains use their locomotive's engine sound).
/// </summary>
[MemoryDiagnoser]
public class AudioBenchmarks
{
    private const int VehicleCount = 50_000;
    private const int TrainCount = 1_000;

    private AudioMixer _mixer = null!;
    private VehicleSoundTriggers _triggers = null!;
    private VehicleInstance[] _vehicles = null!;
    private int[] _ids = null!;
    private TrainAudioSource[] _trains = null!;

    [GlobalSetup]
    public void Setup()
    {
        var definition = new AudioDefinition
        {
            Version = 1,
            VoiceBudget = 8,
            OneShotVoices = 4,
            AmbientVoices = 2,
            MaxVehicleDistanceTiles = 220f,
            HysteresisTiles = 4f,
        };
        foreach (var cue in Enum.GetValues<AudioCue>())
        {
            var engine = cue == AudioCue.VehicleEngine;
            definition.Cues[cue.ToString()] = new SoundDefinition
            {
                File = $"effects/{cue}.{(engine ? "flac" : "wav")}",
                Bus = AudioBus.Effects,
                Gain = 1f,
                Priority = 1,
                Loop = engine,
                Stream = engine,
            };
        }

        var soundIds = Talt.Core.Vehicles.VehicleRules.Default.Models.Select(m => m.SoundId)
            .Concat(Talt.Core.Rails.RailRules.Default.Models.Select(m => m.SoundId))
            .Where(id => id != AudioDefinition.NoSound)
            .Distinct(StringComparer.Ordinal);
        foreach (var soundId in soundIds)
        {
            definition.Engines[soundId] = new SoundDefinition
            {
                File = $"effects/{soundId}.flac",
                Bus = AudioBus.Effects,
                Gain = 1f,
                Priority = 1,
                Loop = true,
                Stream = true,
            };
        }

        foreach (var environment in Enum.GetValues<AudioEnvironment>())
        {
            definition.Ambient[environment.ToString()] = new SoundDefinition
            {
                File = $"ambient/{environment}.flac",
                Bus = AudioBus.Ambient,
                Gain = 0.5f,
                Loop = true,
                Stream = true,
            };
        }

        definition.Music.Tracks = ["music/one.flac"];
        definition.Music.Gain = 0.8f;
        definition.Music.Stream = true;
        definition.Validate("audio", _ => true);

        _mixer = new AudioMixer(definition, new PlayerSettings());
        _triggers = new VehicleSoundTriggers(definition.Vehicle.Burst);
        _vehicles = new VehicleInstance[VehicleCount];
        _ids = new int[VehicleCount];
        for (var i = 0; i < VehicleCount; i++)
        {
            _vehicles[i] = new VehicleInstance(new Vector4((i % 250) * 2f, 0f, (i / 250) * 2f, 0f), default);
            _ids[i] = i;
        }

        _trains = new TrainAudioSource[TrainCount];
        for (var i = 0; i < TrainCount; i++)
        {
            _trains[i] = new TrainAudioSource(i, new Vector3((i % 40) * 12f, 0f, (i / 40) * 12f), "railDiesel");
        }

        for (var i = 0; i < 100; i++)
        {
            _mixer.UpdateVehicles(Scene(default));
            _mixer.UpdateVehicles(Scene(_trains));
        }
    }

    [Benchmark(Baseline = true)]
    public int UpdateVehicles()
    {
        _mixer.UpdateVehicles(Scene(default));
        return CountActive();
    }

    [Benchmark]
    public int UpdateVehiclesAndTrains()
    {
        _mixer.UpdateVehicles(Scene(_trains));
        return CountActive();
    }

    /// <summary>The default mode with a scan of the nearby vehicles in every update (the game does one every 0.1 s).</summary>
    [Benchmark]
    public int UpdateVehicleBursts()
    {
        _triggers.TriggerNow(123);
        var scene = Scene(_trains);
        _triggers.Update(scene, 0.1f, approach: true);
        _mixer.UpdateVehicles(scene, _triggers);
        return CountActive();
    }

    private int CountActive()
    {
        var active = 0;
        foreach (var slot in _mixer.VehicleSlots)
        {
            if (slot.Active)
            {
                active++;
            }
        }

        return active;
    }

    private AudioScene Scene(ReadOnlySpan<TrainAudioSource> trains) => new()
    {
        InGame = true,
        CameraTarget = new Vector3(250f, 0f, 100f),
        CameraForward = Vector3.UnitZ,
        CameraRight = Vector3.UnitX,
        CameraDistance = 400f,
        Vehicles = _vehicles,
        VehicleIds = _ids,
        Trains = trains,
        SelectedVehicleId = 123,
        HoveredVehicleId = 321,
        DeltaSeconds = 1f / 60f,
    };
}
