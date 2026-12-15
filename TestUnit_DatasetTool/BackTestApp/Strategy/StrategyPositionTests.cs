using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;
using O = BacktestApp.Strategy.StrategyAttemptOutcome;
using TK = BacktestApp.Strategy.StrategyTransitionKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyPositionTests
{
    private static StrategyPositionPlan Market(StrategyDirection direction, StrategyTerm stop, decimal rr = 2) =>
        new(direction, StrategyEntryKind.MarketNextOpen, null, stop, null, RiskReward: rr);

    private static StrategyRunner Execute(PriceActionCandle[] bars, StrategyPositionPlan plan, StrategyCondition? trigger = null) =>
        Run(bars, StrategyDocument.New("Exécution") with
        {
            Steps = [When("Signal", trigger ?? CloseAbove(100))], Position = plan
        }, []);

    // Validation at the close of bar 1 (Close 101, Low 98.75); market entry at the open of bar 2 = 101.
    private static PriceActionCandle[] Then(params PriceActionCandle[] after) =>
        [Bar(0, 99, 99.25m, 98.75m, 99), Bar(1, 99, 101.25m, 98.75m, 101), .. after];

    [Fact]
    public void MarketLong_EntersAtTheNextOpen_AndReachesItsTakeProfitAtTwoR()
    {
        var runner = Execute(Then(Bar(2, 101, 102.25m, 100.5m, 102), Bar(3, 102, 106.25m, 101.5m, 106)),
            Market(StrategyDirection.Long, P(Low)));
        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(O.TakeProfit, attempt.Outcome);
        var position = attempt.Position!;
        Assert.Equal(101m, position.EntryPrice);
        Assert.Equal(T0 + 2 * Minute, position.FilledAtNanoseconds);
        Assert.Equal(98.75m, position.StopLoss);
        Assert.Equal(105.5m, position.TakeProfit);
        Assert.Equal(2m, position.RiskReward);
        Assert.Equal(105.5m, position.ExitPrice);
        Assert.Equal(90m, position.ProfitAndLoss); // 18 ticks × 5 $
        Assert.Equal([TK.EntryPlaced, TK.EntryFilled, TK.Exited],
            attempt.Transitions.Where(t => t.Kind is TK.EntryPlaced or TK.EntryFilled or TK.Exited).Select(t => t.Kind));
    }

    [Fact]
    public void StopLoss_SameBarAmbiguity_AndShortPositions_UseTheTradingEngineRules()
    {
        var stop = Execute(Then(Bar(2, 101, 101.5m, 98.5m, 99)), Market(StrategyDirection.Long, P(Low)) with { Quantity = 2 });
        var position = Assert.Single(stop.Attempts).Position!;
        Assert.Equal(O.StopLoss, stop.Attempts[0].Outcome);
        Assert.Equal(-90m, position.ProfitAndLoss); // −9 ticks × 5 $ × 2

        var both = Execute(Then(Bar(2, 101, 106, 98, 100)), Market(StrategyDirection.Long, P(Low)));
        Assert.Equal(O.Ambiguous, Assert.Single(both.Attempts).Outcome);
        Assert.Null(both.Attempts[0].Position!.ProfitAndLoss);

        // Short: stop at High(N) = 101.25, entry 101, take profit 101 − 2 × 0.25 = 100.5.
        var shortRunner = Execute(Then(Bar(2, 101, 101, 100.25m, 100.5m)), Market(StrategyDirection.Short, P(High)));
        Assert.Equal(O.TakeProfit, Assert.Single(shortRunner.Attempts).Outcome);
        Assert.Equal(100.5m, shortRunner.Attempts[0].Position!.ExitPrice);
        Assert.Equal(10m, shortRunner.Attempts[0].Position!.ProfitAndLoss);
    }

    [Fact]
    public void InvalidParameters_RejectThePosition_WithoutGuessing()
    {
        var wrongSide = Execute(Then(Bar(2, 101, 102, 100, 101.5m)), Market(StrategyDirection.Long, P(High)));
        var rejected = Assert.Single(wrongSide.Attempts);
        Assert.Equal(O.Rejected, rejected.Outcome);
        Assert.Contains("mauvais côté", rejected.Reason);

        var minimum = Execute(Then(Bar(2, 101, 102, 100, 101.5m)), Market(StrategyDirection.Long, P(Low)) with { MinimumRiskReward = 3 });
        Assert.Contains("RR inférieur", Assert.Single(minimum.Attempts).Reason);

        var unavailable = Execute(Then(Bar(2, 101, 102, 100, 101.5m)), Market(StrategyDirection.Long, P(Low, 40)));
        Assert.Contains("Stop loss indisponible", Assert.Single(unavailable.Attempts).Reason);

        // Gap through the stop loss at the next open.
        var gap = Execute(Then(Bar(2, 98, 99, 97, 98.5m)), Market(StrategyDirection.Long, P(Low)));
        Assert.Contains("mauvais côté", Assert.Single(gap.Attempts).Reason);
    }

    [Fact]
    public void LimitOrders_WaitForTheirPrice_OrExpire()
    {
        var plan = new StrategyPositionPlan(StrategyDirection.Long, StrategyEntryKind.Limit, StrategyTerm.Const(100),
            StrategyTerm.Const(99), StrategyTerm.Const(103));
        var bars = Then(Bar(2, 101, 101.75m, 100.75m, 101.5m), Bar(3, 101.5m, 101.5m, 99.95m, 100.2m), Bar(4, 100.2m, 103.75m, 100, 103.5m));
        var attempt = Assert.Single(Execute(bars, plan).Attempts);
        Assert.Equal(O.TakeProfit, attempt.Outcome);
        Assert.Equal(100m, attempt.Position!.EntryPrice);
        Assert.Equal(T0 + 3 * Minute, attempt.Position.FilledAtNanoseconds);
        Assert.Equal(60m, attempt.Position.ProfitAndLoss);
        Assert.Equal(3m, attempt.Position.RiskReward);

        var expired = Assert.Single(Execute(bars, plan with { LimitExpiryBars = 1 }).Attempts);
        Assert.Equal(O.Rejected, expired.Outcome);
        Assert.Equal(StrategyPositionStatus.NotFilled, expired.Position!.Status);

        var atMarket = plan with { EntryPrice = StrategyTerm.Const(101) };
        Assert.Contains("égal au prix courant", Assert.Single(Execute(bars, atMarket).Attempts).Reason);
    }

    [Fact]
    public void OneAttemptAtATime_TheOpenPositionBlocksNewAttempts_AndRewindRestoresIt()
    {
        // Signal true on bars 1, 3, 5 and 6 (re-armed by bars 2 and 4); the position opened at bar 2 closes at bar 6.
        var bars = Then(Bar(2, 101, 101.75m, 99.25m, 99.5m), Bar(3, 99.5m, 101.5m, 99.25m, 101), Bar(4, 101, 101.5m, 99.5m, 99.75m),
            Bar(5, 99.75m, 101.5m, 99.5m, 101.25m), Bar(6, 101.25m, 106, 101, 105.75m), Bar(7, 105.75m, 106, 99.5m, 101));
        var strategy = StrategyDocument.New("Exécution") with
        {
            Steps = [When("Signal", CloseAbove(100))], Position = Market(StrategyDirection.Long, P(Low))
        };
        var full = Run(bars, strategy, []);
        Assert.True(full.Attempts.Count == 2, string.Join(" | ", full.Attempts.Select(a => $"{a.Outcome} {a.StartedAtNanoseconds} {a.Position?.Status} {a.Position?.ExitPrice} {a.Reason}")));
        Assert.Equal(O.TakeProfit, full.Attempts[0].Outcome);
        Assert.Equal(T0 + 7 * Minute - 1, full.Attempts[0].Position!.ExitedAtNanoseconds);
        Assert.Equal(2, full.Attempts.Count);
        // Re-armed by bar 4 (false) but blocked by the open position: starts at bar 6 once it is closed.
        Assert.Equal(T0 + 7 * Minute - 1, full.Attempts[1].StartedAtNanoseconds);
        Assert.Equal(O.StopLoss, full.Attempts[1].Outcome);

        var runner = Run(bars, strategy, []);
        runner.Rewind(4);
        Assert.Equal(StrategyPositionStatus.Open, Assert.Single(runner.Attempts).Position!.Status);
        foreach (var bar in bars.Skip(4)) runner.Append(bar);
        Assert.Equal(JsonSerializer.Serialize(full.Attempts), JsonSerializer.Serialize(runner.Attempts));
    }

    [Fact]
    public void PositionPlans_AreDiagnosed_DuplicatedAndSaved()
    {
        var presets = new PatternPresetLibrary();
        var patterns = new Dictionary<Guid, PatternDocument>();
        var step = When("Signal", CloseAbove(100));
        var strategy = StrategyDocument.New("Plan") with { Steps = [step], Position = Market(StrategyDirection.Long, P(Low)) };
        Assert.Empty(strategy.Diagnose(patterns, presets));
        string[] Problems(StrategyPositionPlan plan) => (strategy with { Position = plan }).Diagnose(patterns, presets)
            .Select(d => d.Message).ToArray();
        Assert.Contains(Problems(strategy.Position! with { Quantity = 0 }), m => m.Contains("quantité"));
        Assert.Contains(Problems(strategy.Position! with { RiskReward = null }), m => m.Contains("take profit ou un RR"));
        Assert.Contains(Problems(strategy.Position! with { TakeProfit = StrategyTerm.Const(1) }), m => m.Contains("pas les deux"));
        Assert.Contains(Problems(strategy.Position! with { Entry = StrategyEntryKind.Limit }), m => m.Contains("prix de l'ordre limite"));
        Assert.Contains(Problems(strategy.Position! with { StopLoss = StrategyTerm.Now() }), m => m.Contains("un prix est attendu"));
        Assert.Contains(Problems(strategy.Position! with { StopLoss = StrategyTerm.StepTime(Guid.NewGuid()) }), m => m.Contains("Stop loss"));

        var linked = strategy with
        {
            Position = strategy.Position! with { StopLoss = StrategyTerm.Binary(StrategyTermKind.Subtract, P(Low),
                StrategyTerm.OccurrenceField(StrategyTerm.FromStep(step.Id, Guid.Empty), StrategyObjectField.BarTime)) }
        };
        Assert.True(linked.PositionRefers(step.Id));
        var copy = linked.Duplicate("Copie");
        Assert.True(copy.PositionRefers(copy.Steps[0].Id));
        Assert.False(copy.PositionRefers(step.Id));

        string root = Path.Combine(Path.GetTempPath(), "strategy-plan-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StrategyDefinitionStore(root);
            store.Save(strategy);
            Assert.Equal(JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options),
                JsonSerializer.Serialize(Assert.Single(store.LoadAll()), StrategyDefinitionStore.Options));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
