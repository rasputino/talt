using Talt.Core.Content;
using Talt.Core.Finance;
using Talt.Core.Saves;

namespace Talt.Core.Scenarios;

public sealed partial class CompanyGoals
{
    /// <summary>GOAL v1, restored after the town registry and player ledger.</summary>
    internal void WriteState(SaveWriter w)
    {
        w.WriteULong(_catalogFingerprint);
        w.WriteInt(_rating.ProfitTarget);
        w.WriteInt(_rating.ProfitPoints);
        w.WriteInt(_rating.ServiceTarget);
        w.WriteInt(_rating.ServicePoints);
        if (Scenario is { } definition)
        {
            w.WriteInt((int)definition.Kind);
            w.WriteString(definition.CargoId);
            w.WriteInt(definition.Target);
            w.WriteInt(definition.DeadlineYear);
        }

        w.WriteInt((int)Status);
        w.WriteLong(Progress);
        w.WriteLong(Required);
        w.WriteBool(_practiceAtClose);
        w.WriteArray(_arrivals);
        w.WriteInt(RatingCount);
        foreach (var r in _ratings)
        {
            w.WriteInt(r.Year);
            w.WriteLong(r.OperatingProfit);
            w.WriteLong(r.DeliveredUnits);
            w.WriteInt(r.ProfitPoints);
            w.WriteInt(r.ServicePoints);
            w.WriteBool(r.Practice);
        }
    }

    internal void ReadState(SaveReader reader)
    {
        _catalogFingerprint = reader.ReadULong();
        _rating = new RatingRules(reader.ReadInt(1, int.MaxValue), reader.ReadInt(1, 10_000),
            reader.ReadInt(1, int.MaxValue), reader.ReadInt(1, 10_000));
        if (Scenario is { } definition)
        {
            var kind = (GoalKind)reader.ReadInt(0, (int)GoalKind.TownArrivals);
            var cargo = reader.ReadRequiredString();
            var target = reader.ReadInt(1, int.MaxValue);
            var deadline = reader.ReadInt(definition.StartYear, 9998);
            var index = _content.CargoIndex(cargo);
            if (index < 0 || (kind == GoalKind.TownArrivals && _content.Cargo(index).Category != CargoCategory.Passenger))
            {
                throw reader.Fail("invalid goal cargo");
            }

            if (kind != definition.Kind || cargo != definition.CargoId || target != definition.Target || deadline != definition.DeadlineYear)
            {
                Configure(definition with { Kind = kind, CargoId = cargo, Target = target, DeadlineYear = deadline });
            }
        }

        Status = (GoalStatus)reader.ReadInt(0, (int)GoalStatus.Failed);
        Progress = reader.ReadLong();
        Required = reader.ReadLong();
        _practiceAtClose = reader.ReadBool();
        if (Progress < 0 || Progress > Money.Limit || Required < 0
            || (_practiceAtClose && (!_player.HasInfiniteMoney || Status == GoalStatus.Active))
            || (Scenario is null && (Status != GoalStatus.Active || Progress != 0 || Required != 0))
            || (Scenario?.Kind == GoalKind.Cargo && Required != Scenario.Target)
            || (Scenario?.Kind == GoalKind.TownArrivals && (Required > _towns.Count || Progress > Required))
            || (Status == GoalStatus.Succeeded && (Progress < Required || Required == 0
                || (Scenario!.Kind == GoalKind.TownArrivals && Required < 2)))
            || (Status == GoalStatus.Failed && Progress >= Required && Required > 0))
        {
            throw reader.Fail("invalid goal progress");
        }

        reader.ReadInto<ulong>(_arrivals);
        if (_arrivals.Length > 0 && _towns.Count % 64 != 0)
        {
            var mask = ulong.MaxValue << (_towns.Count % 64);
            for (var i = _wordsPerRow - 1; i < _arrivals.Length; i += _wordsPerRow)
            {
                if ((_arrivals[i] & mask) != 0)
                {
                    throw reader.Fail("goal arrival from a town outside the map");
                }
            }
        }

        _ratings.Clear();
        var ledger = _player.Ledger!;
        var count = reader.ReadInt(0, ledger.YearCount - 1);
        for (var i = 0; i < count; i++)
        {
            var year = reader.ReadInt(i == 0 ? ledger.YearNumber(ledger.YearCount - 1) : _ratings[^1].Year + 1, ledger.YearNumber(0) - 1);
            var profit = reader.ReadLong();
            var volume = reader.ReadLong();
            if (profit is < -Money.Limit or > Money.Limit || volume is < 0 or > Money.Limit)
            {
                throw reader.Fail("out-of-range annual performance totals");
            }

            var profitPoints = reader.ReadInt(0, _rating.ProfitPoints);
            var servicePoints = reader.ReadInt(0, _rating.ServicePoints);
            var practice = reader.ReadBool();
            if ((practice && !_player.HasInfiniteMoney) || (!practice && i > 0 && _ratings[^1].Practice)
                || profitPoints != Points(profit, _rating.ProfitTarget, _rating.ProfitPoints)
                || servicePoints != Points(volume, _rating.ServiceTarget, _rating.ServicePoints))
            {
                throw reader.Fail("invalid points or practice status in annual rating");
            }

            _ratings.Add(new AnnualRating(year, profit, volume, profitPoints, servicePoints, practice));
        }
    }
}
