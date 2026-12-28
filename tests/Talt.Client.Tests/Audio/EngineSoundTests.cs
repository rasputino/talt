using System.Numerics;
using Talt.Client.Audio;
using Talt.Client.Rendering;
using Talt.Core.Rails;
using Talt.Core.Vehicles;
using Talt.Tests.Support;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>Per-model engine sounds (feature 016 follow-up): data, validation, trains and the hot path.</summary>
public class EngineSoundTests
{
    [Fact]
    public void ShippedDefinition_IsValidAndGivesModelsDistinctEngines()
    {
        // The real files are copied next to the test assembly, so this also checks every engine loop ships.
        var definition = AudioDefinition.Load(AudioAssets.DefaultRoot);

        var road = VehicleRules.Default.Models;
        var rail = RailRules.Default.Models;
        Assert.All(road, m => Assert.NotNull(definition.Engine(m.SoundId)));
        Assert.All(rail.Where(m => m.Kind == RollingStockKind.Locomotive), m => Assert.NotNull(definition.Engine(m.SoundId)));
        Assert.All(rail.Where(m => m.Kind == RollingStockKind.Wagon), m => Assert.Equal(AudioDefinition.NoSound, m.SoundId));

        // Different powers sound different, and every engine loop is used by some model.
        var used = road.Select(m => m.SoundId).Concat(rail.Select(m => m.SoundId)).Where(id => id != AudioDefinition.NoSound).ToHashSet();
        Assert.True(used.Count >= 6, $"only {used.Count} distinct engine sounds");
        Assert.Equal(used.Order(StringComparer.Ordinal), definition.Engines.Keys.Order(StringComparer.Ordinal));
        Assert.NotEqual(Sound(road, "bus-townsman"), Sound(road, "bus-voltline"));
        Assert.NotEqual(Sound(road, "truck-tipper"), Sound(road, "truck-bracken"));
        Assert.NotEqual(Sound(rail, "loco-ironhorse"), Sound(rail, "loco-meridian"));
        Assert.NotEqual(Sound(rail, "loco-meridian"), Sound(rail, "loco-aurora"));
        Assert.NotEqual(Sound(rail, "loco-meridian"), Sound(rail, "railcar-swift"));
        Assert.All(definition.Engines.Values.SelectMany(e => e.AllFiles), f => Assert.StartsWith("effects/engine-", f, StringComparison.Ordinal));
    }

    [Fact]
    public void EngineReferencedByAModel_MustBeDefined()
    {
        var definition = AudioTestData.Definition();
        var missing = VehicleRules.Default.Models[0].SoundId;
        definition.Engines.Remove(missing);
        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
        Assert.Contains($"unknown engine sound '{missing}'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EngineIdsAreCaseSensitive()
    {
        var definition = AudioTestData.Definition();
        var id = VehicleRules.Default.Models[0].SoundId;
        definition.Engines.Remove(id);
        definition.Engines[id.ToUpperInvariant()] = AudioTestData.Engine(id);
        Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
    }

    [Fact]
    public void NoneIsReservedAndNotAnEngine()
    {
        var definition = AudioTestData.Definition();
        definition.Engines[AudioDefinition.NoSound] = AudioTestData.Engine("silence");
        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
        Assert.Contains("must not define 'none'", exception.Message, StringComparison.Ordinal);
        Assert.Null(AudioTestData.Definition().Engine(AudioDefinition.NoSound));
    }

    [Theory]
    [InlineData("loop")]
    [InlineData("bus")]
    [InlineData("file")]
    public void InvalidEngine_IsRejected(string field)
    {
        var definition = AudioTestData.Definition();
        var engine = AudioTestData.Engine("extra");
        switch (field)
        {
            case "loop": engine.Loop = false; break;
            case "bus": engine.Bus = AudioBus.Music; break;
            case "file": engine.File = "../outside.flac"; break;
        }

        definition.Engines["extra"] = engine;
        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
        Assert.Contains("engines.extra", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TrainSource_IsTheLeadingSoundingPart()
    {
        var models = RailRules.Default.Models;
        var wagon = Index(models, "wagon-coach");
        var steam = Index(models, "loco-ironhorse");
        var diesel = Index(models, "loco-meridian");
        TrainPartPose[] poses =
        [
            // Train 3 runs wagon-first (pushed): the locomotive behind it is still the one heard.
            new(3, wagon, new Vector3(1, 0, 1), Vector2.UnitX, false),
            new(3, steam, new Vector3(2, 0, 1), Vector2.UnitX, false),
            new(3, diesel, new Vector3(3, 0, 1), Vector2.UnitX, false),
            // Train 4 is wagons only and stays silent.
            new(4, wagon, new Vector3(9, 0, 9), Vector2.UnitX, false),
            new(5, diesel, new Vector3(20, 0, 5), Vector2.UnitX, false),
            new(5, wagon, new Vector3(21, 0, 5), Vector2.UnitX, false),
        ];
        var into = new TrainAudioSource[poses.Length];
        var count = TrainAudioSources.Build(poses, models, into);
        Assert.Equal(2, count);
        Assert.Equal(new TrainAudioSource(3, new Vector3(2, 0, 1), models[steam].SoundId), into[0]);
        Assert.Equal(new TrainAudioSource(5, new Vector3(20, 0, 5), models[diesel].SoundId), into[1]);
    }

    [Fact]
    public void Trains_ShareTheVoiceBudgetWithoutClashingWithRoadIds()
    {
        var mixer = new AudioMixer(AudioTestData.Definition(), new PlayerSettings());
        VehicleInstance[] vehicles = [new(new Vector4(2, 0, 0, 0), default)];
        int[] ids = [7];
        TrainAudioSource[] trains = [new(7, new Vector3(1, 0, 0), "railSteam"), new(0, new Vector3(3, 0, 0), "railDiesel")];
        mixer.UpdateVehicles(Scene(vehicles, ids, trains));
        var active = mixer.VehicleSlots.ToArray().Where(s => s.Active).Select(s => s.VehicleId).Order().ToArray();
        Assert.Equal([AudioMixer.TrainKey(7), AudioMixer.TrainKey(0), 7], active);
        Assert.True(AudioMixer.IsTrainKey(AudioMixer.TrainKey(0)));
        Assert.False(AudioMixer.IsTrainKey(-1)); // The empty slot id is never a train.
        Assert.Equal(7, AudioMixer.TrainIdOf(AudioMixer.TrainKey(7)));
    }

    [Fact]
    public void Train_PlaysItsLocomotiveEngine()
    {
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, AudioTestData.Definition(), new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous });
        var steam = Sound(RailRules.Default.Models, "loco-ironhorse");
        TrainAudioSource[] trains = [new(0, new Vector3(1, 0, 0), steam)];
        audio.Update(Scene([], [], trains));
        var voice = backend.VoicePlaying($"{steam}.flac");
        Assert.NotNull(voice);
        Assert.True(voice.Loop);
        Assert.True(voice.Stream);
        Assert.Null(backend.VoicePlaying("VehicleEngine.flac"));
    }

    [Fact]
    public void VehicleWithoutAModel_KeepsTheGenericEngine()
    {
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, AudioTestData.Definition(), new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous });
        audio.Update(Scene([new(new Vector4(1, 0, 0, 0), default)], [5], []));
        Assert.NotNull(backend.VoicePlaying("VehicleEngine.flac"));
    }

    [Fact]
    public void MixerUpdateWithTrains_DoesNotAllocateAfterWarmUp()
    {
        var mixer = new AudioMixer(AudioTestData.Definition(), new PlayerSettings());
        var vehicles = new VehicleInstance[500];
        var ids = new int[500];
        for (var i = 0; i < vehicles.Length; i++)
        {
            vehicles[i] = new VehicleInstance(new Vector4((i % 50) * 2f, 0f, (i / 50) * 2f, 0f), default);
            ids[i] = i;
        }

        var trains = new TrainAudioSource[200];
        for (var i = 0; i < trains.Length; i++)
        {
            trains[i] = new TrainAudioSource(i, new Vector3(i % 20, 0f, i / 20), "railDiesel");
        }

        AllocationAssert.NoSteadyStateAllocations(() => mixer.UpdateVehicles(Scene(vehicles, ids, trains)), iterationsPerRound: 1000, "1000 audio updates with trains");
    }

    [Fact]
    public void TrainSourceBuild_DoesNotAllocate()
    {
        var models = RailRules.Default.Models;
        var loco = Index(models, "loco-meridian");
        var wagon = Index(models, "wagon-hopper");
        var poses = new TrainPartPose[300];
        for (var i = 0; i < poses.Length; i++)
        {
            poses[i] = new TrainPartPose(i / 3, i % 3 == 0 ? loco : wagon, new Vector3(i, 0, 0), Vector2.UnitX, false);
        }

        var into = new TrainAudioSource[poses.Length];
        AllocationAssert.NoSteadyStateAllocations(() => TrainAudioSources.Build(poses, models, into), iterationsPerRound: 1000, "1000 train audio source builds");
        Assert.Equal(100, TrainAudioSources.Build(poses, models, into));
    }

    private static string Sound(IReadOnlyList<VehicleModel> models, string id) => models.First(m => m.Id == id).SoundId;

    private static string Sound(IReadOnlyList<RollingStockModel> models, string id) => models.First(m => m.Id == id).SoundId;

    private static int Index(IReadOnlyList<RollingStockModel> models, string id)
    {
        for (var i = 0; i < models.Count; i++)
        {
            if (models[i].Id == id)
            {
                return i;
            }
        }

        throw new InvalidOperationException(id);
    }

    private static AudioScene Scene(VehicleInstance[] vehicles, int[] ids, TrainAudioSource[] trains) => new()
    {
        InGame = true,
        CameraTarget = Vector3.Zero,
        CameraForward = Vector3.UnitZ,
        CameraRight = Vector3.UnitX,
        CameraDistance = 40f,
        Vehicles = vehicles,
        VehicleIds = ids,
        Trains = trains,
        SelectedVehicleId = -1,
        HoveredVehicleId = -1,
        DeltaSeconds = 1f / 60f,
    };
}
