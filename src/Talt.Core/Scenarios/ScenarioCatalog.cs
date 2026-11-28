using System.Text.Json;
using System.Text.Json.Serialization;
using Talt.Core.Content;
using Talt.Core.Finance;
using Talt.Core.Maps;
using Talt.Core.Towns;

namespace Talt.Core.Scenarios;

/// <summary>Monthly objectives supported by all modes that deliver cargo through stations.</summary>
public enum GoalKind { Cargo, TownArrivals }

/// <summary>A fixed starting world, difficulty, and objective. The deadline includes December.</summary>
public sealed record ScenarioDefinition(string Id, string NameKey, string GoalKey, GoalKind Kind, string CargoId, int Target,
    int StartYear, int DeadlineYear, MapSettings Map, TownSize TownSize, DifficultySettings Difficulty, bool Inflation)
{
    /// <summary>Creates the scenario's fixed Career start.</summary>
    public ScenarioSettings CreateSettings() => new(Seed: checked((int)Map.Seed), StartYear: StartYear,
        MapSizeTiles: Math.Min(Map.Width, Map.Depth), VehicleCount: 0, Map: Map,
        Towns: new TownSettings(Size: TownSize), Finance: Difficulty == DifficultySettings.Default && !Inflation ? null
            : new FinanceSettings(Inflation: Inflation, Difficulty: Difficulty == DifficultySettings.Default ? null : Difficulty), ScenarioId: Id);

    internal void CheckSettings(ScenarioSettings settings)
    {
        var expected = CreateSettings();
        if (settings.Map != Map || settings.Seed != expected.Seed || settings.StartYear != StartYear
            || settings.MapSizeTiles != expected.MapSizeTiles || settings.EffectiveTowns != expected.EffectiveTowns
            || settings.EffectiveFinance != expected.EffectiveFinance || settings.EffectiveStations != expected.EffectiveStations
            || settings.VehicleCount != expected.VehicleCount || settings.EffectiveLineCount != expected.EffectiveLineCount
            || settings.RoadSpacing != expected.RoadSpacing || settings.RoadRemovalChancePerMille != expected.RoadRemovalChancePerMille)
        {
            throw new ArgumentException($"Scenario '{Id}' requires its fixed map and difficulty settings.");
        }
    }
}

/// <summary>The annual profit and service targets and their maximum score contributions.</summary>
public sealed record RatingRules(int ProfitTarget, int ProfitPoints, int ServiceTarget, int ServicePoints);

/// <summary>Validated original scenarios loaded from the embedded versioned catalog.</summary>
public sealed class ScenarioCatalog
{
    private sealed record Document(int Version, RatingRules Rating, ScenarioDefinition[] Scenarios);
    private static readonly Lazy<ScenarioCatalog> Shipped = new(() =>
    {
        using var stream = typeof(ScenarioCatalog).Assembly.GetManifestResourceStream("Talt.Core.Scenarios.Data.scenarios.json")
            ?? throw new InvalidDataException("Missing scenarios.json.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd(), GameContent.Default);
    });

    private ScenarioCatalog(Document document)
    {
        Scenarios = Array.AsReadOnly(document.Scenarios);
        Rating = document.Rating;
    }

    /// <summary>The shipped catalog, validated once on first use.</summary>
    public static ScenarioCatalog Default => Shipped.Value;

    public IReadOnlyList<ScenarioDefinition> Scenarios { get; }

    public RatingRules Rating { get; }

    /// <summary>Saved with effective outcomes so a changed catalog can be reported on load.</summary>
    internal ulong Fingerprint { get; private init; }

    /// <summary>Resolves a stable scenario identifier from a save or recording.</summary>
    public ScenarioDefinition Find(string id)
    {
        foreach (var scenario in Scenarios)
        {
            if (scenario.Id == id)
            {
                return scenario;
            }
        }

        throw new ArgumentException($"Unknown scenario id '{id}'.", nameof(id));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    internal static ScenarioCatalog FromJson(string json, GameContent content)
    {
        try
        {
            var document = JsonSerializer.Deserialize<Document>(json, JsonOptions);
            if (document is not { Version: 1, Scenarios.Length: > 0, Rating: { ProfitTarget: > 0, ServiceTarget: > 0,
                ProfitPoints: > 0 and <= 10_000, ServicePoints: > 0 and <= 10_000 } })
            {
                throw new InvalidDataException("scenarios.json: expected version 1, positive rating scales and at least one scenario.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in document.Scenarios)
            {
                if (s is null || string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id) || string.IsNullOrWhiteSpace(s.NameKey)
                    || string.IsNullOrWhiteSpace(s.GoalKey) || s.Target <= 0 || content.CargoIndex(s.CargoId) < 0
                    || (s.Kind == GoalKind.TownArrivals && content.Cargo(content.CargoIndex(s.CargoId)).Category != CargoCategory.Passenger)
                    || s.StartYear is < ScenarioSettings.MinStartYear or > ScenarioSettings.MaxStartYear
                    || s.DeadlineYear < s.StartYear || s.DeadlineYear >= 9999 || s.Map.Seed is < int.MinValue or > int.MaxValue)
                {
                    throw new InvalidDataException($"scenarios.json: invalid id, localization, objective or calendar for '{s?.Id}'.");
                }

                s.Map.Validate();
                s.Difficulty.Validate();
            }

            return new ScenarioCatalog(document)
            {
                Fingerprint = System.IO.Hashing.XxHash3.HashToUInt64(JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions)),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException)
        {
            throw new InvalidDataException($"scenarios.json: {ex.Message}", ex);
        }
    }
}
