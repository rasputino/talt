using Talt.Core.Construction;
using Talt.Core.Determinism;
using Talt.Core.Finance;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Towns;

namespace Talt.Core.Scenarios;

/// <summary>The first terminal assessment closes an objective permanently.</summary>
public enum GoalStatus { Active, Succeeded, Failed }

/// <summary>Operating results for one completed calendar year, with eligibility at assessment time.</summary>
public readonly record struct AnnualRating(int Year, long OperatingProfit, long DeliveredUnits,
    int ProfitPoints, int ServicePoints, bool Practice);

/// <summary>Evaluates original objectives monthly and records annual assessments for the player.</summary>
public sealed partial class CompanyGoals : IStateHashable
{
    private readonly Company _player;
    private readonly TownRegistry _towns;
    private readonly Talt.Core.Content.GameContent _content;
    private int _cargo;
    private int _wordsPerRow;
    private ulong[] _arrivals = [];
    private RatingRules _rating;
    private ulong _catalogFingerprint;
    private readonly List<AnnualRating> _ratings = new(32);
    private bool _practiceAtClose;
    private readonly bool _sandbox;

    internal CompanyGoals(GameSimulation game)
    {
        _player = game.Construction!.Player;
        _towns = game.Towns!;
        _content = game.Content;
        // Recordings and saves before feature 020 can use the no-bankruptcy Sandbox with finite money.
        _sandbox = game.Settings.EffectiveFinance.Sandbox;
        var catalog = ScenarioCatalog.Default;
        _rating = catalog.Rating;
        _catalogFingerprint = catalog.Fingerprint;
        if (game.Settings.ScenarioId is { } id)
        {
            // A previously saved map and difficulty can differ from the current catalog.
            var settings = game.Settings;
            Configure(catalog.Find(id) with { Map = settings.Map!, StartYear = settings.StartYear,
                TownSize = settings.EffectiveTowns.Size, Difficulty = settings.EffectiveFinance.EffectiveDifficulty,
                Inflation = settings.EffectiveFinance.Inflation });
        }
    }

    private void Configure(ScenarioDefinition definition)
    {
        Scenario = definition;
        _cargo = _content.CargoIndex(definition.CargoId);
        if (_cargo < 0)
        {
            throw new ArgumentException($"Scenario '{Scenario.Id}' requires cargo '{Scenario.CargoId}'.");
        }

        // Town ids are stable for the entire game. Allocate pairs only for this authored scenario.
        // Population can change between delivery and assessment, so preserve both endpoints.
        if (definition.Kind == GoalKind.TownArrivals)
        {
            _wordsPerRow = (_towns.Count + 63) / 64;
            var words = (long)_towns.Count * _wordsPerRow;
            // Bound the monthly pair table to one save block even when opening an untrusted map.
            if (words > Talt.Core.Saves.SaveBuffer.SegmentSize / sizeof(ulong))
            {
                throw new ArgumentException("This scenario has too many towns for a monthly passenger goal.");
            }

            _arrivals = new ulong[(int)words];
            EvaluateArrivals();
        }
        else
        {
            _arrivals = [];
            _wordsPerRow = 0;
            Required = definition.Target;
        }
    }

    public ScenarioDefinition? Scenario { get; private set; }

    internal bool CatalogChanged => _catalogFingerprint != ScenarioCatalog.Default.Fingerprint;
    public GoalStatus Status { get; private set; }
    public long Progress { get; private set; }
    public long Required { get; private set; }
    public bool Practice => Status == GoalStatus.Active ? PracticeCompany : _practiceAtClose;

    /// <summary>Sandbox games and companies that used infinite money only earn practice results.</summary>
    public bool PracticeCompany => _sandbox || _player.HasInfiniteMoney;
    public int RatingCount => _ratings.Count;
    public AnnualRating? LatestRating => _ratings.Count == 0 ? null : _ratings[^1];

    /// <summary>Returns a completed assessment in chronological order (oldest first).</summary>
    public AnnualRating RatingAt(int index) => _ratings[index];

    internal void Observe(in CargoDelivery delivery)
    {
        if (Status != GoalStatus.Active || _arrivals.Length == 0 || delivery.CompanyId != _player.Id
            || delivery.ConsumerKind != DeliveryConsumer.Town || delivery.Cargo != _cargo || delivery.Amount <= 0
            || delivery.ConsumerId == delivery.SourceTown || (uint)delivery.ConsumerId >= (uint)_towns.Count
            || (uint)delivery.SourceTown >= (uint)_towns.Count)
        {
            return;
        }

        _arrivals[(delivery.ConsumerId * _wordsPerRow) + (delivery.SourceTown >> 6)] |= 1UL << (delivery.SourceTown & 63);
    }

    /// <summary>Called after finance rotates the ledger. The new January closes the previous December.</summary>
    internal void CloseMonth(GameDate newMonth)
    {
        if (Scenario is null || Status != GoalStatus.Active)
        {
            return;
        }

        if (Scenario.Kind == GoalKind.Cargo)
        {
            Progress = Money.Add(Progress, _player.Ledger!.MonthDelivered(1, _cargo));
        }
        else
        {
            EvaluateArrivals();
            Array.Clear(_arrivals);
        }

        if (Progress >= Required && Required > 0 && (Scenario.Kind != GoalKind.TownArrivals || Required >= 2))
        {
            Status = GoalStatus.Succeeded;
        }
        else if (newMonth.Year > Scenario.DeadlineYear)
        {
            Status = GoalStatus.Failed;
        }

        if (Status != GoalStatus.Active)
        {
            _practiceAtClose = PracticeCompany;
        }
    }

    private void EvaluateArrivals()
    {
        Required = 0;
        Progress = 0;
        for (var dest = 0; dest < _towns.Count; dest++)
        {
            if (_towns.PopulationOf(dest) <= Scenario!.Target)
            {
                continue;
            }

            Required++;
            for (var word = 0; word < _wordsPerRow; word++)
            {
                var sources = _arrivals[(dest * _wordsPerRow) + word];
                var reached = false;
                while (sources != 0)
                {
                    var source = (word * 64) + System.Numerics.BitOperations.TrailingZeroCount(sources);
                    if (_towns.PopulationOf(source) > Scenario.Target)
                    {
                        reached = true;
                        break;
                    }

                    sources &= sources - 1;
                }

                if (reached)
                {
                    Progress++;
                    break;
                }
            }
        }
    }

    internal void CloseYear()
    {
        var ledger = _player.Ledger!;
        var year = ledger.YearNumber(1);
        if (year == 0 || (_ratings.Count > 0 && _ratings[^1].Year >= year))
        {
            return;
        }

        var profit = Money.Add(ledger.Year(1, Ledger.Slot(LedgerCategory.RunningCosts)),
            ledger.Year(1, Ledger.Slot(LedgerCategory.PropertyMaintenance)));
        long volume = 0;
        for (var slot = Ledger.FixedSlots; slot < ledger.SlotCount; slot++)
        {
            profit = Money.Add(profit, ledger.Year(1, slot));
            volume = Money.Add(volume, ledger.YearDelivered(1, slot - Ledger.FixedSlots));
        }

        var rules = _rating;
        _ratings.Add(new AnnualRating(year, profit, volume, Points(profit, rules.ProfitTarget, rules.ProfitPoints),
            Points(volume, rules.ServiceTarget, rules.ServicePoints), PracticeCompany));
    }

    private static int Points(long value, int target, int maximum) => (int)(Math.Clamp(value, 0, target) * maximum / target);

    public void AppendTo(StateHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        if (Scenario is { } definition)
        {
            hasher.Append(definition.Id);
            hasher.Append((int)definition.Kind);
            hasher.Append(definition.CargoId);
            hasher.Append(definition.Target);
            hasher.Append(definition.DeadlineYear);
            hasher.Append((int)Status);
            hasher.Append(Progress);
            hasher.Append(Required);
            hasher.Append(_practiceAtClose ? 1 : 0);
            hasher.Append<ulong>(_arrivals);
        }

        // Default, inactive free games keep the fingerprints of their previous saves.
        if (Scenario is not null || _ratings.Count > 0 || _rating != ScenarioCatalog.Default.Rating)
        {
            hasher.Append(_rating.ProfitTarget);
            hasher.Append(_rating.ProfitPoints);
            hasher.Append(_rating.ServiceTarget);
            hasher.Append(_rating.ServicePoints);
        }

        foreach (var rating in _ratings)
        {
            hasher.Append(rating.Year);
            hasher.Append(rating.OperatingProfit);
            hasher.Append(rating.DeliveredUnits);
            hasher.Append(rating.ProfitPoints);
            hasher.Append(rating.ServicePoints);
            hasher.Append(rating.Practice ? 1 : 0);
        }
    }
}
