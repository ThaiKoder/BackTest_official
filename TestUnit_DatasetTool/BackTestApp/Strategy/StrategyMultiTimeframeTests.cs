using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;
using O = BacktestApp.Strategy.StrategyAttemptOutcome;
using TK = BacktestApp.Strategy.StrategyTransitionKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>
/// Strategy engine driven by the common clock (phases 7 to 10): base bars in M1, steps,
/// patterns and sources in their own timeframe, results independent of the chart.
/// </summary>
public sealed class StrategyMultiTimeframeTests
{
    private const int M1 = 60, M5 = 300, M15 = 900;

    private static long CloseOf(int bar) => T0 + (bar + 1) * Minute - 1;

    private static StrategyRunner Execute(IEnumerable<PriceActionCandle> bars, StrategyDocument strategy,
        PatternDocument[]? patterns = null, int? chart = null)
    {
        var runner = new StrategyRunner(strategy, (patterns ?? []).ToDictionary(p => p.Sequence.Id),
            new PatternPresetLibrary(), FuturesInstrument.Nq, Minute, chart);
        foreach (var bar in bars) runner.Append(bar);
        return runner;
    }

    private static StrategyDocument Strategy(params StrategyStep[] steps) => StrategyDocument.New("MTF") with { Steps = [.. steps] };

    private static StrategyStep In(int? seconds, StrategyStep step) => step with { Timeframe = seconds };

    private static StrategyStep Detect(PatternDocument pattern, int? patternTimeframe = null) => StrategyStep.New("Pattern") with
    {
        PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event, PatternTimeframe = patternTimeframe
    };

    /// <summary>Everything an attempt records, for comparisons between runs.</summary>
    private static string Shape(StrategyRunner runner) => string.Join("\n", runner.Close().Select(a =>
        $"{a.Number}|{a.Outcome}|{a.Position?.EntryPrice}|" +
        string.Join(",", a.Transitions.Select(t => $"{t.TimeNanoseconds}:{t.Bar}:{t.Kind}:{t.Detail}"))));

    private static PriceActionCandle[] Rising(int count) => Closes(Enumerable.Range(0, count).Select(i => 100m + i).ToArray());

    [Fact]
    public void Step_IsEvaluatedAtTheClosesOfItsTimeframe_WithItsOwnBars()
    {
        var bars = Rising(10); // M5 bar 0 = bars 0-4, close 104.
        var m1 = Execute(bars, Strategy(When("A", CloseAbove(101.5m))));
        var m5 = Execute(bars, Strategy(In(M5, When("A", CloseAbove(101.5m)))));

        Assert.Equal(CloseOf(2), Assert.Single(m1.Attempts).StartedAtNanoseconds);
        var attempt = Assert.Single(m5.Attempts);
        Assert.Equal(CloseOf(4), attempt.StartedAtNanoseconds);
        Assert.Equal(4, attempt.StartedAtBar);
        Assert.Contains(attempt.Transitions, t => t.Kind == TK.Validated && t.Detail == "A [M5]");
        Assert.Equal(M5, m5.StepTimeframe(0));
    }

    [Fact]
    public void ExplicitTimeframes_GiveTheSameResultsWhateverTheChartTimeframe()
    {
        var bars = Closes([.. Enumerable.Range(0, 60).Select(i => 100m + (i % 7) - (i % 11) / 2m)]);
        var strategy = Strategy(In(M5, When("A", CloseAbove(101))), In(M15, When("B", CloseBelow(99.5m))),
            In(M1, When("C", CloseAbove(100))));
        string reference = Shape(Execute(bars, strategy, chart: M1));

        Assert.NotEmpty(reference);
        Assert.Equal(reference, Shape(Execute(bars, strategy, chart: M5)));
        Assert.Equal(reference, Shape(Execute(bars, strategy, chart: M15)));
    }

    [Fact]
    public void ChartTimeframe_ReplacesOnlyStepsWithoutTimeframe_AndIsFrozenAtLaunch()
    {
        var bars = Rising(10);
        var inherit = Strategy(When("A", CloseAbove(101.5m)));
        var onChartM5 = Execute(bars, inherit, chart: M5);

        Assert.Equal(M5, onChartM5.StepTimeframe(0));
        Assert.Equal(Shape(Execute(bars, Strategy(In(M5, inherit.Steps[0])))), Shape(onChartM5));
        Assert.Equal(CloseOf(2), Assert.Single(Execute(bars, inherit, chart: M1).Attempts).StartedAtNanoseconds);
    }

    [Fact]
    public void BarTimeout_CountsClosedBarsOfTheStepTimeframe()
    {
        var bars = Closes([100, 101, .. Enumerable.Repeat(100m, 10)]);
        var wait = In(M5, When("Attente", CloseAbove(1000)) with { Timeout = new(StrategyTimeoutKind.Bars, 1) });
        var runner = Execute(bars, Strategy(When("A", CloseAbove(100.5m)), wait));

        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(O.Expired, attempt.Outcome);
        // Activated at the close of bar 1 (no M5 bar closed yet): the second M5 close ends the wait.
        Assert.Equal(CloseOf(9), attempt.EndedAtNanoseconds);
    }

    [Fact]
    public void SourceTimeframe_ReadsTheLatestClosedBarOfItsTimeframe_WithoutLookAhead()
    {
        var bars = Rising(10);
        var m5Close = P(Close).In(M5);
        var atClose = Execute(bars, Strategy(When("A", Cmp(m5Close, ">=", StrategyTerm.Const(104)))));
        Assert.Equal(CloseOf(4), Assert.Single(atClose.Attempts).StartedAtNanoseconds);

        // At the opening of bar 5 the M5 bar 1 opens too: its close does not exist yet.
        var opening = When("A", Cmp(m5Close, ">=", StrategyTerm.Const(104))) with { Mode = StrategyEvaluationMode.OnBarOpen };
        var atOpen = Execute(bars, Strategy(opening));
        Assert.Equal(T0 + 6 * Minute, Assert.Single(atOpen.Attempts).StartedAtNanoseconds);
    }

    [Fact]
    public void OpeningCheck_RefusesSourcesWhoseBarOpensWithTheStep()
    {
        var patterns = new Dictionary<Guid, PatternDocument>();
        var presets = new PatternPresetLibrary();
        StrategyStep OnOpen(int? step, StrategyTerm source) => In(step, When("A", Cmp(source, ">", StrategyTerm.Const(1))))
            with { Mode = StrategyEvaluationMode.OnBarOpen };
        var timeframes = new StrategyTimeframes(M1, M1);

        Assert.NotEmpty(Strategy(OnOpen(M5, P(Close).In(M1))).Diagnose(patterns, presets, timeframes));
        Assert.NotEmpty(Strategy(OnOpen(M5, P(Close))).Diagnose(patterns, presets, timeframes));
        Assert.Empty(Strategy(OnOpen(M1, P(Close).In(M5))).Diagnose(patterns, presets, timeframes));
        Assert.Empty(Strategy(OnOpen(M5, P(Close).In(M15))).Diagnose(patterns, presets, timeframes));
        Assert.Empty(Strategy(OnOpen(M5, P(Open).In(M1))).Diagnose(patterns, presets, timeframes));
    }

    [Fact]
    public void PatternTimeframe_DetectsInItsOwnSeries_AndTheSameDefinitionCanBeUsedInTwoTimeframes()
    {
        var pattern = Bullish();
        var bars = Rising(10);
        var runner = Execute(bars, Strategy(Detect(pattern, M5), Detect(pattern, M1)), [pattern]);

        // One attempt per bullish M5 bar: 13:30 and 13:35.
        Assert.Equal(2, runner.Attempts.Count);
        var attempt = runner.Attempts[0];
        Assert.Equal(O.Completed, attempt.Outcome);
        var (first, second) = (attempt.Bindings[0].Occurrence!, attempt.Bindings[1].Occurrence!);
        Assert.Equal(CloseOf(4), attempt.Bindings[0].ValidatedAtNanoseconds);
        Assert.Equal((M5, 0, T0), (first.TimeframeSeconds, first.Rank, first.Key.BarTimestampNanoseconds));
        // Same definition, same instant, other timeframe: a distinct event, not a reuse.
        Assert.Equal((M1, 4, CloseOf(4)), (second.TimeframeSeconds, second.Rank, second.AvailableAtNanoseconds));
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(2, runner.OccurrencesOf(pattern.Sequence.Id, M5).Count);
        Assert.Equal(9, runner.OccurrencesOf(pattern.Sequence.Id, M1).Count); // bar 0 opens at its close
    }

    [Fact]
    public void OccurrencePrice_IsReadInTheTimeframeOfTheRetainedOccurrence()
    {
        var pattern = Bullish();
        var trigger = Detect(pattern, M5);
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(trigger.Id, pattern.Sequence.Id), new PatternTerm(High));
        // M5 bar 0 high = 104.25 (bar 4); the M1 bar of the same rank would be 100.25.
        var bars = Closes(100, 101, 102, 103, 104, 104.5m, 106);
        var runner = Execute(bars, Strategy(trigger, When("Cassure", Cmp(P(Close), ">", high))), [pattern]);

        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(CloseOf(5), attempt.Bindings[1].ValidatedAtNanoseconds);
    }

    [Fact]
    public void LatestReference_UsesItsOwnTimeframe()
    {
        var pattern = Bullish();
        var latestM5 = new StrategyOccurrenceReference(pattern.Sequence.Id, Timeframe: M5);
        var detectedAt = StrategyTerm.OccurrenceField(latestM5, StrategyObjectField.DetectedAt);
        var runner = Execute(Rising(10), Strategy(When("A", Cmp(detectedAt, ">", StrategyTerm.At(DateTimeOffset.UnixEpoch)))), [pattern]);

        Assert.Equal(CloseOf(4), Assert.Single(runner.Attempts).StartedAtNanoseconds);
    }

    [Fact]
    public void DataGap_ClosesTheInterruptedBucketAtTheNextOpening()
    {
        PriceActionCandle[] bars = [.. new[] { 0, 1, 2, 10, 11, 12, 13, 14 }.Select(i => Bar(i, 100 + i, 101 + i, 99 + i, 100.5m + i))];
        var runner = Execute(bars, Strategy(In(M5, When("A", CloseAbove(101)))));

        var attempt = Assert.Single(runner.Attempts);
        // M5 bucket 13:30 (bars 0-2, close 102.5) is known complete only when bar 10 opens.
        Assert.Equal(T0 + 10 * Minute, attempt.StartedAtNanoseconds);
        Assert.Equal(3, attempt.StartedAtBar);
    }

    [Fact]
    public void Rewind_MultiTimeframe_ReproducesTheStraightRun()
    {
        var pattern = Bullish();
        var bars = Closes([.. Enumerable.Range(0, 50).Select(i => 100m + (i % 9) - (i % 4))]);
        var strategy = Strategy(Detect(pattern, M5), In(M15, When("B", CloseAbove(101))), When("C", CloseBelow(100)));
        string straight = Shape(Execute(bars, strategy, [pattern]));

        var runner = Execute(bars, strategy, [pattern]);
        foreach (int keep in new[] { 37, 23, 22, 7 })
        {
            runner.Rewind(keep);
            Assert.Equal(keep, runner.BarCount);
            foreach (var bar in bars.Skip(keep)) runner.Append(bar);
            Assert.Equal(straight, Shape(runner));
        }
    }

    [Fact]
    public void VisualAndFastBacktests_OnBaseBars_AgreeAndWarmUpTheLargestTimeframe()
    {
        var bars = Closes([.. Enumerable.Range(0, 400).Select(i => 100m + (i % 37) / 6m - (i % 7) / 3m)]);
        var strategy = Strategy(In(M15, When("A", CloseAbove(101))), When("B", CloseBelow(100)));
        StrategyRunner Factory(long duration, long from) => new(strategy, new Dictionary<Guid, PatternDocument>(),
            new PatternPresetLibrary(), FuturesInstrument.Nq, duration, M5) { EvaluateFromNanoseconds = from };
        const int cursor = 250;

        var visual = StrategyReplaySession.Start(Factory, new(bars.Take(cursor).ToArray(), Minute, M5), warmupBars: 10);
        Assert.Equal(1500, visual.Runner.WarmupBars); // 100 M15 bars of M1 base bars
        Assert.Equal(cursor, visual.Runner.BarCount);
        Assert.Empty(visual.Runner.Attempts);
        visual.Sync(bars);
        var fast = StrategyFastBacktest.Run(Factory(Minute, bars[cursor].TimestampNanoseconds), bars, warmupBars: 10);

        Assert.NotEmpty(visual.Runner.Attempts);
        Assert.Equal(Shape(fast.Runner), Shape(visual.Runner));
    }

    [Fact]
    public void Position_IsPlannedInTheLastStepTimeframe_AndFilledOnTheNextBaseBar()
    {
        var plan = new StrategyPositionPlan(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, null,
            StrategyTerm.Const(90), null, RiskReward: 2);
        var strategy = Strategy(In(M5, When("A", CloseAbove(101.5m)))) with { Position = plan };
        var runner = Execute(Rising(10), strategy);

        var position = Assert.Single(runner.Attempts).Position!;
        Assert.Equal(T0 + 5 * Minute, position.FilledAtNanoseconds);
        Assert.Equal(104m, position.EntryPrice);
        Assert.Equal(4, position.PlacedAtBar);
    }

    [Fact]
    public void UnavailableTimeframes_AreReported_NeverReplaced()
    {
        var patterns = new Dictionary<Guid, PatternDocument>();
        var presets = new PatternPresetLibrary();
        var timeframes = new StrategyTimeframes(M1, M5);
        var finer = Strategy(In(30, When("A", CloseAbove(1))));
        var irregular = Strategy(When("A", Cmp(P(Close).In(90), ">", StrategyTerm.Const(1))));
        var orphan = Strategy(When("A", CloseAbove(1)) with { PatternTimeframe = M5 });

        Assert.Contains(finer.Diagnose(patterns, presets, timeframes), d => d.Message.Contains("S30 indisponible"));
        Assert.Contains(irregular.Diagnose(patterns, presets, timeframes), d => d.Message.Contains("indisponible"));
        Assert.Empty(finer.Diagnose(patterns, presets));
        Assert.Contains(orphan.Diagnose(patterns, presets), d => d.Message.Contains("pattern déclencheur"));
        var error = Assert.Throws<InvalidOperationException>(() => Execute(Rising(3), finer));
        Assert.Contains("indisponible", error.Message);
        Assert.Equal(30, finer.Steps[0].Timeframe);
    }

    [Fact]
    public void TimeframeOnANodeWithoutBars_IsATypeError()
    {
        var presets = new PatternPresetLibrary();
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(StrategyTerm.Now() with { Timeframe = M5 }, presets));
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(P(Close).In(0), presets));
        Assert.Equal(StrategyValueKind.Timestamp, StrategyExpressionEvaluator.TypeOf(StrategyTerm.CloseOf(1).In(M15), presets).Kind);
        var retained = StrategyTerm.OccurrenceField(new(Guid.NewGuid(), StrategyOccurrenceSelector.Step, StepId: Guid.NewGuid(),
            Timeframe: M5), StrategyObjectField.BarTime);
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(retained, presets));
        Assert.EndsWith(" [M15]", P(Close).In(M15).Describe(_ => "?"));
    }

    [Fact]
    public void Timeframes_AreSaved_AndOldFilesLoadWithTheChartTimeframe()
    {
        string folder = Path.Combine(Path.GetTempPath(), "strategy-mtf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pattern = Bullish();
            var latest = StrategyTerm.OccurrenceField(new(pattern.Sequence.Id, Timeframe: M15), StrategyObjectField.BarTime);
            var strategy = Strategy(Detect(pattern, M5) with { Timeframe = M1 },
                In(M15, When("B", Cmp(P(Close).In(M5), ">", P(Open)))),
                When("C", Cmp(latest, ">", StrategyTerm.OpenOf().In(M1))));
            var store = new StrategyDefinitionStore(folder);
            store.Save(strategy);
            var loaded = Assert.Single(store.LoadAll());
            Assert.Equal([M1, M15, null], loaded.Steps.Select(s => s.Timeframe));
            Assert.Equal(M5, loaded.Steps[0].PatternTimeframe);
            Assert.Equal(M5, loaded.Steps[1].Validation.Comparisons().Single().Left.Timeframe);
            var reference = loaded.Steps[2].Validation.Comparisons().Single();
            Assert.Equal(M15, reference.Left.Occurrence!.Timeframe);
            Assert.Equal(M1, reference.Right.Timeframe);

            // A file written before multi-timeframe support has none of these properties.
            var json = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
            Strip(json);
            string old = json.ToJsonString();
            Assert.DoesNotContain("imeframe", old);
            File.WriteAllText(store.FilePath, old);
            // Unset timeframes are not written: a strategy without them keeps its former file and fingerprint.
            Assert.DoesNotContain("imeframe", JsonSerializer.Serialize(Strategy(When("A", CloseAbove(1))), StrategyDefinitionStore.Options));
            var legacy = Assert.Single(new StrategyDefinitionStore(folder).LoadAll());
            Assert.All(legacy.Steps, s => Assert.Null(s.Timeframe));
            Assert.All(legacy.Steps, s => Assert.Null(s.PatternTimeframe));
            Assert.All(legacy.Steps.SelectMany(s => s.Validation.Comparisons()).SelectMany(c => c.Left.Nodes().Concat(c.Right.Nodes())),
                node => Assert.Null(node.Timeframe));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static void Strip(JsonNode? node)
    {
        if (node is JsonObject item)
        {
            item.Remove("timeframe");
            item.Remove("patternTimeframe");
            foreach (var (_, child) in item.ToArray()) Strip(child);
        }
        else if (node is JsonArray list) foreach (var child in list) Strip(child);
    }

    [Fact]
    public void EventKeys_WithoutTimeframe_StayCompatible()
    {
        var key = new StrategyEventKey(Guid.NewGuid(), T0, 0);
        Assert.Equal(0, key.TimeframeSeconds);
        var json = Regex.Replace(JsonSerializer.Serialize(key, StrategyDefinitionStore.Options), ",\\s*\"timeframeSeconds\": 0", "");
        Assert.DoesNotContain("timeframeSeconds", json);
        Assert.Equal(key, JsonSerializer.Deserialize<StrategyEventKey>(json, StrategyDefinitionStore.Options));
        Assert.NotEqual(key, key with { TimeframeSeconds = M5 });
    }
}
