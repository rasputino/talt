using System.Numerics;
using Talt.Client.Audio;
using Talt.Client.Rendering;
using Xunit;

namespace Talt.Client.Tests.Audio;

/// <summary>Vehicle engines fade out when the game pauses and fade back in when it resumes.</summary>
public class VehiclePauseTests
{
    private const float Frame = 0.05f;

    [Fact]
    public void Pause_FadesEnginesOutThenStopsThem()
    {
        var backend = new FakeAudioBackend();
        var definition = AudioTestData.Definition();
        using var audio = new AudioSystem(backend, definition, new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous });
        Run(audio, paused: false, seconds: 0.5f);
        var engine = Engine(backend);
        var playing = engine.Volume;
        Assert.True(playing > 0.5f);

        audio.Update(Scene(paused: true));
        Assert.True(engine.IsPlaying);
        Assert.InRange(engine.Volume, 0.01f, playing - 0.01f); // Fading, not cut.

        Run(audio, paused: true, seconds: definition.Vehicle.PauseFadeSeconds + 0.1f);
        Assert.False(engine.IsPlaying);

        // Staying paused keeps them silent.
        Run(audio, paused: true, seconds: 2f);
        Assert.DoesNotContain(backend.Voices, v => v.IsPlaying && v.Bus == AudioBus.Effects);
    }

    [Fact]
    public void Resume_StartsEnginesFromSilenceAndFadesThemIn()
    {
        var backend = new FakeAudioBackend();
        var definition = AudioTestData.Definition();
        using var audio = new AudioSystem(backend, definition, new PlayerSettings { VehicleSounds = VehicleSoundMode.Continuous });
        Run(audio, paused: false, seconds: 0.5f);
        var full = Engine(backend).Volume;
        Run(audio, paused: true, seconds: definition.Vehicle.PauseFadeSeconds + 0.1f);

        audio.Update(Scene(paused: false));
        var engine = Engine(backend);
        Assert.InRange(engine.Volume, 0f, full * 0.25f);

        Run(audio, paused: false, seconds: definition.Vehicle.PauseFadeSeconds * 0.5f);
        Assert.InRange(engine.Volume, full * 0.2f, full * 0.8f);

        Run(audio, paused: false, seconds: definition.Vehicle.PauseFadeSeconds);
        Assert.Equal(full, engine.Volume, 3);
    }

    [Fact]
    public void PauseFadeSeconds_IsValidated()
    {
        var definition = AudioTestData.Definition();
        definition.Vehicle.PauseFadeSeconds = 0f;
        var exception = Assert.Throws<InvalidDataException>(() => definition.Validate("audio", _ => true));
        Assert.Contains("pauseFadeSeconds", exception.Message, StringComparison.Ordinal);
    }

    private static FakeAudioBackend.FakeAudioVoice Engine(FakeAudioBackend backend) =>
        backend.Voices.Single(v => v.IsPlaying && v.Bus == AudioBus.Effects && v.Loop);

    private static void Run(AudioSystem audio, bool paused, float seconds)
    {
        for (var t = 0f; t < seconds; t += Frame)
        {
            audio.Update(Scene(paused));
        }
    }

    private static AudioScene Scene(bool paused) => new()
    {
        InGame = true,
        Paused = paused,
        CameraForward = Vector3.UnitZ,
        CameraRight = Vector3.UnitX,
        CameraDistance = 80f,
        Vehicles = new[] { new VehicleInstance(new Vector4(1, 0, 0, 0), default) },
        VehicleIds = new[] { 3 },
        DeltaSeconds = Frame,
    };
}
