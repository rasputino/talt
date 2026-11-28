using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Talt.Core.Construction;
using Talt.Core.Determinism;

namespace Talt.Core.Finance;

/// <summary>Immutable difficulty for the current game. Percentages scale the corresponding base rules.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DifficultySettings(
    [property: JsonRequired] int StartingMoneyPercent = 100,
    [property: JsonRequired] int MaximumLoanPercent = 100,
    [property: JsonRequired] int InterestPercent = 100,
    [property: JsonRequired] int RunningCostsPercent = 100,
    [property: JsonRequired] int ConstructionCostsPercent = 100,
    [property: JsonRequired] int TownGrowthPercent = 100,
    [property: JsonRequired] bool Breakdowns = true,
    [property: JsonRequired] bool IndustryChanges = true)
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record ChoiceDocument(
        [property: JsonPropertyName("version"), JsonRequired] int Version,
        [property: JsonPropertyName("percentChoices"), JsonRequired] int[] PercentChoices);

    public static DifficultySettings Default { get; } = new();

    /// <summary>Available new-game choices, read from the shipped balancing data.</summary>
    public static IReadOnlyList<int> PercentChoices { get; } = LoadChoices();

    /// <summary>Reject values outside the supported arithmetic range, including corrupt saves.</summary>
    public void Validate()
    {
        Check(StartingMoneyPercent, nameof(StartingMoneyPercent));
        Check(MaximumLoanPercent, nameof(MaximumLoanPercent));
        Check(InterestPercent, nameof(InterestPercent));
        Check(RunningCostsPercent, nameof(RunningCostsPercent));
        Check(ConstructionCostsPercent, nameof(ConstructionCostsPercent));
        Check(TownGrowthPercent, nameof(TownGrowthPercent));
    }

    /// <summary>Cash available at the founding of a company, before any starting loan.</summary>
    public long StartingCapital(ConstructionRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return Scale(rules.StartingBalance, StartingMoneyPercent);
    }

    /// <summary>Credit available at the starting price level, rounded down to a whole loan step.</summary>
    public long InitialMaximumLoan(FinanceRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return MaximumLoanAt(rules, PaymentCalculator.LevelOne, rules.LoanStep);
    }

    /// <summary>Annual interest rate in parts per thousand, after applying difficulty.</summary>
    public int AnnualInterestPerMille(FinanceRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return (int)Scale(rules.InterestPerMille, InterestPercent);
    }

    internal long MaximumLoanAt(FinanceRules rules, long costLevel, long step)
    {
        var principal = Scale(rules.MaxLoan, MaximumLoanPercent);
        var inflated = costLevel == PaymentCalculator.LevelOne ? principal : Money.MulDiv(principal, costLevel, PaymentCalculator.LevelOne);
        return inflated / step * step;
    }

    internal static long Scale(long amount, int percent) => percent == 100 ? amount : Money.MulDiv(amount, percent, 100);

    internal void AppendTo(StateHasher hasher)
    {
        hasher.Append(StartingMoneyPercent);
        hasher.Append(MaximumLoanPercent);
        hasher.Append(InterestPercent);
        hasher.Append(RunningCostsPercent);
        hasher.Append(ConstructionCostsPercent);
        hasher.Append(TownGrowthPercent);
        hasher.Append(Breakdowns ? 1 : 0);
        hasher.Append(IndustryChanges ? 1 : 0);
    }

    private static void Check(int value, string name)
    {
        if (value is <= 0 or > 1000)
        {
            throw new ArgumentException($"Difficulty {name} must be between 1 and 1000 percent.");
        }
    }

    private static ReadOnlyCollection<int> LoadChoices()
    {
        using var stream = typeof(DifficultySettings).Assembly.GetManifestResourceStream("Talt.Core.Finance.Data.difficulty.json")
            ?? throw new InvalidDataException("Missing difficulty.json.");
        using var reader = new StreamReader(stream);
        return ParseChoices(reader.ReadToEnd());
    }

    internal static ReadOnlyCollection<int> ParseChoices(string json)
    {
        ChoiceDocument document;
        try
        {
            document = JsonSerializer.Deserialize<ChoiceDocument>(json) ?? throw new JsonException("Expected an object.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"difficulty.json: {error.Message}", error);
        }

        if (document.Version != 1)
        {
            throw new InvalidDataException("difficulty.json: unsupported version.");
        }

        var choices = document.PercentChoices;
        if (choices is null || !choices.Contains(100) || !choices.SequenceEqual(choices.Distinct().Order()))
        {
            throw new InvalidDataException("difficulty.json: percentChoices must be strictly increasing and include 100.");
        }

        foreach (var choice in choices)
        {
            if (choice is <= 0 or > 1000)
            {
                throw new InvalidDataException("difficulty.json: percentChoices must be between 1 and 1000.");
            }
        }

        return Array.AsReadOnly(choices);
    }
}
