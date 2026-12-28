using System.Globalization;
using System.Text.Json.Serialization;

namespace Talt.Client.Audio;

/// <summary>One sound asset and how it is mixed (data-model.md SoundDefinition).</summary>
internal sealed class SoundDefinition
{
    /// <summary>Path relative to the audio root, using forward slashes in the data file.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>
    /// Alternative recordings of the same sound, used instead of <see cref="File"/>: the audio system
    /// picks one at random (a vehicle keeps its pick; ambience alternates between them).
    /// </summary>
    public string[]? Files { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<AudioBus>))]
    public AudioBus Bus { get; set; } = AudioBus.Effects;

    /// <summary>Gain applied before the bus volume; 0–2.</summary>
    public float Gain { get; set; } = 1f;

    /// <summary>Higher wins when one-shot voices are scarce; 0–100.</summary>
    public int Priority { get; set; }

    public bool Loop { get; set; }

    public bool Stream { get; set; }

    /// <summary>Absolute path of the first (or only) file, filled in while validating the data file.</summary>
    [JsonIgnore]
    public string FullPath { get; set; } = string.Empty;

    /// <summary>Absolute paths of every variant (one entry when only <see cref="File"/> is set).</summary>
    [JsonIgnore]
    public string[] FullPaths { get; set; } = [];

    /// <summary>The relative paths this sound plays, in data order.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> AllFiles => Files is { Length: > 0 } ? Files : [File];

    /// <summary>The absolute path of one variant; any index is folded into range.</summary>
    public string Variant(int index) =>
        FullPaths.Length == 0 ? FullPath : FullPaths[(int)((uint)index % (uint)FullPaths.Length)];
}

/// <summary>The streamed music playlist definition (data-model.md MusicDefinition).</summary>
internal sealed class MusicDefinition
{
    public string[] Tracks { get; set; } = [];

    public float Gain { get; set; } = 0.8f;

    public bool Stream { get; set; } = true;

    /// <summary>Absolute track paths filled in while validating the data file.</summary>
    [JsonIgnore]
    public string[] FullTracks { get; set; } = [];
}

/// <summary>Distance, zoom and pan curves for vehicle engines (data-model.md VehicleMixDefinition).</summary>
internal sealed class VehicleMixDefinition
{
    public float FullVolumeDistanceTiles { get; set; } = 18f;

    public float Rolloff { get; set; } = 1.4f;

    public float ZoomReference { get; set; } = 80f;

    public float MinZoomGain { get; set; } = 0.2f;

    public float BehindGain { get; set; } = 0.65f;

    public float PanWidth { get; set; } = 0.8f;

    /// <summary>How long vehicle sounds take to fade out when the game pauses and back in when it resumes.</summary>
    public float PauseFadeSeconds { get; set; } = 0.6f;

    /// <summary>Short engine sounds of the non-continuous modes (<see cref="VehicleSoundMode"/>).</summary>
    public VehicleBurstDefinition Burst { get; set; } = new();
}

/// <summary>When and for how long an engine is heard when vehicles do not sound continuously.</summary>
internal sealed class VehicleBurstDefinition
{
    /// <summary>Whole length of one burst, both fades included.</summary>
    public float Seconds { get; set; } = 2.5f;

    public float FadeInSeconds { get; set; } = 0.3f;

    public float FadeOutSeconds { get; set; } = 0.8f;

    /// <summary>Real time from the start of a vehicle's burst until movement or the camera can start another; a click ignores it.</summary>
    public float CooldownSeconds { get; set; } = 8f;

    /// <summary>Real time between two looks at the speeds of nearby vehicles.</summary>
    public float ScanSeconds { get; set; } = 0.1f;

    /// <summary>Vehicles farther than this from the camera target do not sound when they start or brake.</summary>
    public float MotionDistanceTiles { get; set; } = 60f;

    /// <summary>A vehicle that slows down below this part of its top speed since it last started is about to stop.</summary>
    public float BrakeSpeedFraction { get; set; } = 0.35f;

    /// <summary>The camera is close to a vehicle within this distance of its target…</summary>
    public float ApproachDistanceTiles { get; set; } = 12f;

    /// <summary>…while it is zoomed in at least this much.</summary>
    public float ApproachCameraDistance { get; set; } = 45f;
}

/// <summary>
/// Validated contents of <c>Audio/Data/audio.json</c> (feature 019, data-model.md AudioDefinition and
/// contracts/audio-api.md). Every player-facing value lives in the data file; code only refers to
/// cue, bus and environment ids.
/// </summary>
internal sealed class AudioDefinition
{
    public const int CurrentVersion = 1;

    /// <summary>The <c>soundId</c> of a vehicle model that makes no engine sound of its own (wagons).</summary>
    public const string NoSound = "none";

    public int Version { get; set; } = CurrentVersion;

    public int VoiceBudget { get; set; } = 8;

    public int OneShotVoices { get; set; } = 4;

    public int AmbientVoices { get; set; } = 2;

    public float MaxVehicleDistanceTiles { get; set; } = 220f;

    public float HysteresisTiles { get; set; } = 4f;

    /// <summary>How long one recording of an ambient bed plays before it crossfades to another of its variants.</summary>
    public float AmbientVariantSeconds { get; set; } = 90f;

    /// <summary>Length of the crossfade between two variants of the same ambient bed.</summary>
    public float AmbientVariantFadeSeconds { get; set; } = 6f;

    public Dictionary<string, SoundDefinition> Cues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Engine loops that vehicle models reference by their <c>soundId</c> (ids match exactly). The
    /// <see cref="AudioCue.VehicleEngine"/> cue stays the generic engine for vehicles without a model.
    /// </summary>
    public Dictionary<string, SoundDefinition> Engines { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, SoundDefinition> Ambient { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public MusicDefinition Music { get; set; } = new();

    public VehicleMixDefinition Vehicle { get; set; } = new();

    /// <summary>Cues indexed by <see cref="AudioCue"/> after validation.</summary>
    [JsonIgnore]
    public SoundDefinition[] CueByIndex { get; private set; } = [];

    /// <summary>Ambient beds indexed by <see cref="AudioEnvironment"/> after validation.</summary>
    [JsonIgnore]
    public SoundDefinition[] AmbientByIndex { get; private set; } = [];

    /// <summary>Absolute audio root filled in while loading.</summary>
    [JsonIgnore]
    public string AudioRoot { get; private set; } = string.Empty;

    public SoundDefinition Cue(AudioCue cue) => CueByIndex[(int)cue];

    public SoundDefinition AmbientBed(AudioEnvironment environment) => AmbientByIndex[(int)environment];

    /// <summary>
    /// The engine loop a vehicle model's <c>soundId</c> names; null for <see cref="NoSound"/> or an id
    /// this definition does not know. Allocation-free (one dictionary lookup).
    /// </summary>
    public SoundDefinition? Engine(string soundId) =>
        Engines.TryGetValue(soundId, out var engine) ? engine : null;

    /// <summary>Loads and validates the embedded definition against the audio assets on disk.</summary>
    public static AudioDefinition Load(string audioRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioRoot);
        var definition = DataFiles.Load<AudioDefinition>("audio.json");
        definition.Validate(audioRoot);
        return definition;
    }

    /// <summary>Validates every rule in data-model.md; throws a clear <see cref="InvalidDataException"/>.</summary>
    internal void Validate(string audioRoot, Func<string, bool>? fileExists = null)
    {
        fileExists ??= System.IO.File.Exists;
        AudioRoot = audioRoot;
        if (Version != CurrentVersion)
        {
            throw Invalid($"version must be {CurrentVersion}, got {Version.ToString(CultureInfo.InvariantCulture)}");
        }

        if (VoiceBudget is < 1 or > 32)
        {
            throw Invalid($"voiceBudget must be between 1 and 32, got {VoiceBudget.ToString(CultureInfo.InvariantCulture)}");
        }

        if (OneShotVoices is < 1 or > 16)
        {
            throw Invalid($"oneShotVoices must be between 1 and 16, got {OneShotVoices.ToString(CultureInfo.InvariantCulture)}");
        }

        if (AmbientVoices is < 2 or > 8)
        {
            throw Invalid($"ambientVoices must be between 2 and 8, got {AmbientVoices.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!IsPositive(MaxVehicleDistanceTiles))
        {
            throw Invalid("maxVehicleDistanceTiles must be greater than zero");
        }

        if (HysteresisTiles is < 0 or > 20)
        {
            throw Invalid("hysteresisTiles must be between 0 and 20");
        }

        Require(AmbientVariantSeconds is >= 10 and <= 3600, "ambientVariantSeconds must be between 10 and 3600");
        Require(AmbientVariantFadeSeconds is >= 0.5f and <= 30 && AmbientVariantFadeSeconds < AmbientVariantSeconds,
            "ambientVariantFadeSeconds must be between 0.5 and 30 and shorter than ambientVariantSeconds");

        if (Cues is null || Ambient is null || Engines is null)
        {
            throw Invalid("cues, engines and ambient must be objects");
        }

        ValidateEngines(fileExists);
        foreach (var model in Talt.Core.Vehicles.VehicleRules.Default.Models)
        {
            ValidateSoundId(model.SoundId, $"road model {model.Id}");
        }

        foreach (var model in Talt.Core.Rails.RailRules.Default.Models)
        {
            ValidateSoundId(model.SoundId, $"rail model {model.Id}");
            Require(model.Kind != Talt.Core.Rails.RollingStockKind.Locomotive || model.SoundId != NoSound,
                $"rail model {model.Id} is a locomotive and must reference an engine sound, not '{NoSound}'");
        }

        ValidateVehicle(Vehicle);
        ValidateMusic(Music, fileExists);

        CueByIndex = new SoundDefinition[Enum.GetValues<AudioCue>().Length];
        foreach (var cue in Enum.GetValues<AudioCue>())
        {
            if (!TryGet(Cues, cue.ToString(), out var sound) || sound is null)
            {
                throw Invalid($"cues must define {cue}");
            }

            ValidateSound(sound, $"cues.{cue}", fileExists);
            if (cue == AudioCue.VehicleEngine)
            {
                Require(sound.Loop && sound.Stream, $"cues.{cue} must be a streamed loop");
            }
            else
            {
                Require(!sound.Loop && !sound.Stream, $"cues.{cue} must be a non-streamed one-shot");
            }

            CueByIndex[(int)cue] = sound;
        }

        foreach (var key in Cues.Keys)
        {
            if (!Enum.TryParse<AudioCue>(key, ignoreCase: true, out _))
            {
                throw Invalid($"cues has unknown cue '{key}'");
            }
        }

        AmbientByIndex = new SoundDefinition[Enum.GetValues<AudioEnvironment>().Length];
        foreach (var environment in Enum.GetValues<AudioEnvironment>())
        {
            if (!TryGet(Ambient, environment.ToString(), out var sound) || sound is null)
            {
                throw Invalid($"ambient must define {environment}");
            }

            ValidateSound(sound, $"ambient.{environment}", fileExists);
            Require(sound.Loop && sound.Stream, $"ambient.{environment} must be a streamed loop");
            Require(sound.Bus == AudioBus.Ambient, $"ambient.{environment} must use the ambient bus");
            AmbientByIndex[(int)environment] = sound;
        }

        foreach (var key in Ambient.Keys)
        {
            if (!Enum.TryParse<AudioEnvironment>(key, ignoreCase: true, out _))
            {
                throw Invalid($"ambient has unknown environment '{key}'");
            }
        }
    }

    private void ValidateEngines(Func<string, bool> fileExists)
    {
        // JSON deserialization replaces the dictionary, so rebuild it with ordinal keys.
        if (Engines.Comparer != StringComparer.Ordinal)
        {
            Engines = new Dictionary<string, SoundDefinition>(Engines, StringComparer.Ordinal);
        }

        foreach (var (id, sound) in Engines)
        {
            Require(!string.IsNullOrWhiteSpace(id), "engines must not have an empty id");
            Require(id != NoSound, $"engines must not define '{NoSound}', which means no engine sound");
            Require(sound is not null, $"engines.{id} must be an object");
            ValidateSound(sound!, $"engines.{id}", fileExists);
            Require(sound!.Loop && sound.Stream, $"engines.{id} must be a streamed loop");
            Require(sound.Bus == AudioBus.Effects, $"engines.{id} must use the effects bus");
        }
    }

    private void ValidateSoundId(string soundId, string owner)
    {
        if (soundId == NoSound)
        {
            return;
        }

        Require(Engines.ContainsKey(soundId),
            $"{owner} references unknown engine sound '{soundId}' (use an id from engines or '{NoSound}')");
    }

    private static void ValidateVehicle(VehicleMixDefinition vehicle)
    {
        if (vehicle is null)
        {
            throw Invalid("vehicle is required");
        }

        if (vehicle.FullVolumeDistanceTiles < 0 || !float.IsFinite(vehicle.FullVolumeDistanceTiles))
        {
            throw Invalid("vehicle.fullVolumeDistanceTiles must be zero or greater");
        }

        Require(IsPositive(vehicle.Rolloff), "vehicle.rolloff must be greater than zero");
        Require(IsPositive(vehicle.ZoomReference), "vehicle.zoomReference must be greater than zero");
        Require(vehicle.MinZoomGain is >= 0 and <= 1, "vehicle.minZoomGain must be between 0 and 1");
        Require(vehicle.BehindGain is >= 0 and <= 1, "vehicle.behindGain must be between 0 and 1");
        Require(vehicle.PanWidth is >= 0 and <= 1, "vehicle.panWidth must be between 0 and 1");
        Require(vehicle.PauseFadeSeconds is >= 0.05f and <= 5, "vehicle.pauseFadeSeconds must be between 0.05 and 5");

        var burst = vehicle.Burst ?? throw Invalid("vehicle.burst is required");
        Require(burst.Seconds is >= 0.2f and <= 30, "vehicle.burst.seconds must be between 0.2 and 30");
        Require(burst.FadeInSeconds is >= 0.01f and <= 10, "vehicle.burst.fadeInSeconds must be between 0.01 and 10");
        Require(burst.FadeOutSeconds is >= 0.01f and <= 10, "vehicle.burst.fadeOutSeconds must be between 0.01 and 10");
        Require(burst.FadeInSeconds + burst.FadeOutSeconds <= burst.Seconds, "vehicle.burst fades must fit in vehicle.burst.seconds");
        Require(burst.CooldownSeconds is >= 0 and <= 600, "vehicle.burst.cooldownSeconds must be between 0 and 600");
        Require(burst.ScanSeconds is >= 0.01f and <= 1, "vehicle.burst.scanSeconds must be between 0.01 and 1");
        Require(IsPositive(burst.MotionDistanceTiles), "vehicle.burst.motionDistanceTiles must be greater than zero");
        Require(burst.BrakeSpeedFraction is >= 0 and < 1, "vehicle.burst.brakeSpeedFraction must be at least 0 and below 1");
        Require(IsPositive(burst.ApproachDistanceTiles) && burst.ApproachDistanceTiles <= burst.MotionDistanceTiles,
            "vehicle.burst.approachDistanceTiles must be greater than zero and not above motionDistanceTiles");
        Require(IsPositive(burst.ApproachCameraDistance), "vehicle.burst.approachCameraDistance must be greater than zero");
    }

    private void ValidateMusic(MusicDefinition music, Func<string, bool> fileExists)
    {
        if (music is null || music.Tracks.Length == 0)
        {
            throw Invalid("music.tracks must contain at least one track");
        }

        Require(music.Stream, "music.stream must be true");
        Require(music.Gain is >= 0 and <= 2, "music.gain must be between 0 and 2");
        music.FullTracks = new string[music.Tracks.Length];
        for (var i = 0; i < music.Tracks.Length; i++)
        {
            var path = Resolve(music.Tracks[i], "music.tracks", fileExists);
            music.FullTracks[i] = path;
        }
    }

    private void ValidateSound(SoundDefinition sound, string field, Func<string, bool> fileExists)
    {
        Require(sound.Bus != AudioBus.Master, $"{field}.bus must not be master");
        Require(sound.Gain is >= 0 and <= 2, $"{field}.gain must be between 0 and 2");
        Require(sound.Priority is >= 0 and <= 100, $"{field}.priority must be between 0 and 100");
        if (sound.Files is null || sound.Files.Length == 0)
        {
            sound.FullPath = Resolve(sound.File, field, fileExists);
            sound.FullPaths = [sound.FullPath];
            return;
        }

        Require(string.IsNullOrEmpty(sound.File), $"{field} must set either file or files, not both");
        Require(!sound.Files.Any(f => f is null), $"{field}.files must not contain null");
        Require(sound.Files.Distinct(StringComparer.Ordinal).Count() == sound.Files.Length, $"{field}.files must not repeat a file");
        sound.FullPaths = new string[sound.Files.Length];
        for (var i = 0; i < sound.Files.Length; i++)
        {
            sound.FullPaths[i] = Resolve(sound.Files[i], $"{field}.files[{i.ToString(CultureInfo.InvariantCulture)}]", fileExists);
        }

        sound.FullPath = sound.FullPaths[0];
    }

    private string Resolve(string file, string field, Func<string, bool> fileExists)
    {
        var name = field.EndsWith(']') ? field : $"{field}.file";
        if (string.IsNullOrWhiteSpace(file))
        {
            throw Invalid($"{name} must not be empty");
        }

        if (Path.IsPathRooted(file) || file.Split('/').Any(part => part == ".."))
        {
            throw Invalid($"{name} must be a relative path without '..'");
        }

        var full = Path.Combine(AudioRoot, file.Replace('/', Path.DirectorySeparatorChar));
        if (!fileExists(full))
        {
            throw Invalid($"{name} '{file}' does not exist under 'audio/'");
        }

        return full;
    }

    private static bool IsPositive(float value) => float.IsFinite(value) && value > 0;

    private static bool TryGet(Dictionary<string, SoundDefinition> sounds, string name, out SoundDefinition? sound)
    {
        foreach (var pair in sounds)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                sound = pair.Value;
                return true;
            }
        }

        sound = null;
        return false;
    }

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw Invalid(problem);
        }
    }

    private static InvalidDataException Invalid(string problem) =>
        DataFiles.Invalid("audio.json", problem);
}
