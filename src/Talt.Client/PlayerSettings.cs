using System.Text.Json;
using System.Text.Json.Serialization;

namespace Talt.Client;

/// <summary>How visible scenery is drawn: as usual, see-through (dithered so the ground shows) or not at all.</summary>
public enum SceneryMode
{
    Normal,
    Transparent,
    Hidden,
}

/// <summary>When the engines of road vehicles and trains are heard.</summary>
public enum VehicleSoundMode
{
    /// <summary>Every engine near the camera, all the time.</summary>
    Continuous,

    /// <summary>A short sound when a vehicle starts moving or brakes to a stop.</summary>
    StartStop,

    /// <summary>As <see cref="StartStop"/>, and also when the camera comes close or the player opens the vehicle's window.</summary>
    StartStopAndApproach,
}

/// <summary>
/// Player preferences persisted between sessions (data-model.md PlayerSettings, FR-026). Not
/// simulation state and not part of recorded sessions. Each property is read on its own, so one
/// invalid value falls back to its default without losing the others; the file is saved after every
/// change (settings apply immediately) by writing a temporary file and moving it over the old one.
/// </summary>
internal sealed class PlayerSettings
{
    public const int CurrentVersion = 8;

    /// <summary>Autosave intervals the settings offer, in real minutes of unpaused play (0 = off; feature 014).</summary>
    public static readonly int[] AutosaveChoices = [0, 5, 10, 15, 30];
    public const int MinimumWindowWidth = 800;
    public const int MinimumWindowHeight = 600;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Format version of the file (1 = feature 001; 3 = feature 019 audio; 4 = feature 018 graphics; 5 = feature 014 autosave; 6 = news filters; 7 = visual options; 8 = vehicle sounds).</summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>Code of a language in languages.json; null until chosen (the system language is used).</summary>
    public string? Language { get; set; }

    /// <summary>ISO currency code; null until chosen (the language default is used).</summary>
    public string? Currency { get; set; }

    /// <summary>Interface scale 0.75–2 in steps of 0.25; null until chosen (a suggestion is used).</summary>
    public float? UiScale { get; set; }

    /// <summary>Visible news categories (model releases, industries, first arrival and delivery records).</summary>
    public int NewsCategories { get; set; } = 15;

    public bool Fullscreen { get; set; }

    public int WindowWidth { get; set; } = 1600;

    public int WindowHeight { get; set; } = 900;

    public bool VSync { get; set; } = true;

    /// <summary>Unlocks the separate fast-forward control (false by default, feature 001).</summary>
    public bool FastForwardUnlocked { get; set; }

    /// <summary>Master volume 0–1 (feature 019); mute does not change it.</summary>
    public float MasterVolume { get; set; } = 0.8f;

    /// <summary>Music bus volume 0–1.</summary>
    public float MusicVolume { get; set; } = 0.5f;

    /// <summary>Effects bus volume 0–1 (interface, construction and vehicles).</summary>
    public float EffectsVolume { get; set; } = 0.8f;

    /// <summary>Ambient bus volume 0–1.</summary>
    public float AmbientVolume { get; set; } = 0.65f;

    /// <summary>Mutes all output while preserving the four volumes.</summary>
    public bool Muted { get; set; }

    /// <summary>When vehicle engines are heard.</summary>
    public VehicleSoundMode VehicleSounds { get; set; } = VehicleSoundMode.StartStopAndApproach;

    /// <summary>Graphics preset and effects (feature 018, contracts/graphics-settings.md).</summary>
    public GraphicsSettings Graphics { get; set; } = GraphicsSettings.For(GraphicsPreset.Medium);

    /// <summary>Autosave interval in real minutes of unpaused play, one of <see cref="AutosaveChoices"/> (0 = off; feature 014).</summary>
    public int AutosaveMinutes { get; set; } = 10;

    /// <summary>Autosaves kept (1–10); the oldest is replaced (feature 014).</summary>
    public int AutosaveKeep { get; set; } = 3;

    /// <summary>
    /// How trees are drawn (review of the play test): normal, see-through (dithered, so the ground
    /// shows) or hidden. Saved with the settings like the rest of the visual options.
    /// </summary>
    public SceneryMode Trees { get; set; } = SceneryMode.Normal;

    /// <summary>How town buildings and industries are drawn.</summary>
    public SceneryMode Buildings { get; set; } = SceneryMode.Normal;

    /// <summary>How bushes and rocks are drawn.</summary>
    public SceneryMode Decor { get; set; } = SceneryMode.Normal;

    /// <summary>Key binding overrides: action id → key names per slot ("" = empty slot).</summary>
    public Dictionary<string, string[]> KeyBindings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Problems found while loading (shown once to the player).</summary>
    [JsonIgnore]
    public List<string> LoadProblems { get; } = [];

    /// <summary>Default location: the user's application data folder.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TALT", "settings.json");

    /// <summary>Whether a scale is one of the allowed steps.</summary>
    public static bool IsValidScale(float scale) => Ui.UiContext.Scales.Contains(scale);

    /// <summary>Loads settings; a missing file gives the defaults, invalid values are skipped one by one.</summary>
    public static PlayerSettings Load(string path)
    {
        var settings = new PlayerSettings();
        string text;
        try
        {
            if (!File.Exists(path))
            {
                return settings;
            }

            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            settings.LoadProblems.Add($"could not read {path}: {exception.Message}");
            return settings;
        }

        settings.ReadFrom(text);
        foreach (var problem in settings.LoadProblems)
        {
            Console.Error.WriteLine($"Settings: {problem}. Using the default for it.");
        }

        return settings;
    }

    /// <summary>Reads values from JSON text (testable without files).</summary>
    internal void ReadFrom(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException exception)
        {
            LoadProblems.Add($"the file is not valid JSON ({exception.Message})");
            return;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                LoadProblems.Add("the file does not contain an object");
                return;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!TryRead(property))
                {
                    LoadProblems.Add($"ignored invalid value for '{property.Name}'");
                }
            }
        }

        Version = CurrentVersion; // Older files are upgraded on the next save.
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private bool TryRead(JsonProperty property)
    {
        var value = property.Value;
        switch (property.Name.ToLowerInvariant())
        {
            case "version":
                return value.TryGetInt32(out _);
            case "language":
                if (value.ValueKind == JsonValueKind.Null)
                {
                    return true;
                }

                if (value.ValueKind == JsonValueKind.String && Localization.Strings.SupportedLanguages.Contains(value.GetString()))
                {
                    Language = value.GetString();
                    return true;
                }

                return false;
            case "currency":
                if (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: 3 } code)
                {
                    Currency = code; // Checked against the currency list when used.
                    return true;
                }

                return value.ValueKind == JsonValueKind.Null;
            case "uiscale":
                if (value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var scale) && IsValidScale(scale))
                {
                    UiScale = scale;
                    return true;
                }

                return value.ValueKind == JsonValueKind.Null;
            case "fullscreen":
                return TryBool(value, b => Fullscreen = b);
            case "vsync":
                return TryBool(value, b => VSync = b);
            case "fastforwardunlocked":
                return TryBool(value, b => FastForwardUnlocked = b);
            case "mastervolume":
                return TryVolume(value, v => MasterVolume = v);
            case "musicvolume":
                return TryVolume(value, v => MusicVolume = v);
            case "effectsvolume":
                return TryVolume(value, v => EffectsVolume = v);
            case "ambientvolume":
                return TryVolume(value, v => AmbientVolume = v);
            case "muted":
                return TryBool(value, b => Muted = b);
            case "vehiclesounds":
                return TryEnum<VehicleSoundMode>(value, m => VehicleSounds = m);
            case "windowwidth":
                if (value.TryGetInt32(out var width) && width >= MinimumWindowWidth)
                {
                    WindowWidth = width;
                    return true;
                }

                return false;
            case "windowheight":
                if (value.TryGetInt32(out var height) && height >= MinimumWindowHeight)
                {
                    WindowHeight = height;
                    return true;
                }

                return false;
            case "keybindings":
                return TryReadBindings(value);
            case "graphics":
                Graphics = GraphicsSettings.Read(value, LoadProblems);
                return true;
            case "newscategories":
                if (value.TryGetInt32(out var mask) && mask is >= 0 and <= 15)
                {
                    NewsCategories = mask;
                    return true;
                }

                return false;
            case "autosaveminutes":
                if (value.TryGetInt32(out var minutes) && AutosaveChoices.Contains(minutes))
                {
                    AutosaveMinutes = minutes;
                    return true;
                }

                return false;
            case "autosavekeep":
                if (value.TryGetInt32(out var keep) && keep is >= 1 and <= 10)
                {
                    AutosaveKeep = keep;
                    return true;
                }

                return false;
            case "trees":
                return TryEnum<SceneryMode>(value, m => Trees = m);
            case "buildings":
                return TryEnum<SceneryMode>(value, m => Buildings = m);
            case "decor":
                return TryEnum<SceneryMode>(value, m => Decor = m);
            default:
                return false; // Unknown property: reported and dropped on the next save.
        }
    }

    private bool TryReadBindings(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var action in value.EnumerateObject())
        {
            if (action.Value.ValueKind != JsonValueKind.Array)
            {
                LoadProblems.Add($"ignored binding '{action.Name}'");
                continue;
            }

            KeyBindings[action.Name] = action.Value.EnumerateArray()
                .Select(k => k.ValueKind == JsonValueKind.String ? k.GetString() ?? string.Empty : string.Empty)
                .ToArray();
        }

        return true;
    }

    private static bool TryBool(JsonElement value, Action<bool> set)
    {
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            set(value.GetBoolean());
            return true;
        }

        return false;
    }

    private static bool TryEnum<T>(JsonElement value, Action<T> set)
        where T : struct, Enum
    {
        if (value.ValueKind == JsonValueKind.String && Enum.TryParse<T>(value.GetString(), ignoreCase: true, out var mode)
            && Enum.IsDefined(mode) && !int.TryParse(value.GetString(), out _))
        {
            set(mode);
            return true;
        }

        return false;
    }

    private static bool TryVolume(JsonElement value, Action<float> set)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var volume) && float.IsFinite(volume) && volume is >= 0 and <= 1)
        {
            set(volume);
            return true;
        }

        return false;
    }
}
