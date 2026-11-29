using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Content;
using Talt.Core.Finance;
using Talt.Core.Saves;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Tests.Support;
using Talt.Core.Tests.Finance;
using Talt.Core.Tests.Stations;

namespace Talt.Core.Tests.Scenarios;

public class CompanyGoalsTests
{
    [Theory]
    [InlineData("coal-corridor")]
    [InlineData("town-exchange")]
    public void FixedStartHasRequiredSuppliersAndDestinations(string id)
    {
        var definition = ScenarioCatalog.Default.Find(id);
        var scenario = definition.CreateSettings();
        var replay = RecordedSession.FromJson(new RecordedSession(scenario).ToJson()).Settings;
        var game = GameSimulation.Create(replay);
        Assert.Equal(GameSimulation.Create(scenario).ComputeFingerprint(), game.ComputeFingerprint());
        Assert.Throws<ArgumentException>(() => GameSimulation.Create(scenario with { Seed = scenario.Seed + 1 }));
        if (definition.Kind == GoalKind.Cargo)
        {
            var coal = game.Content.CargoIndex("coal");
            Assert.Contains(game.Industries.OpenSlots(), s => game.Industries.EffectiveProductionPerMonth(s, coal) > 0);
            Assert.Contains(game.Industries.OpenSlots(), s => game.Content.IndustryKind(game.Industries.KindIndexAt(s)).AcceptsCargo("coal"));
        }
        else
        {
            Assert.True(QualifyingTowns(game).Length >= 2, "The map needs at least two towns above the scenario threshold.");
        }
    }

    [Fact]
    public void AuthoredDifficultyIsValidatedAndLocked()
    {
        using var stream = typeof(ScenarioCatalog).Assembly.GetManifestResourceStream("Talt.Core.Scenarios.Data.scenarios.json")!;
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd().Replace("\"startingMoneyPercent\": 100", "\"startingMoneyPercent\": 150", StringComparison.Ordinal);
        var authored = ScenarioCatalog.FromJson(json, GameContent.Default).Find("coal-corridor");
        var settings = authored.CreateSettings();
        Assert.Equal(150, settings.EffectiveFinance.EffectiveDifficulty.StartingMoneyPercent);
        authored.CheckSettings(settings);
        Assert.Throws<ArgumentException>(() => authored.CheckSettings(settings with { Finance = null }));
        Assert.Throws<InvalidDataException>(() => ScenarioCatalog.FromJson(json.Replace("150", "-1", StringComparison.Ordinal), GameContent.Default));
    }

    [Fact]
    public void ChangedCatalogWarnsAndRetainsEffectiveRules()
    {
        var game = FinanceKit.Flat().Simulation;
        using var snapshot = SaveGame.Capture(game, new SaveDetailsInput("catalog", SaveKind.Manual, DateTimeOffset.UnixEpoch, "test"));
        var goals = Assert.Single(snapshot.Sections, section => section.Id == SaveSectionId.Of("GOAL"));
        var bytes = goals.Payload.SegmentArray(0);
        bytes[0] ^= 1; // Catalog fingerprint from a different release.
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(sizeof(ulong)), 100);
        using var stream = new MemoryStream();
        SaveFile.Write(stream, snapshot.Details!.ToJson(), snapshot.Thumbnail, snapshot.Sections);
        stream.Position = 0;
        var result = SaveGame.Load(stream, new SaveLoadOptions(Rules: game.Construction!.Rules));
        Assert.Equal(SaveLoadStatus.LoadedWithChangedData, result.Status);
        var restored = result.Simulation!;
        restored.Construction!.Player.Ledger!.Add(Ledger.IncomeSlot(0), 100);
        RunYear(restored);
        Assert.Equal(500, restored.Goals!.LatestRating!.Value.ProfitPoints);
    }

    [Fact]
    public void RestoredPassengerObjectiveAcceptsFinalStationArrivalsAfterCatalogKindChanges()
    {
        var game = GameSimulation.Create(ScenarioCatalog.Default.Find("town-exchange").CreateSettings());
        using var snapshot = SaveGame.Capture(game, new SaveDetailsInput("changed-kind", SaveKind.Manual, DateTimeOffset.UnixEpoch, "test"));
        // Model an older catalog where the scenario now called Coal Corridor originally used the passenger objective.
        var core = Assert.Single(snapshot.Sections, s => s.Id == SaveSections.Core).Payload;
        var offset = core.Segment(0).IndexOf("town-exchange"u8);
        Assert.True(offset >= 0);
        "coal-corridor"u8.CopyTo(core.SegmentArray(0).AsSpan(offset));
        Assert.Single(snapshot.Sections, s => s.Id == SaveSectionId.Of("GOAL")).Payload.SegmentArray(0)[0] ^= 1;
        using var stream = new MemoryStream();
        SaveFile.Write(stream, snapshot.Details!.ToJson(), snapshot.Thumbnail, snapshot.Sections);
        stream.Position = 0;
        var result = SaveGame.Load(stream);
        Assert.Equal(SaveLoadStatus.LoadedWithChangedData, result.Status);
        var loaded = result.Simulation!;
        var kit = new StationKit(loaded);
        var towns = QualifyingTowns(loaded);
        var stops = towns.Select(t => kit.ServeTown(t)).ToArray();
        var cargo = loaded.Content.CargoIndex("passengers");
        for (var i = 0; i < towns.Length; i++)
        {
            var source = (i + 1) % towns.Length;
            var hold = new CargoHold();
            hold.Add(new HeldCargo(cargo, 1, stops[source], towns[source], towns[i], kit.Stations.Today));
            Assert.Equal(1, kit.Stations.Unload(stops[i], hold, UnloadMode.Normal).Delivered);
        }

        RunMonth(loaded, false);
        Assert.Equal(GoalKind.TownArrivals, loaded.Goals!.Scenario!.Kind);
        Assert.Equal(GoalStatus.Succeeded, loaded.Goals.Status);
    }

    [Fact]
    public void ReaderRejectsImpossiblePracticeFlag()
    {
        var game = FinanceKit.Flat().Simulation;
        using var snapshot = SaveGame.Capture(game, new SaveDetailsInput("damaged", SaveKind.Manual, DateTimeOffset.UnixEpoch, "test"));
        var section = Assert.Single(snapshot.Sections, s => s.Id == SaveSectionId.Of("GOAL"));
        // Free game: fingerprint and four scoring parameters, then status, progress, required and practice.
        const int practiceOffset = sizeof(ulong) + (5 * sizeof(int)) + (2 * sizeof(long));
        section.Payload.SegmentArray(0)[practiceOffset] = 1;
        using var stream = new MemoryStream();
        SaveFile.Write(stream, snapshot.Details!.ToJson(), snapshot.Thumbnail, snapshot.Sections);
        stream.Position = 0;
        Assert.Equal(SaveLoadStatus.Damaged, SaveGame.Load(stream).Status);
    }

    [Fact]
    public void TownArrivalsUseBothEndpointsAndResetMonthlyAcrossReload()
    {
        var game = GameSimulation.Create(ScenarioCatalog.Default.Find("town-exchange").CreateSettings());
        var towns = QualifyingTowns(game);
        var passenger = game.Content.CargoIndex("passengers");
        var delivery = new CargoDelivery(Company.PlayerId, passenger, 1, 0, 1, towns[1], 0, 0, DeliveryConsumer.Town, towns[0]);
        game.Stations!.DeliveryListener!.OnDelivered(delivery);
        game.Stations.DeliveryListener.OnDelivered(delivery with { SourceTown = towns[1], ConsumerId = towns[1] });
        game.Stations.DeliveryListener.OnDelivered(delivery with { SourceTown = towns[0], ConsumerId = towns[1], Cargo = game.Content.CargoIndex("mail") });
        var loaded = RoundTrip(game);
        RunMonth(game, false);
        RunMonth(loaded, true);
        Assert.Equal(game.ComputeFingerprint(), loaded.ComputeFingerprint());
        Assert.Equal(1, loaded.Goals!.Progress);
        Assert.Equal(GoalStatus.Active, loaded.Goals.Status);
        RunMonth(game, false);
        Assert.Equal(0, game.Goals!.Progress);
        towns = QualifyingTowns(game);
        for (var i = 0; i < towns.Length; i++)
        {
            game.Stations.DeliveryListener.OnDelivered(delivery with { SourceTown = towns[(i + 1) % towns.Length], ConsumerId = towns[i] });
        }

        RunMonth(game, false);
        Assert.Equal(GoalStatus.Succeeded, game.Goals.Status);
    }

    [Fact]
    public void CargoGoalCountsOnlyFinalDeliveriesAndLocksResultEligibility()
    {
        var scenario = ScenarioCatalog.Default.Find("coal-corridor");
        var game = GameSimulation.Create(scenario.CreateSettings());
        var coal = game.Content.CargoIndex("coal");
        var delivery = new CargoDelivery(Company.PlayerId, coal, scenario.Target, 0, 1, -1, 0, 0, DeliveryConsumer.DebugService, -1);
        game.Stations!.DeliveryListener!.OnDelivered(delivery);
        RunMonth(game, false);
        Assert.Equal(0, game.Goals!.Progress);
        game.Stations.DeliveryListener.OnDelivered(delivery with { ConsumerKind = DeliveryConsumer.Industry });
        RunMonth(game, false);
        Assert.Equal(GoalStatus.Succeeded, game.Goals.Status);
        game.Submit(new EnableInfiniteMoneyCommand(Company.PlayerId));
        game.Tick(false);
        Assert.False(RoundTrip(game).Goals!.Practice);
    }

    [Fact]
    public void RatingUsesOperatingResultsAndFinalVolumeOfClosedYear()
    {
        var game = FinanceKit.Flat().Simulation;
        var company = game.Construction!.Player;
        var ledger = company.Ledger!;
        ledger.Add(Ledger.IncomeSlot(0), 50_000);
        ledger.Add(Ledger.Slot(LedgerCategory.RunningCosts), -1_000);
        ledger.Add(Ledger.Slot(LedgerCategory.PropertyMaintenance), -500);
        ledger.Add(Ledger.Slot(LedgerCategory.VehiclePurchase), -70_000);
        ledger.AddDelivered(0, 800);
        RunYear(game);
        var first = game.Goals!.LatestRating!.Value;
        Assert.Equal(1950, first.Year);
        Assert.Equal(48_500, first.OperatingProfit);
        Assert.Equal(800, first.DeliveredUnits);
        Assert.InRange(first.ProfitPoints, 1, 500);
        Assert.InRange(first.ServicePoints, 1, 500);
        Assert.False(first.Practice);
        game.Submit(new EnableInfiniteMoneyCommand(Company.PlayerId));
        RunYear(game);
        var loaded = RoundTrip(game).Goals!;
        Assert.Equal(first, loaded.RatingAt(0));
        Assert.True(loaded.LatestRating!.Value.Practice);
    }

    [Fact]
    public void LegacySandboxWithFiniteMoneyEarnsOnlyPracticeRatings()
    {
        // Recordings and saves before feature 020 can combine the no-bankruptcy Sandbox with finite money.
        var game = FinanceKit.Flat(new FinanceSettings(Sandbox: true)).Simulation;
        Assert.False(game.Construction!.Player.HasInfiniteMoney);
        Assert.True(game.Goals!.PracticeCompany);
        RunYear(game);
        Assert.True(game.Goals.LatestRating!.Value.Practice);
        Assert.True(RoundTrip(game).Goals!.LatestRating!.Value.Practice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeadlineIsInclusiveAndKeepsPracticeStatus(bool complete)
    {
        var scenario = ScenarioCatalog.Default.Find("coal-corridor");
        var game = GameSimulation.Create(scenario.CreateSettings());
        var player = game.Construction!.Player;
        player.EnableInfiniteMoney(0);
        var boundary = new GameDate(scenario.DeadlineYear + 1, 1, 1, 0);
        if (complete)
        {
            player.Ledger!.AddDelivered(game.Content.CargoIndex("coal"), scenario.Target);
        }

        player.Ledger!.StartMonth(boundary.Year, boundary.Month);
        game.Goals!.CloseMonth(boundary);
        Assert.Equal(complete ? GoalStatus.Succeeded : GoalStatus.Failed, game.Goals.Status);
        Assert.True(game.Goals.Practice);
    }

    [Fact]
    public void PassengerObservationsAndMonthEvaluationDoNotAllocate()
    {
        var game = GameSimulation.Create(ScenarioCatalog.Default.Find("town-exchange").CreateSettings());
        var towns = QualifyingTowns(game);
        var delivery = new CargoDelivery(Company.PlayerId, game.Content.CargoIndex("passengers"), 1, 0, 1, towns[0], 0, 0, DeliveryConsumer.Town, towns[1]);
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            game.Goals!.Observe(delivery);
            game.Goals.CloseMonth(game.Date);
        }, 100, "monthly scenario evaluation");
    }

    private static void RunYear(GameSimulation game)
    {
        var year = game.Date.Year;
        while (game.Date.Year == year)
        {
            game.Tick(false);
        }
    }

    private static int[] QualifyingTowns(GameSimulation game) =>
        Enumerable.Range(0, game.Towns!.Count).Where(t => game.Towns.PopulationOf(t) > game.Goals!.Scenario!.Target).ToArray();

    private static void RunMonth(GameSimulation game, bool parallel)
    {
        var month = game.Date.Month;
        while (month == game.Date.Month)
        {
            game.Tick(parallel);
        }
    }

    private static GameSimulation RoundTrip(GameSimulation game)
    {
        using var stream = new MemoryStream();
        SaveGame.Save(game, stream, new SaveDetailsInput("goals", SaveKind.Manual, DateTimeOffset.UnixEpoch, "test"));
        stream.Position = 0;
        var result = SaveGame.Load(stream, new SaveLoadOptions(Rules: game.Construction!.Rules));
        Assert.True(result.Succeeded, result.Problem);
        Assert.Equal(game.ComputeFingerprint(), result.Simulation!.ComputeFingerprint());
        return result.Simulation;
    }
}
