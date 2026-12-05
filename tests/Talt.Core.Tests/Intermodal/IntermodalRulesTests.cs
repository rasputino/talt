using Talt.Core.Intermodal;

namespace Talt.Core.Tests.Intermodal;

public class IntermodalRulesTests
{
    [Theory]
    [InlineData("missingFacilities")]
    [InlineData("invalidDuration")]
    [InlineData("incompatibleCargo")]
    public void InvalidContentIsRejectedAtLoad(string error)
    {
        using var embedded = typeof(IntermodalRules).Assembly.GetManifestResourceStream("Talt.Core.Intermodal.Data.intermodal.json")!;
        var root = System.Text.Json.Nodes.JsonNode.Parse(embedded)!.AsObject();
        switch (error)
        {
            case "missingFacilities": root.Remove("facilities"); break;
            case "invalidDuration": root["lockTicks"] = 0; break;
            case "incompatibleCargo":
                foreach (var model in root["models"]!.AsArray())
                {
                    if (model!["id"]!.GetValue<string>() == "swift-courier")
                    {
                        model["cargoIds"]![0] = "coal";
                    }
                }

                break;
        }

        using var data = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(root.ToJsonString()));
        Assert.Throws<InvalidDataException>(() => IntermodalRules.FromStream(data));
    }

    [Fact]
    public void InitialFleetHasCompatibleShortAndLongRunwayModelsAndAFerry()
    {
        var rules = IntermodalRules.Default;
        var ferry = rules.Models[rules.FindModel("estuary-ferry")];
        Assert.False(ferry.IsAircraft);
        Assert.Contains("passengers", ferry.CargoIds);
        Assert.Contains("mail", ferry.CargoIds);
        var fishingBoat = rules.Models[rules.FindModel("fishing-boat")];
        Assert.False(fishingBoat.IsAircraft);
        Assert.Equal(["fish"], fishingBoat.CargoIds);
        Assert.True(fishingBoat.Available(1950));
        Assert.Contains(rules.Models, model => model.IsAircraft && !model.RequiresLongRunway && model.Available(1950));
        Assert.Contains(rules.Models, model => model.IsAircraft && model.RequiresLongRunway);
        Assert.Equal(-1, rules.FindModel("unknown"));
    }
}
