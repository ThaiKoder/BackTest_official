using BacktestApp.Strategy;
using O = BacktestApp.Strategy.StrategyAttemptOutcome;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyStatisticsTests
{
    private static readonly StrategyDocument Strategy = StrategyDocument.New("Stats") with
    {
        Steps = [StrategyStep.New("Séance"), StrategyStep.New("Détection"), StrategyStep.New("Retour")]
    };

    private static StrategyAttempt Attempt(int number, int validated, O outcome, string? reason = null,
        decimal? pnl = null, long exit = 0, decimal entry = 100, decimal stop = 99, decimal target = 102)
    {
        var bindings = Strategy.Steps.Take(validated).Select(s => new StrategyStepBinding(s.Id, number)).ToArray();
        var position = pnl == null && outcome is not (O.TakeProfit or O.StopLoss or O.Ambiguous) ? null
            : new StrategyPosition(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, 1, stop, target, null, null, 0, 0,
                StrategyPositionStatus.Closed, entry, 0, null, exit, null, pnl);
        return new(number, number, number, [.. bindings], [], outcome, null, reason, null, position);
    }

    [Fact]
    public void CountsTheFourMainResults_TheFunnel_AndTheFailureReasons()
    {
        StrategyAttempt[] attempts =
        [
            Attempt(1, 1, O.Invalidated, "Prix sorti de la zone"),
            Attempt(2, 1, O.Expired, "Délai dépassé"),
            Attempt(3, 2, O.Invalidated, "Prix sorti de la zone"),
            Attempt(4, 3, O.TakeProfit, pnl: 100, exit: 4),
            Attempt(5, 3, O.StopLoss, pnl: -50, exit: 5),
            Attempt(6, 3, O.Ambiguous),
            Attempt(7, 3, O.Rejected, "RR inférieur au minimum 2."),
            Attempt(8, 2, O.Active)
        ];
        var stats = StrategyStatistics.From(Strategy, attempts);
        Assert.Equal(8, stats.Attempts);
        Assert.Equal(3, stats.Invalid);
        Assert.Equal(4, stats.AllStepsValidated);
        Assert.Equal((1, 1, 1, 1, 1), (stats.TakeProfit, stats.StopLoss, stats.Ambiguous, stats.Rejected, stats.InProgress));

        Assert.Equal([8, 8, 6], stats.Steps.Select(s => s.Reached));
        Assert.Equal([8, 6, 4], stats.Steps.Select(s => s.Validated));
        Assert.Equal([0, 1, 1], stats.Steps.Select(s => s.Invalidated));
        Assert.Equal([0, 1, 0], stats.Steps.Select(s => s.Expired));
        Assert.Equal(100.0 * 4 / 6, stats.Steps[2].ValidationRate!.Value, 6);

        Assert.Equal(("Prix sorti de la zone", 2), stats.FailureReasons[0]);
        Assert.Equal(3, stats.FailureReasons.Count);
    }

    [Fact]
    public void FinancialResults_UseClosedPositionsInExitOrder()
    {
        StrategyAttempt[] attempts =
        [
            Attempt(1, 3, O.TakeProfit, pnl: 100, exit: 1),
            Attempt(2, 3, O.StopLoss, pnl: -50, exit: 3),
            Attempt(3, 3, O.StopLoss, pnl: -50, exit: 2),
            Attempt(4, 3, O.TakeProfit, pnl: 150, exit: 4, target: 103),
            Attempt(5, 3, O.Ambiguous)
        ];
        var money = StrategyStatistics.From(Strategy, attempts).Financial;
        Assert.Equal(4, money.Trades);
        Assert.Equal((2, 2), (money.Wins, money.Losses));
        Assert.Equal(50.0, money.WinRate);
        Assert.Equal(250m, money.GrossProfit);
        Assert.Equal(-100m, money.GrossLoss);
        Assert.Equal(150m, money.Net);
        Assert.Equal(2.5m, money.ProfitFactor);
        Assert.Equal(37.5m, money.Expectancy);
        Assert.Equal(100m, money.MaxDrawdown); // +100, −50, −50 → peak 100, trough 0
        Assert.Equal(2.25m, money.AverageRiskReward);

        var empty = StrategyStatistics.From(Strategy, []);
        Assert.Equal(0, empty.Attempts);
        Assert.Null(empty.Financial.WinRate);
        Assert.Null(empty.Financial.ProfitFactor);
        Assert.Null(empty.Steps[0].ValidationRate);
    }
}
