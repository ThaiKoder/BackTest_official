using BacktestApp.Controls;
using BacktestApp.Strategy;
using System.Text.Json;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyReplaySessionTests
{
    private static readonly StrategyDocument Strategy = StrategyDocument.New("Replay") with
    {
        Steps = [When("A", CloseAbove(100)), When("B", CloseAbove(101))]
    };

    private static StrategyRunner Factory(long duration, long from) => new(Strategy, new Dictionary<Guid, PatternDocument>(),
        new PatternPresetLibrary(), FuturesInstrument.Nq, duration) { EvaluateFromNanoseconds = from };

    [Fact]
    public void Start_WarmsUpWithoutAttempts_ThenFollowsAndRewindsWithTheReplay()
    {
        var bars = Closes(99, 101.5m, 99, 101.5m, 99, 100.5m, 102, 99, 101.5m, 99);
        // Cursor after bar 3: bars 0-3 are history only (bar 1 and 3 would have completed attempts).
        var session = StrategyReplaySession.Start(Factory, new(bars.Take(4).ToArray(), Minute), warmupBars: 3);
        Assert.Equal(3, session.Runner.BarCount);
        Assert.Empty(session.Runner.Attempts);
        int changes = 0;
        session.Changed += () => changes++;

        Assert.True(session.Sync(bars.Take(8).ToArray()));
        Assert.Equal(7, session.Runner.BarCount);
        Assert.Single(session.Runner.Attempts); // bar 5 starts, bar 6 completes
        Assert.False(session.Sync(bars.Take(8).ToArray()));

        // Step back of the Replay: bars 6 and 7 are no longer closed.
        Assert.True(session.Sync(bars.Take(6).ToArray()));
        Assert.Equal(5, session.Runner.BarCount);
        Assert.Equal(StrategyAttemptOutcome.Active, Assert.Single(session.Runner.Attempts).Outcome);

        session.Sync(bars);
        var reference = StrategyReplaySession.Start(Factory, new(bars.Take(4).ToArray(), Minute), warmupBars: 3);
        reference.Sync(bars);
        Assert.Equal(JsonSerializer.Serialize(reference.Runner.Attempts), JsonSerializer.Serialize(session.Runner.Attempts));
        Assert.Equal(3, changes);
    }
}
