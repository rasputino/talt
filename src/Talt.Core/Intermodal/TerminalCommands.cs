using System.Text.Json;
using Talt.Core.Construction;
using Talt.Core.Simulation;

namespace Talt.Core.Intermodal;

/// <summary>Builds a straight canal, a low-to-high lock, a dock or an airport footprint.</summary>
public sealed record BuildTerminalCommand(int CompanyId, TerminalKind Kind, int X, int Z, int EndX, int EndZ) : ConstructionCommand(CompanyId)
{
    public const string Type = "buildTerminal";
    public override string TypeName => Type;
    protected override void Plan(ConstructionState state, ConstructionPlanner planner, ConstructionPlan plan)
        => TerminalPlanner.PlanBuild(state, CompanyId, Kind, X, Z, EndX, EndZ, plan);
    protected override void Committed(GameSimulation simulation) => simulation.Construction!.Terminals.Build(simulation.Construction, this);
    public override void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("kind", (int)Kind);
        writer.WriteNumber("x", X);
        writer.WriteNumber("z", Z);
        writer.WriteNumber("endX", EndX);
        writer.WriteNumber("endZ", EndZ);
    }

    internal static BuildTerminalCommand Read(JsonElement e) => new(e.GetProperty("companyId").GetInt32(),
        (TerminalKind)e.GetProperty("kind").GetByte(), e.GetProperty("x").GetInt32(), e.GetProperty("z").GetInt32(),
        e.GetProperty("endX").GetInt32(), e.GetProperty("endZ").GetInt32());
}

/// <summary>Removes a complete terminal or a single canal segment at the selected tile.</summary>
public sealed record RemoveTerminalCommand(int CompanyId, int X, int Z) : ConstructionCommand(CompanyId)
{
    public const string Type = "removeTerminal";
    public override string TypeName => Type;
    protected override void Plan(ConstructionState state, ConstructionPlanner planner, ConstructionPlan plan)
        => TerminalPlanner.PlanRemoval(state, CompanyId, X, Z, plan);
    protected override void Committed(GameSimulation simulation) => simulation.Construction!.Terminals.Remove(simulation.Construction, X, Z);
    public override void WriteProperties(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumber("companyId", CompanyId);
        writer.WriteNumber("x", X);
        writer.WriteNumber("z", Z);
    }

    internal static RemoveTerminalCommand Read(JsonElement e) => new(e.GetProperty("companyId").GetInt32(),
        e.GetProperty("x").GetInt32(), e.GetProperty("z").GetInt32());
}
