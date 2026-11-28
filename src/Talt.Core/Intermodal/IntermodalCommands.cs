using System.Text.Json;
using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Simulation;

namespace Talt.Core.Intermodal;

internal static class IntermodalCommand
{
    internal static CommandResult Result(string? reason) => reason is null
        ? CommandResult.Success : CommandResult.Rejected(reason, ConstructionReasons.Describe(reason));
}

/// <summary>Buys an available catalog model at a compatible terminal.</summary>
public sealed record BuyIntermodalVehicleCommand(int CompanyId, int StationId, string Model, string Cargo = "") : ISimulationCommand
{
    public const string Type = "buyIntermodalVehicle";
    public string TypeName => Type;

    public CommandResult Validate(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var system = simulation.Intermodal;
        return IntermodalCommand.Result(system is null ? ConstructionReasons.NoMap :
            system.CheckPurchase(CompanyId, StationId, Model, Cargo, out _, out _, out _));
    }

    public void Apply(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var system = simulation.Intermodal!;
        system.CheckPurchase(CompanyId, StationId, Model, Cargo, out var model, out var cargo, out var price);
        system.Buy(CompanyId, StationId, model, cargo, price);
    }

    public void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("stationId", StationId);
        writer.WriteString("model", Model);
        writer.WriteString("cargo", Cargo);
    }

    internal static BuyIntermodalVehicleCommand Read(JsonElement e) => new(e.GetProperty("companyId").GetInt32(),
        e.GetProperty("stationId").GetInt32(), e.GetProperty("model").GetString() ?? "", e.GetProperty("cargo").GetString() ?? "");
}

/// <summary>Assigns a shared line to a vehicle in port or at an airport. A line ID of −1 parks it.</summary>
public sealed record AssignIntermodalLineCommand(int CompanyId, int VehicleId, int LineId) : ISimulationCommand
{
    public const string Type = "assignIntermodalLine";
    public string TypeName => Type;

    public CommandResult Validate(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        return IntermodalCommand.Result(simulation.Intermodal is { } system ?
            system.CheckOrders(CompanyId, VehicleId, LineId, false) : ConstructionReasons.NoMap);
    }

    public void Apply(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        simulation.Intermodal!.Assign(VehicleId, LineId);
    }

    public void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("vehicleId", VehicleId);
        writer.WriteNumber("lineId", LineId);
    }

    internal static AssignIntermodalLineCommand Read(JsonElement e) => new(e.GetProperty("companyId").GetInt32(),
        e.GetProperty("vehicleId").GetInt32(), e.GetProperty("lineId").GetInt32());
}

/// <summary>Sells an empty vehicle at a terminal.</summary>
public sealed record SellIntermodalVehicleCommand(int CompanyId, int VehicleId) : ISimulationCommand
{
    public const string Type = "sellIntermodalVehicle";
    public string TypeName => Type;

    public CommandResult Validate(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        return IntermodalCommand.Result(simulation.Intermodal is { } system ?
            system.CheckOrders(CompanyId, VehicleId, -1, true) : ConstructionReasons.NoMap);
    }

    public void Apply(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        simulation.Intermodal!.Sell(VehicleId);
    }

    public void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("vehicleId", VehicleId);
    }

    internal static SellIntermodalVehicleCommand Read(JsonElement e) => new(e.GetProperty("companyId").GetInt32(),
        e.GetProperty("vehicleId").GetInt32());
}
