using BacktestApp.Controls;
using BacktestApp.Strategy;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyResultStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-results-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void RunResults_AreSavedWithTheirReferences_AndReportModifiedDependencies()
    {
        var pattern = Bullish();
        var strategy = StrategyDocument.New("Résultats") with
        {
            Steps =
            [
                When("A", CloseAbove(100)),
                StrategyStep.New("Détection") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event }
            ],
            Position = new(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, null, P(Low), null, RiskReward: 1),
            Markers = StrategyMarkerFilter.TakeProfit | StrategyMarkerFilter.StopLoss
        };
        var runner = Run(Closes(99, 101, 102, 101.5m, 103, 104, 99), strategy, [pattern]);
        Assert.Contains(runner.Attempts, a => a.Position != null);
        var versions = new Dictionary<Guid, DateTimeOffset> { [pattern.Sequence.Id] = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero) };
        var result = StrategyRunResult.From(runner, versions, Minute, new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        Assert.All(result.Attempts.SelectMany(a => a.Bindings).Select(b => b.Occurrence).OfType<StrategyOccurrence>(),
            o => Assert.Empty(o.Objects));
        Assert.Equal(7, result.Bars);
        Assert.Equal(T0, result.FirstBarNanoseconds);

        var store = new StrategyResultStore(_root);
        store.Save(result);
        var loaded = store.Load(strategy.Id)!;
        Assert.Equal(JsonSerializer.Serialize(result, StrategyDefinitionStore.Options),
            JsonSerializer.Serialize(loaded, StrategyDefinitionStore.Options));
        Assert.Equal(result.Attempts[0].Bindings[1].Occurrence!.Key, loaded.Attempts[0].Bindings[1].Occurrence!.Key);

        Assert.Null(loaded.Staleness(strategy, versions));
        Assert.Null(loaded.Staleness(strategy with { Markers = StrategyMarkerFilter.All }, versions));
        Assert.Contains("stratégie a été modifiée", loaded.Staleness(strategy with { Name = "Autre" }, versions));
        Assert.Contains("supprimé", loaded.Staleness(strategy, new Dictionary<Guid, DateTimeOffset>()));
        Assert.Contains("modifié", loaded.Staleness(strategy,
            new Dictionary<Guid, DateTimeOffset> { [pattern.Sequence.Id] = DateTimeOffset.UnixEpoch }));

        store.Delete(strategy.Id);
        Assert.Null(store.Load(strategy.Id));
        store.Delete(strategy.Id);

        Directory.CreateDirectory(Path.Combine(_root, "Results"));
        File.WriteAllText(Path.Combine(_root, "Results", strategy.Id.ToString("N") + ".json"),
            JsonSerializer.Serialize(result with { SchemaVersion = 9 }, StrategyDefinitionStore.Options));
        Assert.Throws<InvalidDataException>(() => store.Load(strategy.Id));
    }
}
