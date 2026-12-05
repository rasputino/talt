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
}
