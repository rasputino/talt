using System.Text.Json;
using System.Text.Json.Serialization;
using Talt.Core.Content;
using Talt.Core.Determinism;

namespace Talt.Core.Intermodal;

/// <summary>Infrastructure built by the water and air construction tools.</summary>
public enum TerminalKind : byte { Canal, Lock, Dock, SmallAirport, LargeAirport }

/// <summary>Price and footprint of one facility type.</summary>
public sealed record FacilityType(TerminalKind Kind, int Width, int Depth, int Price, int RemoveCost, int Runways, int Gates);

/// <summary>Catalog entry for a vessel or aircraft. Dates are inclusive.</summary>
public sealed record IntermodalModel(string Id, string NameKey, bool IsAircraft, bool RequiresLongRunway,
    string[] CargoIds, int Capacity, int SpeedKmh, int Price, int AnnualCost, int LifeYears, int Introduced, int Retired)
{
    public bool Available(int year) => year >= Introduced && year <= Retired;
}

/// <summary>Embedded and validated water and air transport balancing.</summary>
public sealed class IntermodalRules
{
    private sealed record Data(int LockTicks, int LandingTicks, int TakeoffTicks, int TaxiTicks,
        int ServiceTicks, int CruiseHeight, FacilityType[] Facilities, IntermodalModel[] Models);

    private readonly Data _data;
    private readonly Dictionary<TerminalKind, FacilityType> _facilities;
    private static readonly Lazy<IntermodalRules> DefaultRules = new(Load);
    public static IntermodalRules Default => DefaultRules.Value;
    public int LockTicks => _data.LockTicks;
    public int LandingTicks => _data.LandingTicks;
    public int TakeoffTicks => _data.TakeoffTicks;
    public int TaxiTicks => _data.TaxiTicks;
    public int ServiceTicks => _data.ServiceTicks;
    public int CruiseHeight => _data.CruiseHeight;
    public IReadOnlyList<IntermodalModel> Models => _data.Models;
    public ulong Fingerprint { get; }

    private IntermodalRules(Data data)
    {
        _data = data;
        if (new[] { LockTicks, LandingTicks, TakeoffTicks, TaxiTicks, ServiceTicks, CruiseHeight }.Any(n => n is < 1 or > 4096))
            throw new InvalidDataException("intermodal.json: maneuver durations and cruise height must be in 1..4096.");
        if (data.Facilities is null || data.Models is null)
            throw new InvalidDataException("intermodal.json: facilities and models are required.");
        _facilities = [];
        foreach (var facility in data.Facilities)
        {
            if (facility is null)
                throw new InvalidDataException("intermodal.json: null facility.");
            if (facility.Width is < 1 or > 64 || facility.Depth is < 1 or > 64 || facility.Price <= 0 ||
                facility.RemoveCost < 0 || facility.Runways is < 0 or > 2 || facility.Gates is < 0 or > 4 ||
                (facility.Kind is TerminalKind.SmallAirport or TerminalKind.LargeAirport) != (facility.Runways > 0 && facility.Gates > 0) || !Enum.IsDefined(facility.Kind) || !_facilities.TryAdd(facility.Kind, facility))
                throw new InvalidDataException($"intermodal.json: invalid facility {facility.Kind}.");
        }

        if (_facilities.Count != Enum.GetValues<TerminalKind>().Length)
            throw new InvalidDataException("intermodal.json: missing facility.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (data.Models.Length == 0)
            throw new InvalidDataException("intermodal.json: at least one vehicle model is required.");
        foreach (var model in data.Models)
        {
            if (model is null)
                throw new InvalidDataException("intermodal.json: null model.");
            if (string.IsNullOrWhiteSpace(model.Id) || !ids.Add(model.Id) || string.IsNullOrWhiteSpace(model.NameKey) ||
                model.Capacity <= 0 || model.SpeedKmh <= 0 || model.Price <= 0 || model.AnnualCost < 0 || model.LifeYears <= 0 ||
                model.Introduced > model.Retired || (!model.IsAircraft && model.RequiresLongRunway) ||
                model.CargoIds is not { Length: > 0 } || model.CargoIds.Any(id => !Compatible(model, id)))
                throw new InvalidDataException($"intermodal.json: invalid vehicle {model.Id}.");
        }

        var hash = new StateHasher();
        hash.Append(JsonSerializer.Serialize(data));
        Fingerprint = hash.GetFingerprint();
    }

    public FacilityType Facility(TerminalKind kind) => _facilities[kind];

    public int FindModel(string id)
    {
        for (var i = 0; i < _data.Models.Length; i++)
        {
            if (_data.Models[i].Id == id)
                return i;
        }

        return -1;
    }

    private static bool Compatible(IntermodalModel model, string id)
    {
        var content = GameContent.Default;
        if (string.IsNullOrWhiteSpace(id)) return false;
        var index = content.CargoIndex(id);
        return index >= 0 && (content.Cargo(index).VehicleKinds & (model.IsAircraft ? VehicleKind.Air : VehicleKind.Ship)) != 0;
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<TerminalKind>() },
    };

    private static IntermodalRules Load()
    {
        using var stream = typeof(IntermodalRules).Assembly.GetManifestResourceStream("Talt.Core.Intermodal.Data.intermodal.json")
            ?? throw new InvalidDataException("Missing intermodal.json");
        return FromStream(stream);
    }

    internal static IntermodalRules FromStream(Stream stream) =>
        new(JsonSerializer.Deserialize<Data>(stream, SerializerOptions) ?? throw new InvalidDataException("Empty intermodal.json"));
}
