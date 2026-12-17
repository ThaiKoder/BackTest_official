using BacktestApp.Controls;
using BacktestApp.Strategy;
using DatasetToolTest.TestInfrastructure;
using System.Text.Json;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>Strategies used as chart indicators (scenarios K, L and M).</summary>
public sealed class StrategyChartIndicatorsTests
{
    // Without position: a sequential detection only (scenario L).
    private static readonly StrategyDocument Detection = StrategyDocument.New("Détection") with
    {
        Steps = [When("A", CloseAbove(100)), When("B", CloseAbove(101))]
    };

    private static readonly decimal[] Path = [99, 101.5m, 99, 101.5m, 99, 100.5m, 102, 99, 101.5m, 99, 100.5m, 102];

    private static (StrategyChartIndicators Indicators, StrategyDefinitionStore Store, PatternDefinitionStore Patterns) Create(
        TemporaryBinaryDataset data, StrategyDocument strategy)
    {
        var store = new StrategyDefinitionStore(data.DirectoryPath);
        store.Save(strategy);
        var patterns = new PatternDefinitionStore(data.DirectoryPath);
        return (new StrategyChartIndicators(store, patterns), store, patterns);
    }

    private static StrategyReplayInput Input(int closed) => new(Closes(Path).Take(closed).ToArray(), Minute);

    [Fact]
    public void Indicator_RunsTheRealEngineAndFollowsTheReplayBackAndForth()
    {
        using var data = new TemporaryBinaryDataset();
        var (indicators, _, _) = Create(data, Detection);
        var item = indicators.Add(Detection.Id);
        Assert.Null(indicators.Runner(item.InstanceId));
        // Added with the cursor at the end: the history is scanned, like a pattern indicator.
        indicators.Sync(Input(Path.Length));
        var scanned = JsonSerializer.Serialize(indicators.Runner(item.InstanceId)!.Attempts);
        indicators.Reset();
        indicators.Sync(Input(1));
        indicators.Sync(Input(Path.Length));
        var runner = indicators.Runner(item.InstanceId)!;
        // Following the Replay bar by bar gives the same result (no look-ahead).
        Assert.Equal(scanned, JsonSerializer.Serialize(runner.Attempts));

        // Same attempts as the Strategy Builder's visual backtest on the same bars (one engine, §146–§147).
        var reference = StrategyReplaySession.Start((duration, from) => new StrategyRunner(Detection, new Dictionary<Guid, PatternDocument>(),
            new PatternPresetLibrary(), FuturesInstrument.Nq, duration) { EvaluateFromNanoseconds = from }, Input(1));
        reference.Sync(Input(Path.Length).Closed);
        Assert.Equal(JsonSerializer.Serialize(reference.Runner.Attempts), JsonSerializer.Serialize(runner.Attempts));
        Assert.Contains(runner.Attempts, a => a.Outcome == StrategyAttemptOutcome.Completed);
        Assert.All(runner.Attempts, a => Assert.Null(a.Position));

        // Replay step back: nothing after the cursor stays (no look-ahead, §150–§151).
        int before = runner.Attempts.Count;
        indicators.Sync(Input(6));
        Assert.True(runner.Attempts.Count < before);
        Assert.All(runner.Attempts, a => Assert.True(a.StartedAtNanoseconds < Input(6).Closed[^1].TimestampNanoseconds + Minute));
    }

    [Fact]
    public void OccurrenceLimit_KeepsWholeAttemptsAndNeverChangesThem()
    {
        using var data = new TemporaryBinaryDataset();
        var (indicators, _, _) = Create(data, Detection);
        var item = indicators.Add(Detection.Id);
        indicators.Sync(Input(1));
        indicators.Sync(Input(Path.Length));
        var runner = indicators.Runner(item.InstanceId)!;
        string attempts = JsonSerializer.Serialize(runner.Attempts);
        Assert.True(runner.Attempts.Count > 2);
        var shown = StrategyChartIndicators.Displayed(runner.Attempts, StrategyMarkerFilter.All, 2);
        Assert.Equal(runner.Attempts.TakeLast(2).Select(a => a.Number), shown.Select(a => a.Number));
        Assert.Equal(runner.Attempts.Count, StrategyChartIndicators.Displayed(runner.Attempts, StrategyMarkerFilter.All, null).Count);
        var completed = StrategyChartIndicators.Displayed(runner.Attempts, StrategyMarkerFilter.Completed, 1);
        Assert.Equal(StrategyAttemptOutcome.Completed, Assert.Single(completed).Outcome);
        indicators.Configure(item.InstanceId, false, 1);
        Assert.Equal(attempts, JsonSerializer.Serialize(indicators.Runner(item.InstanceId)!.Attempts));
        Assert.Throws<InvalidDataException>(() => indicators.Configure(item.InstanceId, true, 0));
    }

    [Fact]
    public void Instances_AreSavedReloadedDuplicatedAndForgottenWithTheirStrategy()
    {
        using var data = new TemporaryBinaryDataset();
        var (indicators, store, patterns) = Create(data, Detection);
        var first = indicators.Add(Detection.Id);
        var second = indicators.Add(Detection.Id, first with { MaxOccurrences = 3 });
        indicators.Configure(first.InstanceId, false, 5);
        Assert.Throws<InvalidDataException>(() => indicators.Add(Guid.NewGuid()));

        var reopened = new StrategyChartIndicators(store, patterns);
        Assert.Equal([(first.InstanceId, false, (int?)5), (second.InstanceId, true, (int?)3)],
            reopened.All.Select(i => (i.InstanceId, i.Visible, i.MaxOccurrences)));
        Assert.Equal("Détection", reopened.Name(first.InstanceId));
        // Using a strategy as indicator never rewrites the strategy itself.
        Assert.Equal(JsonSerializer.Serialize(Detection), JsonSerializer.Serialize(Assert.Single(store.LoadAll())));

        store.Delete(Detection.Id);
        reopened.DefinitionsChanged();
        Assert.Empty(reopened.All);
    }

    [Fact]
    public void InvalidStrategy_IsReportedAndNeverRun()
    {
        using var data = new TemporaryBinaryDataset();
        var broken = StrategyDocument.New("Incomplète") with { Steps = [StrategyStep.New("Vide")] };
        var (indicators, _, _) = Create(data, broken);
        var item = indicators.Add(broken.Id);
        indicators.Sync(Input(Path.Length));
        Assert.Null(indicators.Runner(item.InstanceId));
        Assert.Contains("condition", indicators.Problem(item.InstanceId));
    }

    [Fact]
    public void ADraftOrAPatternConstruction_IsNotAStrategyIndicator()
    {
        using var data = new TemporaryBinaryDataset();
        var draft = Detection with { Id = Guid.NewGuid(), Construction = StrategyConstructionKind.Draft };
        var (indicators, store, _) = Create(data, draft);
        Assert.Contains("stratégie", Assert.Throws<InvalidDataException>(() => indicators.Add(draft.Id)).Message);
        store.Save(draft with { Construction = StrategyConstructionKind.Pattern });
        Assert.Throws<InvalidDataException>(() => indicators.Add(draft.Id));
        store.Save(draft with { Construction = StrategyConstructionKind.Strategy });
        Assert.NotNull(indicators.Add(draft.Id));
    }
}
