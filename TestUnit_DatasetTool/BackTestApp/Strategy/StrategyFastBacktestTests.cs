using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyFastBacktestTests
{
    // Deterministic random walk in NQ ticks, long enough to cross the 500-bar warm-up.
    private static PriceActionCandle[] Walk(int count, int seed)
    {
        var random = new Random(seed);
        var bars = new PriceActionCandle[count];
        decimal close = 100;
        for (int i = 0; i < count; i++)
        {
            decimal open = close;
            close = open + random.Next(-8, 9) * 0.25m;
            decimal high = Math.Max(open, close) + random.Next(0, 5) * 0.25m;
            decimal low = Math.Min(open, close) - random.Next(0, 5) * 0.25m;
            bars[i] = Bar(i, open, high, low, close);
        }
        return bars;
    }

    // Bullish detection, return into its zone, long at the next open with the stop under N and 2R.
    private static (StrategyDocument Strategy, Dictionary<Guid, PatternDocument> Patterns) Strategy()
    {
        var pattern = Bullish();
        var detection = StrategyStep.New("Détection") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var back = When("Retour", Cmp(P(Low), "<=", StrategyTerm.Object(StrategyTerm.FromStep(detection.Id, pattern.Sequence.Id),
            pattern.Rectangles[0].Id, StrategyObjectField.Top))) with { Invalidation = Cmp(P(Close), "<", P(Low, 1)) };
        var strategy = StrategyDocument.New("Rapide") with
        {
            Steps = [detection, back],
            Position = new(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, null, P(Low), null, RiskReward: 2)
        };
        return (strategy, new() { [pattern.Sequence.Id] = pattern });
    }

    [Fact]
    public void FastBacktest_GivesExactlyTheAttemptsOfTheVisualBacktest()
    {
        var bars = Walk(1500, 7);
        var (strategy, patterns) = Strategy();
        StrategyRunner Factory(long duration, long from) => new(strategy, patterns, new PatternPresetLibrary(),
            FuturesInstrument.Nq, duration) { EvaluateFromNanoseconds = from };
        const int cursor = 700;

        // Visual: started under the Replay cursor, then advanced one bar at a time.
        var visual = StrategyReplaySession.Start(Factory, new(bars.Take(cursor).ToArray(), Minute));
        for (int visible = cursor + 1; visible <= bars.Length; visible++) visual.Sync(bars.Take(visible).ToArray());

        // Fast: every bar at once, evaluated from the same instant.
        var fast = StrategyFastBacktest.Run(Factory(Minute, bars[cursor].TimestampNanoseconds), bars);

        Assert.Equal(bars.Length - cursor, fast.EvaluatedBars);
        Assert.Equal(visual.Runner.BarCount, fast.Runner.BarCount);
        Assert.True(fast.Runner.Attempts.Count >= 5, $"{fast.Runner.Attempts.Count} tentative(s)");
        Assert.Contains(fast.Runner.Attempts, a => a.Position != null);
        Assert.Equal(JsonSerializer.Serialize(visual.Runner.Attempts), JsonSerializer.Serialize(fast.Runner.Attempts));
        Assert.Equal(JsonSerializer.Serialize(StrategyStatistics.From(strategy, visual.Runner.Attempts)),
            JsonSerializer.Serialize(StrategyStatistics.From(strategy, fast.Runner.Attempts)));
    }

    [Fact]
    public void FastBacktest_RefusesFormingBars_AndCanBeCancelled()
    {
        var (strategy, patterns) = Strategy();
        StrategyRunner Runner() => new(strategy, patterns, new PatternPresetLibrary(), FuturesInstrument.Nq, Minute);
        var forming = new PriceActionCandle(T0, 100, 100, 100, 100, 0, IsClosed: false);
        Assert.Throws<ArgumentException>(() => StrategyFastBacktest.Run(Runner(), [forming]));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => StrategyFastBacktest.Run(Runner(), Walk(10, 1), cancellation: cancelled.Token));

        var all = StrategyFastBacktest.Run(Runner(), Walk(10, 1));
        Assert.Equal(10, all.EvaluatedBars);
        Assert.Equal(10, all.Runner.BarCount);
    }
}
