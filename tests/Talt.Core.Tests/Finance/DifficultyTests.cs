using Talt.Core.Commands;
using Talt.Core.Construction;
using Talt.Core.Finance;
using Talt.Core.Tests.Towns;
using Talt.Core.Tests.Saves;
using Talt.Core.Tests.Rails;
using Talt.Core.Rails;
using Talt.Core.Roads;
using Talt.Core.Tests.Vehicles;
using Talt.Core.Vehicles;
using Talt.Core.Simulation;
using Talt.Core.Towns;
using Talt.Tests.Support;

namespace Talt.Core.Tests.Finance;

public sealed class DifficultyTests
{
    [Fact]
    public void CustomFinanceChangesCashCreditInterestConstructionAndRunningCharges()
    {
        var standard = FinanceKit.Flat();
        var difficulty = new DifficultySettings(StartingMoneyPercent: 150, MaximumLoanPercent: 50, InterestPercent: 200,
            RunningCostsPercent: 150, ConstructionCostsPercent: 200);
        var custom = FinanceKit.Flat(new FinanceSettings(Difficulty: difficulty));
        Assert.Equal(1_500_000, custom.Player().Balance);
        Assert.Equal(standard.Finance().MaxLoan / 2, custom.Finance().MaxLoan);
        Assert.True(custom.Road(4, 4, 12, 4).Succeeded);
        Assert.True(standard.Road(4, 4, 12, 4).Succeeded);
        Assert.Equal(standard.YearSlot(LedgerCategory.Construction) * 2, custom.YearSlot(LedgerCategory.Construction));
        Assert.True(custom.Loan(LoanMode.Borrow).Succeeded);
        Assert.True(standard.Loan(LoanMode.Borrow).Succeeded);
        custom.Finance().RunningCosts.Register(Company.PlayerId, 3650, 10_000);
        custom.Days(1);
        Assert.Equal(-15, custom.YearSlot(LedgerCategory.RunningCosts));
        custom.EndMonth();
        standard.EndMonth();
        Assert.Equal(-83, custom.YearSlot(LedgerCategory.LoanInterest));
        Assert.Equal(-41, standard.YearSlot(LedgerCategory.LoanInterest));
    }

    [Fact]
    public void DifficultySurvivesARecordingAndAffectsFutureStateFingerprint()
    {
        var options = new DifficultySettings(StartingMoneyPercent: 50, MaximumLoanPercent: 150, InterestPercent: 200,
            RunningCostsPercent: 50, ConstructionCostsPercent: 200, TownGrowthPercent: 150, Breakdowns: false, IndustryChanges: false);
        var custom = FinanceKit.Flat(new FinanceSettings(Difficulty: options));
        var session = new RecordedSession(custom.Simulation.Settings);
        Assert.Equal(options, RecordedSession.FromJson(session.ToJson()).Settings.EffectiveFinance.EffectiveDifficulty);
        var breakdownsOff = FinanceKit.Flat(new FinanceSettings(Difficulty: new DifficultySettings(Breakdowns: false)));
        Assert.NotEqual(FinanceKit.Flat().Simulation.ComputeFingerprint(), breakdownsOff.Simulation.ComputeFingerprint());
    }

    [Fact]
    public void InvalidDifficultyIsRejectedBeforeTheFirstTick()
    {
        Assert.Throws<ArgumentException>(() => FinanceKit.Flat(new FinanceSettings(Difficulty: new DifficultySettings(StartingMoneyPercent: -1))));
    }

    [Fact]
    public void TownGrowthSpeedChangesPopulationWithTheSameService()
    {
        var settings = TownTestKit.Scenario(8, towns: new TownSettings(DebugServicePercent: 100));
        var slow = GameSimulation.Create(settings with { Finance = new FinanceSettings(Difficulty: new DifficultySettings(TownGrowthPercent: 50)) });
        var fast = GameSimulation.Create(settings with { Finance = new FinanceSettings(Difficulty: new DifficultySettings(TownGrowthPercent: 200)) });
        TownTestKit.RunMonths(slow, 12);
        TownTestKit.RunMonths(fast, 12);
        Assert.True(TownTestKit.TotalPopulation(fast.Towns!) > TownTestKit.TotalPopulation(slow.Towns!));
    }

    [Fact]
    public void SettingsAndCustomRulesContinueAfterSaveAndLoad()
    {
        var difficulty = new DifficultySettings(StartingMoneyPercent: 150, MaximumLoanPercent: 50,
            RunningCostsPercent: 150, ConstructionCostsPercent: 50, TownGrowthPercent: 150, Breakdowns: false, IndustryChanges: false);
        var settings = SaveTestGames.Settings with { Finance = new FinanceSettings(Difficulty: difficulty) };
        var original = GameSimulation.Create(settings);
        original.Submit(new ChangeLoanCommand(Company.PlayerId, LoanMode.Borrow));
        original.Tick(false);
        var restored = RoundTrip.SaveAndLoad(original);
        Assert.Equal(difficulty, restored.Construction!.Difficulty);
        RoundTrip.AssertContinuesIdentically(original, restored, 1500);
        Assert.Equal(0, restored.Industries.MonthsNeglectedAt(0));
    }

    [Fact]
    public void BreakdownSwitchPreventsBreakdownsOnAnUnservicedBus()
    {
        var finance = new FinanceSettings(Difficulty: new DifficultySettings(Breakdowns: false, RunningCostsPercent: 150));
        var kit = new VehicleKit(FinanceKit.Flat(finance, balance: 100_000_000).Simulation);
        var (west, east, depot) = kit.Corridor();
        var bus = kit.Buy(depot);
        kit.Run(new SetServiceIntervalCommand(Company.PlayerId, bus, 0));
        var line = kit.Line([west, east], bus);
        var slot = kit.Slot(bus);
        long annual = kit.Vehicles.ModelAt(slot).RunningCostPerYear;
        kit.Days(1);
        var daily = -(annual * 150 / 100 / 365);
        Assert.Equal(daily, kit.Vehicles.ProfitThisYearAt(slot));
        Assert.Equal(daily, kit.Vehicles.Lines.CurrentYear(line).Profit);
        Assert.Equal(daily, kit.State.Player.Ledger!.Month(0, Ledger.Slot(LedgerCategory.RunningCosts)));
        for (var day = 0; day < 1500; day++)
        {
            kit.Days(1);
            Assert.False(kit.Vehicles.StateAt(kit.Slot(bus)).Has(RoadVehicleBits.BrokenDown));
        }
    }

    [Fact]
    public void RailwayConstructionAndTrainOperationsUseTheirOwnDifficultyRules()
    {
        var options = new DifficultySettings(ConstructionCostsPercent: 200, RunningCostsPercent: 150, Breakdowns: false);
        var (kit, west, east, depot) = TrainMovementTests.Corridor(new FinanceSettings(Difficulty: options));
        var (standard, _, _, standardDepot) = TrainMovementTests.Corridor();
        Assert.Equal(2 * (1_000_000_000 - standard.State.Player.Balance), 1_000_000_000 - kit.State.Player.Balance);

        long beforePurchase = kit.State.Player.Balance;
        long beforeStandardPurchase = standard.State.Player.Balance;
        var id = kit.Train(depot);
        standard.Train(standardDepot);
        Assert.Equal(beforeStandardPurchase - standard.State.Player.Balance, beforePurchase - kit.State.Player.Balance);

        var line = kit.Line([west, east], id);
        var train = kit.Trains.Find(id)!;
        kit.Ok(new SetTrainServiceIntervalCommand(Company.PlayerId, id, 0));
        long annual = train.Parts.Sum(part => kit.Trains.ModelOf(part).RunningCostPerYear);
        kit.Ticks(GameClock.TicksPerDay);
        Assert.Equal(-(annual * 150 / 100 / 365), train.ProfitThisYear);
        Assert.Equal(train.ProfitThisYear, kit.Trains.Lines.CurrentYear(line).Profit);
        Assert.Equal(train.ProfitThisYear, kit.State.Player.Ledger!.Month(0, Ledger.Slot(LedgerCategory.RunningCosts)));

        for (var day = 0; day < 1500; day++)
        {
            for (var tick = 0; tick < GameClock.TicksPerDay; tick++)
            {
                kit.Simulation.Tick(false);
            }

            Assert.False(train.IsBrokenDown);
        }
    }

    [Fact]
    public void ConstructionPreviewMatchesTheChargeAndUndoRestoresIt()
    {
        var kit = FinanceKit.Flat(new FinanceSettings(Inflation: true, Difficulty: new DifficultySettings(ConstructionCostsPercent: 150)));
        kit.EndMonths(2);
        var command = new BuildRoadCommand(Company.PlayerId, "paved", 4, 4, 14, 4);
        var state = kit.State;
        Assert.True(command.Preview(state, state.Planner, state.Plan).Succeeded);
        var preview = state.Plan.Cost;
        var before = kit.Player().Balance;
        Assert.True(kit.Run(command).Succeeded);
        Assert.Equal(before - preview, kit.Player().Balance);
        Assert.True(kit.Run(new UndoConstructionCommand(Company.PlayerId)).Succeeded);
        Assert.Equal(before, kit.Player().Balance);
    }

    [Theory]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":2,"percentChoices":[100]}""")]
    [InlineData("""{"version":1,"percentChoices":null}""")]
    [InlineData("""{"version":1,"percentChoices":[200,100]}""")]
    [InlineData("""{"version":1,"percentChoices":[100],"typo":0}""")]
    public void DifficultyDataRejectsInvalidDocuments(string json)
    {
        var error = Assert.Throws<InvalidDataException>(() => DifficultySettings.ParseChoices(json));
        Assert.Contains("difficulty.json", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"Unknown":1}""")]
    public void APartialOrUnknownRecordedDifficultyIsRejected(string json)
    {
        Assert.Throws<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<DifficultySettings>(json));
    }

    [Fact]
    public void CustomDailyChargesAllocateNothing()
    {
        var kit = FinanceKit.Flat(new FinanceSettings(Difficulty: new DifficultySettings(RunningCostsPercent: 150)));
        var finance = kit.Finance();
        finance.RunningCosts.Register(Company.PlayerId, 3650, 10000);
        var date = kit.Simulation.Date;
        AllocationAssert.NoSteadyStateAllocations(() => finance.AdvanceDay(date), 100, "custom difficulty daily running costs");
    }
}
