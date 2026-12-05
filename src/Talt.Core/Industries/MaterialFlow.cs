using Talt.Core.Content;

namespace Talt.Core.Industries;

/// <summary>What a node of the material flow diagram represents.</summary>
public enum MaterialFlowNodeKind : byte
{
    /// <summary>A cargo mined, grown or pumped by an industry.</summary>
    RawMaterial = 0,

    /// <summary>An industry kind that turns accepted cargo into another cargo.</summary>
    Factory,

    /// <summary>An industry that consumes cargo without producing anything, or the towns.</summary>
    Destination,
}

/// <summary>
/// One node of the raw material → factory → destination diagram (feature presentation, not simulation
/// state). Built only from <see cref="GameContent"/> so the diagram always matches the data files.
/// </summary>
/// <param name="Kind">Raw material, factory or final destination.</param>
/// <param name="Id">Cargo id for raw materials, industry kind id otherwise, or <c>towns</c>.</param>
/// <param name="NameKey">Localization key of the node name.</param>
/// <param name="Color">Packed 0xRRGGBB colour used for the node stripe and its arrows.</param>
/// <param name="Stage">Column depth: 0 for raw materials, 1+ for factories, destinations last.</param>
/// <param name="Inputs">Cargo ids the node accepts or consumes.</param>
/// <param name="Outputs">Cargo ids the node makes.</param>
/// <param name="Recipes">Conversions of a factory, in data order.</param>
/// <param name="Producers">Industry kinds that produce a raw material.</param>
/// <param name="OutputsWithoutDestination">Cargo a factory makes that nothing accepts.</param>
public sealed record MaterialFlowNode(
    MaterialFlowNodeKind Kind,
    string Id,
    string NameKey,
    uint Color,
    int Stage,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<RecipeDefinition> Recipes,
    IReadOnlyList<string> Producers,
    IReadOnlyList<string> OutputsWithoutDestination);

/// <summary>One cargo-carrying arrow between two <see cref="MaterialFlowNode"/> indices.</summary>
/// <param name="From">Index of the source node.</param>
/// <param name="To">Index of the target node.</param>
/// <param name="CargoId">Cargo the arrow carries.</param>
public readonly record struct MaterialFlowEdge(int From, int To, string CargoId);

/// <summary>
/// The production chain of the game content: raw materials, the factories that process them and the
/// final destinations (towns and industries that consume cargo without making anything). Built from
/// <see cref="GameContent"/>; deterministic and free of simulation state. The client draws it as a
/// diagram and tests check it against the data files.
/// </summary>
public sealed class MaterialFlow
{
    /// <summary>Node id of the towns' final destination.</summary>
    public const string TownsId = "towns";

    private MaterialFlow(IReadOnlyList<MaterialFlowNode> nodes, IReadOnlyList<MaterialFlowEdge> edges, IReadOnlyList<string> cycles)
    {
        Nodes = nodes;
        Edges = edges;
        Cycles = cycles;
    }

    /// <summary>Raw materials first, then factories by stage, then final destinations.</summary>
    public IReadOnlyList<MaterialFlowNode> Nodes { get; }

    /// <summary>Cargo arrows between nodes, in node order.</summary>
    public IReadOnlyList<MaterialFlowEdge> Edges { get; }

    /// <summary>Closed town cycles that never enter a factory: passengers and mail.</summary>
    public IReadOnlyList<string> Cycles { get; }

    /// <summary>Builds the diagram from a content catalogue.</summary>
    public static MaterialFlow FromContent(GameContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        // Raw materials and the industry kinds that produce them, in cargo-file order.
        var rawProducers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var k = 0; k < content.IndustryKindCount; k++)
        {
            var kind = content.IndustryKind(k);
            foreach (var production in kind.Production)
            {
                if (production.PerMonth <= 0 || Cargo(content, production.CargoId)?.Category != CargoCategory.RawMaterial)
                {
                    continue;
                }

                if (!rawProducers.TryGetValue(production.CargoId, out var producers))
                {
                    rawProducers.Add(production.CargoId, producers = []);
                }

                if (!producers.Contains(kind.Id))
                {
                    producers.Add(kind.Id);
                }
            }
        }

        var rawIds = rawProducers.Keys.ToList();
        rawIds.Sort((a, b) => content.CargoIndex(a).CompareTo(content.CargoIndex(b)));

        // Factories and the cargo their recipes make.
        var factoryKindIndices = new List<int>();
        var factoryProducers = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var k = 0; k < content.IndustryKindCount; k++)
        {
            var kind = content.IndustryKind(k);
            if (kind.Recipes.Count == 0)
            {
                continue;
            }

            factoryKindIndices.Add(k);
            foreach (var recipe in kind.Recipes)
            {
                if (!factoryProducers.TryGetValue(recipe.OutputCargoId, out var producers))
                {
                    factoryProducers.Add(recipe.OutputCargoId, producers = []);
                }

                if (!producers.Contains(k))
                {
                    producers.Add(k);
                }
            }
        }

        // How many factory layers an input needs (one for a factory fed only by raw materials).
        var stageOf = new Dictionary<int, int>();
        var visiting = new HashSet<int>();
        int StageOf(int kindIndex)
        {
            if (stageOf.TryGetValue(kindIndex, out var known))
            {
                return known;
            }

            if (!visiting.Add(kindIndex))
            {
                return 1; // A recipe cycle in the data: keep it finite.
            }

            var deepest = 0;
            foreach (var input in content.IndustryKind(kindIndex).Accepts)
            {
                if (factoryProducers.TryGetValue(input, out var producers))
                {
                    foreach (var producer in producers)
                    {
                        if (producer != kindIndex)
                        {
                            deepest = Math.Max(deepest, StageOf(producer));
                        }
                    }
                }
            }

            visiting.Remove(kindIndex);
            return stageOf[kindIndex] = deepest + 1;
        }

        // Nodes: raw materials, factories sorted by stage then data order, destinations.
        var nodes = new List<MaterialFlowNode>();
        var rawIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var cargoId in rawIds)
        {
            var cargo = content.Cargo(content.CargoIndex(cargoId));
            rawIndex.Add(cargoId, nodes.Count);
            nodes.Add(new MaterialFlowNode(
                MaterialFlowNodeKind.RawMaterial, cargoId, cargo.NameKey, cargo.Color, 0,
                [], [cargoId], [], rawProducers[cargoId], []));
        }

        factoryKindIndices.Sort((a, b) =>
        {
            var stage = StageOf(a).CompareTo(StageOf(b));
            return stage != 0 ? stage : a.CompareTo(b);
        });

        var factoryIndex = new Dictionary<int, int>();
        foreach (var kindIndex in factoryKindIndices)
        {
            var kind = content.IndustryKind(kindIndex);
            var color = FactoryColor(content, kind);
            factoryIndex.Add(kindIndex, nodes.Count);
            nodes.Add(new MaterialFlowNode(
                MaterialFlowNodeKind.Factory, kind.Id, kind.NameKey, color, StageOf(kindIndex),
                [.. kind.Accepts], Outputs(content, kind), kind.Recipes, [], []));
        }

        var destinationKinds = new List<int>();
        for (var k = 0; k < content.IndustryKindCount; k++)
        {
            var kind = content.IndustryKind(k);
            if (kind.Recipes.Count == 0 && kind.Accepts.Count > 0 && kind.Production.Count == 0)
            {
                destinationKinds.Add(k);
            }
        }

        // Towns accept the cargo the data binds to a town building acceptance column, in column order.
        var townCargo = new List<string>();
        foreach (var column in (ReadOnlySpan<TownAcceptance>)[TownAcceptance.Goods, TownAcceptance.Food])
        {
            var index = content.TownCargoIndex(column);
            if (index >= 0)
            {
                townCargo.Add(content.Cargo(index).Id);
            }
        }

        if (townCargo.Count > 0)
        {
            var color = content.Cargo(content.CargoIndex(townCargo[0])).Color;
            nodes.Add(new MaterialFlowNode(
                MaterialFlowNodeKind.Destination, TownsId, "flow.towns", color, int.MaxValue,
                townCargo, [], [], [], []));
        }

        foreach (var kindIndex in destinationKinds)
        {
            var kind = content.IndustryKind(kindIndex);
            var color = Cargo(content, kind.Accepts[0])?.Color ?? 0xFFFFFFu;
            nodes.Add(new MaterialFlowNode(
                MaterialFlowNodeKind.Destination, kind.Id, kind.NameKey, color, int.MaxValue,
                [.. kind.Accepts], [], [], [], []));
        }

        // Edges: every accepted cargo comes from a raw node or from the factories that make it.
        var edges = new List<MaterialFlowEdge>();
        var seen = new HashSet<(int From, int To, string Cargo)>();
        void Connect(int from, int to, string cargoId)
        {
            if (from >= 0 && to >= 0 && from != to && seen.Add((from, to, cargoId)))
            {
                edges.Add(new MaterialFlowEdge(from, to, cargoId));
            }
        }

        void ConnectInputs(int target, IReadOnlyList<string> inputs, int selfKind = -1)
        {
            foreach (var cargoId in inputs)
            {
                if (rawIndex.TryGetValue(cargoId, out var raw))
                {
                    Connect(raw, target, cargoId);
                }

                if (factoryProducers.TryGetValue(cargoId, out var producers))
                {
                    foreach (var producer in producers)
                    {
                        if (producer != selfKind)
                        {
                            Connect(factoryIndex[producer], target, cargoId);
                        }
                    }
                }
            }
        }

        for (var k = 0; k < factoryKindIndices.Count; k++)
        {
            var kindIndex = factoryKindIndices[k];
            ConnectInputs(factoryIndex[kindIndex], content.IndustryKind(kindIndex).Accepts, kindIndex);
        }

        for (var n = 0; n < nodes.Count; n++)
        {
            if (nodes[n].Kind == MaterialFlowNodeKind.Destination)
            {
                ConnectInputs(n, nodes[n].Inputs);
            }
        }

        // A factory output nothing accepts is a dead end; the client says so on the card.
        for (var n = 0; n < nodes.Count; n++)
        {
            var node = nodes[n];
            if (node.Kind != MaterialFlowNodeKind.Factory)
            {
                continue;
            }

            var dead = new List<string>();
            foreach (var output in node.Outputs)
            {
                var consumed = false;
                foreach (var edge in edges)
                {
                    if (edge.From == n && string.Equals(edge.CargoId, output, StringComparison.Ordinal))
                    {
                        consumed = true;
                        break;
                    }
                }

                if (!consumed)
                {
                    dead.Add(output);
                }
            }

            if (dead.Count > 0)
            {
                nodes[n] = node with { OutputsWithoutDestination = dead };
            }
        }

        // Passengers and mail are generated and consumed by town buildings: closed cycles that never
        // pass through a factory. The client draws them as loops on the towns card.
        var cycles = new List<string>();
        for (var c = 0; c < content.CargoCount; c++)
        {
            var cargo = content.Cargo(c);
            if (cargo.Category is CargoCategory.Passenger or CargoCategory.Mail)
            {
                cycles.Add(cargo.Id);
            }
        }

        return new MaterialFlow(nodes, edges, cycles);
    }

    private static CargoDefinition? Cargo(GameContent content, string cargoId)
    {
        var index = content.CargoIndex(cargoId);
        return index < 0 ? null : content.Cargo(index);
    }

    private static string[] Outputs(GameContent content, IndustryKindDefinition kind)
    {
        var outputs = new List<string>();
        foreach (var recipe in kind.Recipes)
        {
            if (Cargo(content, recipe.OutputCargoId) is not null && !outputs.Contains(recipe.OutputCargoId))
            {
                outputs.Add(recipe.OutputCargoId);
            }
        }

        return [.. outputs];
    }

    private static uint FactoryColor(GameContent content, IndustryKindDefinition kind)
    {
        foreach (var recipe in kind.Recipes)
        {
            if (Cargo(content, recipe.OutputCargoId) is { } output)
            {
                return output.Color;
            }
        }

        return 0xFFFFFFu;
    }
}
