using System.Numerics;
using Talt.Client.Audio;
using Talt.Client.Rendering;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>
/// Sounds with several recordings (<c>files</c> in audio.json): validation, a stable random pick per
/// vehicle and ambience that alternates between its recordings.
/// </summary>
public class SoundVariantTests
{
    private static readonly string[] EngineFiles = ["effects/a.flac", "effects/b.flac", "effects/c.flac"];

    [Fact]
    public void Files_ResolveEveryVariant()
    {
        var definition = DefinitionWithVariants();
        var engine = definition.Cue(AudioCue.VehicleEngine);
        Assert.Equal(3, engine.FullPaths.Length);
        Assert.Equal(engine.FullPaths[0], engine.FullPath);
        Assert.Equal(EngineFiles, engine.AllFiles);
        Assert.Equal(engine.FullPaths[1], engine.Variant(4));

        // A single-file sound still has one variant.
        var click = definition.Cue(AudioCue.InterfaceClick);
        Assert.Equal([click.FullPath], click.FullPaths);
    }

    [Theory]
    [InlineData("both", "either file or files")]
    [InlineData("repeat", "must not repeat")]
    [InlineData("outside", "files[1] must be a relative path")]
    [InlineData("missing", "files[2] 'effects/c.flac' does not exist")]
    public void Files_AreValidated(string problem, string message)
    {
        var definition = AudioTestData.Definition();
        var engine = definition.Cues[nameof(AudioCue.VehicleEngine)];
        engine.Files = [.. EngineFiles];
        engine.File = string.Empty;
        Func<string, bool> exists = _ => true;
        switch (problem)
        {
            case "both": engine.File = "effects/a.flac"; break;
            case "repeat": engine.Files[1] = engine.Files[0]; break;
            case "outside": engine.Files[1] = "../b.flac"; break;
            case "missing": exists = path => Path.GetFileName(path) != "c.flac"; break;
        }

        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", exists));
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Vehicles_PickVariantsAtRandomButKeepTheirOwn()
    {
        var picks = new HashSet<string>(StringComparer.Ordinal);
        for (var vehicle = 0; vehicle < 24; vehicle++)
        {
            var first = EnginePlayedBy(vehicle, seed: 1);
            Assert.Equal(first, EnginePlayedBy(vehicle, seed: 1));
            picks.Add(first);
        }

        Assert.Equal(3, picks.Count);

        // Another game shuffles which vehicle gets which recording.
        var differs = Enumerable.Range(0, 24).Any(v => EnginePlayedBy(v, seed: 1) != EnginePlayedBy(v, seed: 2));
        Assert.True(differs);
    }

    [Fact]
    public void Vehicle_KeepsItsVariantWhenItsVoiceIsReassigned()
    {
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, DefinitionWithVariants(), new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous }, randomSeed: 5);
        audio.Update(Scene(vehicleId: 9, x: 1f));
        var before = PlayingEngine(backend);
        audio.Update(Scene(vehicleId: -1, x: 1f));
        for (var i = 0; i < 10; i++)
        {
            audio.Update(Scene(vehicleId: -1, x: 1f));
        }

        audio.Update(Scene(vehicleId: 9, x: 1f));
        Assert.Equal(before, PlayingEngine(backend));
    }

    [Fact]
    public void Ambience_AlternatesBetweenItsRecordings()
    {
        var game = GameSetup.Create(new NewGameOptions(ChunksPerSide: 4, VehicleCount: 0, Seed: 3));
        var definition = DefinitionWithVariants();
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, definition, new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous }, randomSeed: 11);
        audio.SetGame(game.Map);

        var seconds = definition.AmbientVariantSeconds * 6;
        for (var t = 0f; t < seconds; t += 0.1f)
        {
            audio.Update(new AudioScene { InGame = true, CameraDistance = 80f, DeltaSeconds = 0.1f });
        }

        var started = backend.Started.Where(s => s.Bus == AudioBus.Ambient).Select(s => s.File).ToList();

        // About one change per period, never the same recording twice in a row.
        Assert.InRange(started.Count, 5, 8);
        for (var i = 1; i < started.Count; i++)
        {
            Assert.NotEqual(started[i - 1], started[i]);
        }

        Assert.True(started.Distinct(StringComparer.Ordinal).Count() >= 2);
    }

    private static string EnginePlayedBy(int vehicleId, int seed)
    {
        var backend = new FakeAudioBackend();
        using var audio = new AudioSystem(backend, DefinitionWithVariants(), new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous }, seed);
        audio.Update(Scene(vehicleId, x: 1f));
        return PlayingEngine(backend);
    }

    private static string PlayingEngine(FakeAudioBackend backend)
    {
        var voice = backend.Voices.Single(v => v.IsPlaying && v.Bus == AudioBus.Effects && v.Loop);
        return Path.GetFileName(voice.File!);
    }

    private static AudioScene Scene(int vehicleId, float x)
    {
        var vehicles = vehicleId < 0 ? Array.Empty<VehicleInstance>() : [new VehicleInstance(new Vector4(x, 0, 0, 0), default)];
        var ids = vehicleId < 0 ? Array.Empty<int>() : [vehicleId];
        return new AudioScene
        {
            InGame = true,
            CameraForward = Vector3.UnitZ,
            CameraRight = Vector3.UnitX,
            CameraDistance = 80f,
            Vehicles = vehicles,
            VehicleIds = ids,
            DeltaSeconds = 0.05f,
        };
    }

    private static AudioDefinition DefinitionWithVariants()
    {
        var definition = AudioTestData.Definition();
        var engine = definition.Cues[nameof(AudioCue.VehicleEngine)];
        engine.File = string.Empty;
        engine.Files = [.. EngineFiles];
        foreach (var (name, ambient) in definition.Ambient)
        {
            ambient.File = string.Empty;
            ambient.Files = [$"ambient/{name}-1.flac", $"ambient/{name}-2.flac", $"ambient/{name}-3.flac"];
        }

        definition.Validate("audio", _ => true);
        return definition;
    }
}
