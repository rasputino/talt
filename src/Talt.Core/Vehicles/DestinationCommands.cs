using System.Text.Json;
using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Intermodal;
using Talt.Core.Rails;
using Talt.Core.Simulation;

namespace Talt.Core.Vehicles;

/// <summary>Which fleet a <see cref="VehicleRef"/> points into (contracts/commands.md VehicleRef).</summary>
public enum FleetKind : byte
{
    Road = 0,
    Train = 1,
    Intermodal = 2,
}

/// <summary>A vehicle of any fleet: each fleet has its own id space (feature 023, research R4).</summary>
public readonly record struct VehicleRef(FleetKind Kind, int Id)
{
    internal void Write(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("kind", (int)Kind);
        writer.WriteNumber("id", Id);
        writer.WriteEndObject();
    }

    internal static VehicleRef Read(JsonElement e) => new((FleetKind)e.GetProperty("kind").GetInt32(), e.GetProperty("id").GetInt32());
}

/// <summary>What <see cref="EditDestinationsCommand"/> does.</summary>
public enum DestinationEdit : byte
{
    /// <summary>Insert <c>StationId</c> with <c>Rule</c> at <c>Index</c> (the count appends).</summary>
    Add = 0,

    /// <summary>Remove the row at <c>Index</c>.</summary>
    Remove = 1,

    /// <summary>Move the row at <c>Index</c> to <c>To</c>.</summary>
    Move = 2,

    /// <summary>Set the rule of the row at <c>Index</c>.</summary>
    Rule = 3,

    /// <summary>Remove every row.</summary>
    Clear = 4,
}

/// <summary>
/// Destination lists of any vehicle: lookup, servable stations and replacement (feature 023). Pure reads apart from
/// <see cref="Replace"/>, which commands call in their apply step.
/// </summary>
public static class VehicleDestinations
{
    /// <summary>Why the company cannot edit the vehicle's list, or null.</summary>
    public static string? Check(GameSimulation simulation, int companyId, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (simulation.RoadVehicles is null || simulation.Construction?.FindCompany(companyId) is null)
        {
            return ConstructionReasons.NoMap;
        }

        var owner = OwnerOf(simulation, vehicle);
        return owner is null ? ConstructionReasons.NoVehicle : owner != companyId ? ConstructionReasons.OwnedByOther : null;
    }

    /// <summary>The owner of an existing vehicle, null when it does not exist.</summary>
    public static int? OwnerOf(GameSimulation simulation, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        switch (vehicle.Kind)
        {
            case FleetKind.Road:
                var road = simulation.RoadVehicles;
                var slot = road?.SlotOf(vehicle.Id) ?? -1;
                return slot < 0 ? null : road!.OwnerAt(slot);
            case FleetKind.Train:
                return simulation.Trains?.Find(vehicle.Id)?.Owner;
            case FleetKind.Intermodal:
                return simulation.Intermodal?.Find(vehicle.Id)?.Owner;
            default:
                return null;
        }
    }

    /// <summary>The vehicle's list id (−1 empty or missing vehicle).</summary>
    public static int ListIdOf(GameSimulation simulation, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        return vehicle.Kind switch
        {
            FleetKind.Road when simulation.RoadVehicles is { } road && road.SlotOf(vehicle.Id) is var slot and >= 0 => road.ListAt(slot),
            FleetKind.Train => simulation.Trains?.Find(vehicle.Id)?.ListId ?? -1,
            FleetKind.Intermodal => simulation.Intermodal?.Find(vehicle.Id)?.ListId ?? -1,
            _ => -1,
        };
    }

    /// <summary>The row the vehicle heads to or stands at (−1 none).</summary>
    public static int StopIndexOf(GameSimulation simulation, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        return vehicle.Kind switch
        {
            FleetKind.Road when simulation.RoadVehicles is { } road && road.SlotOf(vehicle.Id) is var slot and >= 0 => road.StopIndexAt(slot),
            FleetKind.Train => simulation.Trains?.Find(vehicle.Id)?.StopIndex ?? -1,
            FleetKind.Intermodal => simulation.Intermodal?.Find(vehicle.Id)?.StopIndex ?? -1,
            _ => -1,
        };
    }

    /// <summary>
    /// Ticks the vehicle still waits at its first destination to keep its route's spacing (spec FR-017a/b), 0 when it
    /// is not held. For display: the systems apply spacing themselves when the vehicle is ready to leave.
    /// </summary>
    public static long SpacingWaitOf(GameSimulation simulation, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (simulation.RoadVehicles is not { } road)
        {
            return 0;
        }

        var lists = road.Lists;
        var tick = simulation.CurrentTick;
        switch (vehicle.Kind)
        {
            case FleetKind.Road:
                var slot = road.SlotOf(vehicle.Id);
                return slot < 0 ? 0 : road.SpacingWaitAt(slot);
            case FleetKind.Train:
                return simulation.Trains?.Find(vehicle.Id) is { Mode: Rails.TrainMode.Loading, StopIndex: 0 } train
                    && lists.StopCount(train.ListId) > 0 && lists.StopAt(train.ListId, 0).StationId == train.TargetId
                    ? lists.SpacingWait(train.ListId, tick) : 0;
            default:
                return simulation.Intermodal?.Find(vehicle.Id) is { Phase: Intermodal.IntermodalPhase.Servicing, StopIndex: 0 } v
                    ? lists.SpacingWait(v.ListId, tick) : 0;
        }
    }

    /// <summary>The vehicle's destinations (empty for none).</summary>
    public static ReadOnlySpan<Destination> RowsOf(GameSimulation simulation, VehicleRef vehicle)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        return simulation.RoadVehicles is { } road ? road.Lists.RowsOf(ListIdOf(simulation, vehicle)) : [];
    }

    /// <summary>
    /// Why <paramref name="stationId"/> cannot be a destination of the vehicle, or null: it must be a station of the
    /// vehicle's company that the vehicle can serve (a stop of its kind, platforms, a matching dock or airport).
    /// </summary>
    public static string? StationProblem(GameSimulation simulation, VehicleRef vehicle, int stationId)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var stations = simulation.Stations;
        var stationSlot = stations?.SlotOf(stationId) ?? -1;
        if (stationSlot < 0)
        {
            return ConstructionReasons.NoStation;
        }

        var owner = OwnerOf(simulation, vehicle);
        if (owner is null)
        {
            return ConstructionReasons.NoVehicle;
        }

        if (stations!.OwnerAt(stationSlot) != owner)
        {
            return ConstructionReasons.OwnedByOther;
        }

        switch (vehicle.Kind)
        {
            case FleetKind.Road:
                var road = simulation.RoadVehicles!;
                var kind = road.ModelAt(road.SlotOf(vehicle.Id)).Kind;
                foreach (var tile in stations.TilesAt(stationSlot))
                {
                    if (stations.TryGetPieceAt(tile, out _, out var type, out _) && type != Stations.StationRegistry.WarehousePiece
                        && stations.Rules.Pieces[type].Kind == kind)
                    {
                        return null;
                    }
                }

                return ConstructionReasons.StopIncompatible;
            case FleetKind.Train:
                return simulation.Trains!.HasPlatforms(stationId) ? null : ConstructionReasons.StopIncompatible;
            default:
                var fleet = simulation.Intermodal!;
                return fleet.DestinationProblem(fleet.Find(vehicle.Id)!, stationId);
        }
    }

    /// <summary>
    /// Writes into <paramref name="into"/> the rows of <paramref name="source"/> the vehicle can serve, in order and
    /// with their rules, normalized (spec FR-010); returns the count. The client uses it to show what a copy leaves out.
    /// </summary>
    public static int Filter(GameSimulation simulation, VehicleRef vehicle, ReadOnlySpan<Destination> source, Span<Destination> into)
    {
        var count = 0;
        foreach (var row in source)
        {
            if (count < into.Length && StationProblem(simulation, vehicle, row.StationId) is null)
            {
                into[count++] = row;
            }
        }

        return DestinationSequence.Normalize(into, count);
    }

    /// <summary>Gives the vehicle the list with these normalized rows (empty clears it) and retargets it.</summary>
    internal static void Replace(GameSimulation simulation, VehicleRef vehicle, ReadOnlySpan<Destination> rows)
    {
        switch (vehicle.Kind)
        {
            case FleetKind.Road:
                var road = simulation.RoadVehicles!;
                road.ReplaceList(road.SlotOf(vehicle.Id), rows);
                break;
            case FleetKind.Train:
                var trains = simulation.Trains!;
                trains.ReplaceList(trains.Find(vehicle.Id)!, rows);
                break;
            default:
                var fleet = simulation.Intermodal!;
                fleet.ReplaceList(fleet.Find(vehicle.Id)!, rows);
                break;
        }
    }
}

/// <summary>Edits one vehicle's destination list (contracts/commands.md <c>editDestinations</c>, spec FR-002–FR-007).</summary>
public sealed record EditDestinationsCommand(int CompanyId, VehicleRef Vehicle, DestinationEdit Op, int Index = 0, int StationId = -1, int To = 0,
    StopRule Rule = StopRule.LoadIfAvailable) : ISimulationCommand
{
    public const string Type = "editDestinations";

    public string TypeName => Type;

    public CommandResult Validate(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var reason = VehicleDestinations.Check(simulation, CompanyId, Vehicle);
        if (reason is null)
        {
            var rows = VehicleDestinations.RowsOf(simulation, Vehicle);
            var count = rows.Length;
            reason = Op switch
            {
                DestinationEdit.Add => Index < 0 || Index > count ? ConstructionReasons.InvalidIndex
                    : count >= DestinationListRegistry.MaxDestinations ? ConstructionReasons.TooManyStops
                    : (byte)Rule > (byte)StopRule.NoLoading ? ConstructionReasons.InvalidValue
                    : VehicleDestinations.StationProblem(simulation, Vehicle, StationId)
                        ?? (DestinationSequence.InsertWouldDuplicate(rows, Index, StationId) ? ConstructionReasons.AdjacentDuplicate : null),
                DestinationEdit.Remove => Index < 0 || Index >= count ? ConstructionReasons.InvalidIndex : null,
                DestinationEdit.Move => Index < 0 || Index >= count || To < 0 || To >= count ? ConstructionReasons.InvalidIndex : null,
                DestinationEdit.Rule => Index < 0 || Index >= count ? ConstructionReasons.InvalidIndex
                    : (byte)Rule > (byte)StopRule.NoLoading ? ConstructionReasons.InvalidValue : null,
                DestinationEdit.Clear => null,
                _ => ConstructionReasons.InvalidValue,
            };
        }

        return reason is null ? CommandResult.Success : VehicleCommand.Rejected(reason);
    }

    /// <summary>
    /// The commands that append <paramref name="stations"/> (default rule) to an empty list, in order, leaving out
    /// repeats the list would merge anyway (a station next to itself, or a last station equal to the first).
    /// </summary>
    public static IEnumerable<EditDestinationsCommand> Append(int companyId, VehicleRef vehicle, IReadOnlyList<int> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);
        var rows = new Destination[stations.Count];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new Destination(stations[i], StopRule.LoadIfAvailable);
        }

        var count = DestinationSequence.Normalize(rows, rows.Length);
        for (var i = 0; i < count; i++)
        {
            yield return new EditDestinationsCommand(companyId, vehicle, DestinationEdit.Add, i, rows[i].StationId);
        }
    }

    public void Apply(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        Span<Destination> rows = stackalloc Destination[DestinationListRegistry.MaxDestinations];
        var current = VehicleDestinations.RowsOf(simulation, Vehicle);
        current.CopyTo(rows);
        var count = current.Length;
        switch (Op)
        {
            case DestinationEdit.Add:
                rows[Index..count].CopyTo(rows[(Index + 1)..]);
                rows[Index] = new Destination(StationId, Rule);
                count++;
                break;
            case DestinationEdit.Remove:
                rows[(Index + 1)..count].CopyTo(rows[Index..]);
                count--;
                break;
            case DestinationEdit.Move:
                var moved = rows[Index];
                rows[(Index + 1)..count].CopyTo(rows[Index..]);
                rows[To..(count - 1)].CopyTo(rows[(To + 1)..]);
                rows[To] = moved;
                break;
            case DestinationEdit.Rule:
                rows[Index] = rows[Index] with { Rule = Rule };
                break;
            case DestinationEdit.Clear:
                count = 0;
                break;
        }

        VehicleDestinations.Replace(simulation, Vehicle, rows[..DestinationSequence.Normalize(rows, count)]);
    }

    public void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        Vehicle.Write(writer, "vehicle");
        writer.WriteNumber("op", (int)Op);
        writer.WriteNumber("index", Index);
        writer.WriteNumber("stationId", StationId);
        writer.WriteNumber("to", To);
        writer.WriteNumber("rule", (int)Rule);
    }

    internal static EditDestinationsCommand Read(JsonElement e) => new(
        e.GetProperty("companyId").GetInt32(), VehicleRef.Read(e.GetProperty("vehicle")), (DestinationEdit)e.GetProperty("op").GetInt32(),
        e.GetProperty("index").GetInt32(), e.GetProperty("stationId").GetInt32(), e.GetProperty("to").GetInt32(),
        (StopRule)e.GetProperty("rule").GetInt32());
}

/// <summary>
/// Replaces a vehicle's list with another vehicle's, keeping only what it can serve (contracts/commands.md
/// <c>copyDestinations</c>, spec FR-008–FR-010).
/// </summary>
public sealed record CopyDestinationsCommand(int CompanyId, VehicleRef Vehicle, VehicleRef Source) : ISimulationCommand
{
    public const string Type = "copyDestinations";

    public string TypeName => Type;

    public CommandResult Validate(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        var reason = VehicleDestinations.Check(simulation, CompanyId, Vehicle) ?? VehicleDestinations.Check(simulation, CompanyId, Source);
        if (reason is null && Vehicle != Source)
        {
            Span<Destination> rows = stackalloc Destination[DestinationListRegistry.MaxDestinations];
            reason = VehicleDestinations.Filter(simulation, Vehicle, VehicleDestinations.RowsOf(simulation, Source), rows) == 0
                ? ConstructionReasons.NothingToCopy
                : null;
        }

        return reason is null ? CommandResult.Success : VehicleCommand.Rejected(reason);
    }

    public void Apply(GameSimulation simulation)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (Vehicle == Source)
        {
            return;
        }

        Span<Destination> rows = stackalloc Destination[DestinationListRegistry.MaxDestinations];
        var count = VehicleDestinations.Filter(simulation, Vehicle, VehicleDestinations.RowsOf(simulation, Source), rows);
        VehicleDestinations.Replace(simulation, Vehicle, rows[..count]); // Equal content of the same mode shares the list.
    }

    public void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        Vehicle.Write(writer, "vehicle");
        Source.Write(writer, "source");
    }

    internal static CopyDestinationsCommand Read(JsonElement e) => new(
        e.GetProperty("companyId").GetInt32(), VehicleRef.Read(e.GetProperty("vehicle")), VehicleRef.Read(e.GetProperty("source")));
}
