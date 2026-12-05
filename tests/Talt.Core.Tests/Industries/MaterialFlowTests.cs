using Talt.Core.Content;
using Talt.Core.Industries;

namespace Talt.Core.Tests.Industries;

public class MaterialFlowTests
{
    private static readonly MaterialFlow Flow = MaterialFlow.FromContent(GameContent.Default);

    private static MaterialFlowNode Node(string id) =>
        Assert.Single(Flow.Nodes, n => n.Id == id);

    private static bool HasEdge(string from, string to, string cargo)
    {
        var fromIndex = Flow.Nodes.ToList().FindIndex(n => n.Id == from);
        var toIndex = Flow.Nodes.ToList().FindIndex(n => n.Id == to);
        return Flow.Edges.Any(e => e.From == fromIndex && e.To == toIndex && e.CargoId == cargo);
    }

    [Fact]
    public void RawMaterials_AreTheCargoProducedByMinesFarmsAndWells()
    {
        var raw = Flow.Nodes.Where(n => n.Kind == MaterialFlowNodeKind.RawMaterial).Select(n => n.Id).ToList();

        Assert.Equal(new[] { "coal", "wood", "iron-ore", "grain", "livestock", "oil", "fish" }, raw);
        Assert.Contains("coal-mine", Node("coal").Producers);
        Assert.Contains("forest", Node("wood").Producers);
        Assert.Contains("iron-mine", Node("iron-ore").Producers);
        Assert.Contains("farm", Node("grain").Producers);
        Assert.Contains("farm", Node("livestock").Producers);
        Assert.Contains("oil-well", Node("oil").Producers);
        Assert.Contains("fishing-bank", Node("fish").Producers);
    }

    [Fact]
    public void Factories_AreStagedByTheDepthOfTheirInputs()
    {
        Assert.Equal(MaterialFlowNodeKind.Factory, Node("sawmill").Kind);
        Assert.Equal(1, Node("sawmill").Stage);
        Assert.Equal(1, Node("steel-mill").Stage);
        Assert.Equal(1, Node("refinery").Stage);
        Assert.Equal(1, Node("food-plant").Stage);
        Assert.Equal(2, Node("factory").Stage);
    }

    [Fact]
    public void Edges_FollowRawMaterialsIntoFactories()
    {
        Assert.True(HasEdge("iron-ore", "steel-mill", "iron-ore"));
        Assert.True(HasEdge("coal", "steel-mill", "coal"));
        Assert.True(HasEdge("wood", "sawmill", "wood"));
        Assert.True(HasEdge("oil", "refinery", "oil"));
        Assert.True(HasEdge("grain", "food-plant", "grain"));
        Assert.True(HasEdge("livestock", "food-plant", "livestock"));
        Assert.True(HasEdge("fish", "food-plant", "fish"));
    }

    [Fact]
    public void Edges_FollowFactoryOutputsIntoTheNextFactory()
    {
        Assert.True(HasEdge("steel-mill", "factory", "steel"));
        Assert.True(HasEdge("sawmill", "factory", "lumber"));
        Assert.Contains(Node("factory").Recipes, recipe =>
            recipe.InputCargoId == "lumber" && recipe.OutputCargoId == "goods");
    }

    [Fact]
    public void FinalDestinations_AreTownsAndConsumingIndustries()
    {
        var towns = Node(MaterialFlow.TownsId);
        Assert.Equal(MaterialFlowNodeKind.Destination, towns.Kind);
        Assert.Contains("goods", towns.Inputs);
        Assert.Contains("food", towns.Inputs);
        Assert.True(HasEdge("factory", MaterialFlow.TownsId, "goods"));
        Assert.True(HasEdge("food-plant", MaterialFlow.TownsId, "food"));

        var power = Node("power-station");
        Assert.Equal(MaterialFlowNodeKind.Destination, power.Kind);
        Assert.Contains("coal", power.Inputs);
        Assert.True(HasEdge("coal", "power-station", "coal"));
    }

    [Fact]
    public void TownsNode_ListsTheCargoBoundToTownAcceptanceInTheData()
    {
        Assert.Equal(new[] { "goods", "food" }, Node(MaterialFlow.TownsId).Inputs);

        // Move the food column to fuel in the data: the towns node follows it, not fixed cargo ids.
        var cargo = WithoutTownAcceptance(EmbeddedText("content/cargo.json"), "food")
            .Replace("\"color\": \"#C46A2A\",", "\"color\": \"#C46A2A\", \"townAcceptance\": \"food\",", StringComparison.Ordinal);
        Assert.Contains("\"townAcceptance\": \"food\",", cargo, StringComparison.Ordinal);
        var content = GameContent.FromJson(cargo, EmbeddedText("content/industries.json"));
        var flow = MaterialFlow.FromContent(content);

        var towns = flow.Nodes.Single(node => node.Id == MaterialFlow.TownsId);
        Assert.Equal(new[] { "goods", "fuel" }, towns.Inputs);
        var refinery = flow.Nodes.Single(node => node.Id == "refinery");
        var foodPlant = flow.Nodes.Single(node => node.Id == "food-plant");
        Assert.Empty(refinery.OutputsWithoutDestination);
        Assert.Equal(new[] { "food" }, foodPlant.OutputsWithoutDestination);
        var townsIndex = flow.Nodes.ToList().IndexOf(towns);
        Assert.Contains(flow.Edges, edge => edge.To == townsIndex && edge.CargoId == "fuel");
        Assert.DoesNotContain(flow.Edges, edge => edge.To == townsIndex && edge.CargoId == "food");
    }

    [Fact]
    public void TownsNode_IsLeftOutWhenNoCargoIsAcceptedByTowns()
    {
        var cargo = WithoutTownAcceptance(WithoutTownAcceptance(EmbeddedText("content/cargo.json"), "food"), "goods");
        var flow = MaterialFlow.FromContent(GameContent.FromJson(cargo, EmbeddedText("content/industries.json")));

        Assert.DoesNotContain(flow.Nodes, node => node.Id == MaterialFlow.TownsId);
    }

    [Fact]
    public void Factories_NameTheOutputsNothingAccepts()
    {
        Assert.Empty(Node("sawmill").OutputsWithoutDestination);
        Assert.Equal(new[] { "fuel" }, Node("refinery").OutputsWithoutDestination);
        Assert.Empty(Node("factory").OutputsWithoutDestination);
        Assert.Empty(Node("food-plant").OutputsWithoutDestination);
    }

    [Fact]
    public void TownCycles_ArePassengersAndMail()
    {
        Assert.Equal(new[] { "passengers", "mail" }, Flow.Cycles);
    }

    [Fact]
    public void EveryEdge_CarriesAKnownCargoAndJoinsTwoNodes()
    {
        var content = GameContent.Default;
        Assert.All(Flow.Edges, edge =>
        {
            Assert.InRange(edge.From, 0, Flow.Nodes.Count - 1);
            Assert.InRange(edge.To, 0, Flow.Nodes.Count - 1);
            Assert.NotEqual(edge.From, edge.To);
            Assert.True(content.CargoIndex(edge.CargoId) >= 0, edge.CargoId);
        });
    }

    private static string EmbeddedText(string name)
    {
        using var stream = typeof(GameContent).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded data file '{name}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string WithoutTownAcceptance(string cargoJson, string value)
    {
        var field = $"\"townAcceptance\": \"{value}\"";
        var start = cargoJson.IndexOf(field, StringComparison.Ordinal);
        Assert.True(start >= 0, field);
        var comma = cargoJson.LastIndexOf(',', start);
        return cargoJson.Remove(comma, start + field.Length - comma);
    }
}
