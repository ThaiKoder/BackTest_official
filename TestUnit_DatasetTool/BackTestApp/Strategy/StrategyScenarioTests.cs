using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
using MarketData.Core.PriceAction;
using System.Collections.Immutable;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;
using STK = BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>The common X/Y scenario: placement, shared price scale, retouches, comparisons and synthetic series.</summary>
public sealed class StrategyScenarioTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-scenario-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static readonly PatternPresetLibrary Presets = new();

    private static StrategyScenario Build(StrategyDocument strategy, StrategyScenarioLayout? layout = null,
        params PatternDocument[] patterns) =>
        StrategyScenario.Build(strategy, layout ?? StrategyScenarioLayout.For(strategy.Id),
            patterns.ToDictionary(p => p.Sequence.Id), Presets);

    private static StrategyDocument Strategy(params StrategyStep[] steps) => StrategyDocument.New("Scénario") with { Steps = [.. steps] };

    private static StrategyStep Session() => When("Séance", StrategyCondition.All(
        Cmp(StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.Now(), StrategyTime.NewYork), ">=", StrategyTerm.Clock(9, 30, StrategyTime.NewYork)),
        Cmp(StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.Now(), StrategyTime.NewYork), "<=", StrategyTerm.Clock(11, 0, StrategyTime.NewYork))))
        with { Mode = StrategyEvaluationMode.OnTime };

    [Fact]
    public void StepsArePlacedOnOneTimeAxisWithTheirOwnTimeframes()
    {
        var pattern = Bullish("FVG");
        var strategy = Strategy(
            Session(),
            StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event, Timeframe = 900 },
            When("Retour", Cmp(P(Close, 2), ">", P(Low))) with { Timeframe = 300 },
            When("Confirmation", CloseAbove(1)) with { Timeframe = 60 });
        var scenario = Build(strategy, null, pattern);

        Assert.Equal([StrategyScenarioStepKind.Time, StrategyScenarioStepKind.Pattern, StrategyScenarioStepKind.Candles,
            StrategyScenarioStepKind.Candles], scenario.Steps.Select(s => s.Kind));
        var time = scenario.Steps[0];
        Assert.False(time.HasCandles);
        Assert.Equal("09:30 – 11:00 [America/New_York]", time.Window);
        Assert.Equal(90 * 60_000_000_000L, time.EndNanoseconds - time.StartNanoseconds);
        // The following steps start inside the window, in business order and without overlap.
        Assert.Equal(time.StartNanoseconds, scenario.Steps[1].StartNanoseconds);
        for (int i = 2; i < 4; i++) Assert.True(scenario.Steps[i].StartNanoseconds >= scenario.Steps[i - 1].EndNanoseconds);
        // Proportional time: an M15 candle lasts fifteen M1 candles.
        Assert.Equal(15 * scenario.Steps[3].Candles[0].DurationNanoseconds, scenario.Steps[1].Candles[0].DurationNanoseconds);
        foreach (var step in scenario.Steps.Where(s => s.HasCandles))
            foreach (var candle in step.Candles)
                Assert.Equal(0, candle.OpenNanoseconds % TimeframeCatalog.Nanoseconds(step.TimeframeSeconds));
        // N − 2 read by the step: three candles, N on the right.
        Assert.Equal([2, 1, 0], scenario.Steps[2].Candles.Select(c => c.BarsAgo));
        Assert.Empty(scenario.Problems);
    }

    [Fact]
    public void AllStepsShareOnePriceScale_AndTheLayoutNeverChangesTheStrategy()
    {
        var strategy = Strategy(When("A", CloseAbove(1)), When("B", CloseAbove(1)));
        var a = strategy.Steps[0].Id;
        var b = strategy.Steps[1].Id;
        var plain = Build(strategy);
        Assert.Equal(plain.Steps[0].Candles[0].Candle.High, plain.Steps[1].Candles[0].Candle.High);

        var layout = StrategyScenarioLayout.For(strategy.Id) with { View = new(PriceOffset: 21000) };
        layout = layout.With(layout.Step(b) with { ShiftY = 12, StartNanoseconds = StrategyScenario.Origin + 3_600_000_000_000L });
        string before = System.Text.Json.JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options);
        var moved = Build(strategy, layout);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options));

        Assert.Equal(21000 + plain.Steps[0].Candles[0].Candle.High, moved.Steps[0].Candles[0].Candle.High);
        Assert.Equal(moved.Steps[0].Candles[0].Candle.High + 12, moved.Steps[1].Candles[0].Candle.High);
        Assert.Equal(StrategyScenario.Origin + 3_600_000_000_000L, moved.Step(b)!.StartNanoseconds);
        // Moving a step does not reorder the business sequence.
        Assert.Equal([a, b], moved.Steps.Select(s => s.StepId));
    }

    [Theory]
    [InlineData(CandleDirectionConstraint.Both)]
    [InlineData(CandleDirectionConstraint.Bullish)]
    [InlineData(CandleDirectionConstraint.Bearish)]
    public void RetouchesKeepValidOhlcAndTheConfiguredDirection(CandleDirectionConstraint direction)
    {
        var candle = new CandlePreviewConfiguration(Guid.NewGuid(), 0, 45, 70, 30, 55, direction);
        if (direction == CandleDirectionConstraint.Bearish) candle = candle with { Open = 55, Close = 45 };
        decimal body = Math.Abs(candle.Close - candle.Open);

        var moved = StrategyScenario.Apply(candle, new(0, DeltaY: 7), 0);
        Assert.Equal(candle.High + 7, moved.High);
        Assert.Equal(candle.Low + 7, moved.Low);
        Assert.Equal(body, Math.Abs(moved.Close - moved.Open));

        var wider = StrategyScenario.Apply(candle, new(0, DeltaBody: 6), 0);
        Assert.Equal(body + 6, Math.Abs(wider.Close - wider.Open));
        Assert.Equal(Math.Min(candle.Open, candle.Close), Math.Min(wider.Open, wider.Close));
        Assert.Equal(candle.High - Math.Max(candle.Open, candle.Close), wider.High - Math.Max(wider.Open, wider.Close));

        var upper = StrategyScenario.Apply(candle, new(0, DeltaUpperWick: 4), 0);
        Assert.Equal(candle.High + 4, upper.High);
        Assert.Equal(candle.Low, upper.Low);
        var lower = StrategyScenario.Apply(candle, new(0, DeltaLowerWick: -100), 0);
        Assert.Equal(Math.Min(lower.Open, lower.Close), lower.Low); // A wick never becomes negative.
        var doji = StrategyScenario.Apply(candle, new(0, DeltaBody: -100), 0);
        Assert.Equal(doji.Open, doji.Close);

        foreach (var result in new[] { moved, wider, upper, lower, doji })
        {
            Assert.True(result.IsValid);
            Assert.Equal(direction, result.Direction);
        }
        var inverted = StrategyScenario.Apply(candle, new(0, Inverted: true), 0);
        if (direction == CandleDirectionConstraint.Both)
        {
            Assert.True(inverted.Open > inverted.Close); // Bearish orientation, still a Both candle.
            Assert.Equal(CandleDirectionConstraint.Both, inverted.Direction);
            Assert.Equal(candle.High, inverted.High);
        }
        else Assert.Equal(candle with { Id = candle.Id }, inverted);
    }

    [Fact]
    public void InterStepComparisonIsDrawnBetweenTheTwoCharacteristics_AndFollowsTheTranslation()
    {
        var pattern = Bullish("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var acquired = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var second = When("Cassure", Cmp(P(High), ">", acquired));
        var strategy = Strategy(first, second);

        var manual = StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) };
        var scenario = Build(strategy, manual, pattern);
        var link = Assert.Single(scenario.Links);
        Assert.Equal(second.Id, link.OwnerStepId);
        Assert.Equal(second.Id, link.Left!.StepId);
        Assert.Equal(first.Id, link.Right!.StepId);
        Assert.Equal(PatternAnnotationKind.Level, link.Left.Annotation.Kind);
        Assert.Equal(link.LeftValue, scenario.Step(second.Id)!.Candles[^1].Candle.High);
        Assert.False(link.Holds); // Same default candles: High is not above the acquired High.

        var layout = manual.With(manual.Step(second.Id) with { ShiftY = 10 });
        var raised = Assert.Single(Build(strategy, layout, pattern).Links);
        Assert.True(raised.Holds);
        Assert.Equal(raised.RightValue, link.RightValue); // The earlier step did not move.
    }

    [Fact]
    public void ComplexExpressionsKeepTheirTextAndAreEvaluatedWhenPossible()
    {
        // Body > Body(N-1) × 1.5 : arithmetic is not one characteristic, its value is still computed.
        var body = new PatternPresetLibrary().Items.Single(p => p.Name == "Body");
        var step = When("Confirmation", Cmp(StrategyTerm.Of(new PatternTerm(Preset, Reference: body.Id)), ">",
            StrategyTerm.Binary(STK.Multiply, StrategyTerm.Of(new PatternTerm(Preset, Offset: 1, Reference: body.Id)), StrategyTerm.Const(1.5m))));
        var strategy = Strategy(step);
        var link = Assert.Single(Build(strategy, StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) }).Links);
        Assert.NotNull(link.Left);
        Assert.Null(link.Right);
        Assert.Equal(PatternAnnotationKind.Measure, link.Left!.Annotation.Kind);
        Assert.Equal(link.LeftValue * 1.5m, link.RightValue);
        Assert.Contains(">", link.Text);
    }

    [Fact]
    public void InterStepComparisonsAreIllustratedByTheSmallestTranslationOfTheLaterStep()
    {
        var pattern = Bullish("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var second = When("Cassure", Cmp(P(High), ">", high));
        var strategy = Strategy(first, second);
        var manual = Build(strategy, StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) }, pattern);

        var aligned = Build(strategy, null, pattern);
        var link = Assert.Single(aligned.Links);
        Assert.True(link.Holds);
        Assert.Equal(link.RightValue + FuturesInstrument.Nq.TickSize, link.LeftValue); // One tick above, no more.
        Assert.Equal(FuturesInstrument.Nq.TickSize, aligned.Step(second.Id)!.Adjustment!.ShiftY);
        Assert.Empty(aligned.Step(second.Id)!.Adjustment!.Edits); // Translated, not deformed.
        Assert.Equal(Prices(manual, first.Id), Prices(aligned, first.Id)); // The earlier step never moves.
        Assert.Null(aligned.Step(first.Id)!.Adjustment);
        // Deterministic, nothing accumulates: the same definition gives the same drawing.
        Assert.Equal(Prices(aligned, second.Id), Prices(Build(strategy, null, pattern), second.Id));

        // A compatible manual position is kept as it is.
        var raised = StrategyScenarioLayout.For(strategy.Id);
        raised = raised.With(raised.Step(second.Id) with { ShiftY = 10 });
        Assert.Null(Build(strategy, raised, pattern).Step(second.Id)!.Adjustment);

        // A graphic lock wins over the alignment: the comparison is reported, never removed.
        var locked = StrategyScenarioLayout.For(strategy.Id);
        locked = locked.With(locked.Step(second.Id) with { Locked = true });
        var frozen = Build(strategy, locked, pattern);
        Assert.False(Assert.Single(frozen.Links).Holds);
        Assert.Contains(frozen.Problems, p => p.Contains("verrouillée"));
        Assert.Single(strategy.Steps[1].Validation.Comparisons());
    }

    private static (int, decimal, decimal, decimal, decimal)[] Prices(StrategyScenario scenario, Guid step) =>
        scenario.Step(step)!.Candles.Select(c => (c.BarsAgo, c.Candle.Open, c.Candle.High, c.Candle.Low, c.Candle.Close)).ToArray();

    [Fact]
    public void WhenTranslationCannotHelp_OneTargetedDeltaOfTheReadCandleChanges()
    {
        // Body > Body(N-1) × 1.5 : translating the step changes nothing, the body of N grows.
        var body = new PatternPresetLibrary().Items.Single(p => p.Name == "Body");
        var step = When("Confirmation", Cmp(StrategyTerm.Of(new PatternTerm(Preset, Reference: body.Id)), ">",
            StrategyTerm.Binary(STK.Multiply, StrategyTerm.Of(new PatternTerm(Preset, Offset: 1, Reference: body.Id)), StrategyTerm.Const(1.5m))));
        var strategy = Strategy(When("Avant", CloseAbove(0)), step);
        var scenario = Build(strategy);
        var link = Assert.Single(scenario.Links, l => l.OwnerStepId == step.Id);
        Assert.True(link.Holds);
        var adjustment = scenario.Step(step.Id)!.Adjustment!;
        Assert.Equal(0, adjustment.ShiftY);
        var edit = Assert.Single(adjustment.Edits);
        Assert.Equal(0, edit.BarsAgo);
        Assert.True(edit.DeltaBody > 0);
        Assert.Equal((0m, 0m, 0m), (edit.DeltaY, edit.DeltaUpperWick, edit.DeltaLowerWick));
        Assert.All(scenario.Step(step.Id)!.Candles, c => Assert.True(c.Candle.IsValid));
        Assert.False(scenario.Step(step.Id)!.Candle(0)!.Edited); // Not a manual retouch.
        Assert.Null(scenario.Step(strategy.Steps[0].Id)!.Adjustment);

        // Across steps: a body larger than twice the body of an acquired pattern.
        var pattern = Bullish("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var acquiredBody = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(Preset, Reference: body.Id));
        var wide = When("Large", Cmp(StrategyTerm.Of(new PatternTerm(Preset, Reference: body.Id)), ">",
            StrategyTerm.Binary(STK.Multiply, acquiredBody, StrategyTerm.Const(2))));
        var across = Build(Strategy(first, wide), null, pattern);
        Assert.True(Assert.Single(across.Links).Holds);
    }

    [Fact]
    public void APatternStepReadingBeforeItsPattern_GetsAContextCandle_AndOnlyThatCandleIsRetouched()
    {
        // Body(N) > Body(N-1) × 1.5 on a one-candle pattern: N-1 is a context candle, the pattern's own stays solved.
        var body = Presets.Items.Single(p => p.Name == "Body");
        var pattern = Bullish("Signal");
        var step = StrategyStep.New("Confirmation") with
        {
            PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event,
            Validation = StrategyCondition.All(Cmp(StrategyTerm.Of(new PatternTerm(Preset, Reference: body.Id)), ">",
                StrategyTerm.Binary(STK.Multiply, StrategyTerm.Of(new PatternTerm(Preset, Offset: 1, Reference: body.Id)), StrategyTerm.Const(1.5m))))
        };
        var strategy = Strategy(step);
        var manual = Build(strategy, StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) }, pattern);
        var scenario = Build(strategy, null, pattern);

        Assert.Equal(2, scenario.Step(step.Id)!.Candles.Length);
        Assert.True(Assert.Single(scenario.Links).Holds);
        var edit = Assert.Single(scenario.Step(step.Id)!.Adjustment!.Edits);
        Assert.Equal(1, edit.BarsAgo);
        Assert.Equal(Prices(manual, step.Id)[^1], Prices(scenario, step.Id)[^1]); // N, solved by the pattern, unchanged.
    }

    [Theory]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData("==")]
    public void AComparisonBetweenTwoCandles_MovesTheMoreRecentCandlesTogetherByDeltaY(string op)
    {
        // High(N-1) < Low(N-5): N-4 … N go down by the same DeltaY, N-5 and the shape of every candle stay.
        var step = When("Cassure", Cmp(P(High, 1), op, P(Low, 5)));
        var strategy = Strategy(step);
        var manual = Build(strategy, StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) });
        Assert.False(Assert.Single(manual.Links).Holds);

        var scenario = Build(strategy);
        var link = Assert.Single(scenario.Links);
        Assert.True(link.Holds);
        Assert.Equal(op == "<" ? link.RightValue - FuturesInstrument.Nq.TickSize : link.RightValue, link.LeftValue); // Smallest move.
        var adjustment = scenario.Step(step.Id)!.Adjustment!;
        Assert.Equal(0, adjustment.ShiftY);
        Assert.Equal([0, 1, 2, 3, 4], adjustment.Edits.Select(e => e.BarsAgo).Order());
        decimal delta = adjustment.Edits[0].DeltaY;
        Assert.True(delta < 0);
        Assert.All(adjustment.Edits, e => Assert.Equal((delta, 0m, 0m, 0m), (e.DeltaY, e.DeltaBody, e.DeltaUpperWick, e.DeltaLowerWick)));
        var before = Prices(manual, step.Id);
        var after = Prices(scenario, step.Id);
        Assert.Equal(before[0], after[0]); // N-5 stays in place.
        for (int i = 1; i < before.Length; i++)
            Assert.Equal((before[i].Item1, before[i].Item2 + delta, before[i].Item3 + delta, before[i].Item4 + delta, before[i].Item5 + delta), after[i]);
        // Recomputed from the definition: nothing accumulates.
        Assert.Equal(after, Prices(Build(strategy), step.Id));
    }

    [Fact]
    public void TheBlockMoveFollowsTheOperator_AndCombinesWithOtherComparisonsOfTheStep()
    {
        // Low(N) > High(N-3): N-2 … N go up.
        var up = When("Hausse", Cmp(P(Low), ">", P(High, 3)));
        var raised = Build(Strategy(up));
        Assert.True(Assert.Single(raised.Links).Holds);
        Assert.Equal([0, 1, 2], raised.Step(up.Id)!.Adjustment!.Edits.Select(e => e.BarsAgo).Order());
        Assert.All(raised.Step(up.Id)!.Adjustment!.Edits, e => Assert.True(e.DeltaY > 0));

        // AND of two comparisons: the second block move never breaks the first, the candles go down in stairs.
        var stairs = When("Escalier", StrategyCondition.All(Cmp(P(High, 1), "<", P(Low, 5)), Cmp(P(High), "<", P(Low, 1))));
        var scenario = Build(Strategy(stairs));
        Assert.All(scenario.Links, l => Assert.True(l.Holds));
        var edits = scenario.Step(stairs.Id)!.Adjustment!.Edits.ToDictionary(e => e.BarsAgo, e => e.DeltaY);
        Assert.False(edits.ContainsKey(5));
        Assert.True(edits[0] < edits[1]);
        Assert.Equal(edits[1], edits[4]);

        // A locked step is never moved: the comparison is reported, never removed.
        var strategy = Strategy(When("Verrou", Cmp(P(High, 1), "<", P(Low, 5))));
        var locked = StrategyScenarioLayout.For(strategy.Id);
        locked = locked.With(locked.Step(strategy.Steps[0].Id) with { Locked = true });
        var frozen = Build(strategy, locked);
        Assert.False(Assert.Single(frozen.Links).Holds);
        Assert.Contains(frozen.Problems, p => p.Contains("verrouillée"));
    }

    [Fact]
    public void InAPatternStep_TheOlderContextBlockMovesInsteadOfThePatternCandles()
    {
        // High(N) < Low(N-2) on a one-candle pattern: N is solved by the pattern, so N-2 (context) goes up.
        var pattern = Bullish("Signal");
        var step = StrategyStep.New("Confirmation") with
        {
            PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event,
            Validation = StrategyCondition.All(Cmp(P(High), "<", P(Low, 2)))
        };
        var strategy = Strategy(step);
        var manual = Build(strategy, StrategyScenarioLayout.For(strategy.Id) with { View = new(ManualOnly: true) }, pattern);
        var scenario = Build(strategy, null, pattern);

        Assert.True(Assert.Single(scenario.Links).Holds);
        var edit = Assert.Single(scenario.Step(step.Id)!.Adjustment!.Edits);
        Assert.Equal(2, edit.BarsAgo);
        Assert.True(edit.DeltaY > 0);
        Assert.Equal(Prices(manual, step.Id)[1..], Prices(scenario, step.Id)[1..]); // N-1 and the pattern's N unchanged.
    }

    [Fact]
    public void ALongChainOfStepsIsBuiltAndAlignedQuickly()
    {
        // 30 steps: 15 patterns, each followed by a candle step whose Low must be above the acquired pattern High.
        var pattern = Bullish("Signal");
        var steps = new List<StrategyStep>();
        for (int i = 0; i < 15; i++)
        {
            var source = StrategyStep.New($"Pattern {i}") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
            var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(source.Id, pattern.Sequence.Id), new PatternTerm(High));
            steps.Add(source);
            steps.Add(When($"Au-dessus {i}", StrategyCondition.All(Cmp(P(Low), ">", high), Cmp(P(Close, 1), ">", P(Open, 1)))));
        }
        var strategy = Strategy([.. steps]);
        Build(strategy, null, pattern); // Warm-up (JIT).

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var scenario = Build(strategy, null, pattern);
        clock.Stop();

        Assert.Equal(30, scenario.Steps.Length);
        Assert.All(scenario.Links, l => Assert.True(l.Holds));
        Assert.True(clock.ElapsedMilliseconds < 2000, $"Construction et alignement de 30 étapes : {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void AnOrConditionIllustratesItsFirstBranchOnly()
    {
        var pattern = Bullish("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var low = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(Low));
        var second = When("Sortie", StrategyCondition.Any(Cmp(P(Low), ">", high), Cmp(P(High), "<", low)));
        var scenario = Build(Strategy(first, second), null, pattern);
        var links = scenario.Links.Where(l => l.OwnerStepId == second.Id).ToArray();
        Assert.True(links[0].Holds);
        Assert.False(links[1].Holds); // The other branch stays an alternative, it is not forced.
        Assert.Contains(scenario.Problems, p => p.Contains("branche 1"));
    }

    [Fact]
    public void SyntheticSeriesAggregatesBackToTheDrawnCandles_AndRunsOnTheRealEngine()
    {
        var strategy = Strategy(
            When("M15", CloseAbove(0)) with { Timeframe = 900 },
            When("M5", Cmp(P(Close), ">", P(Open))) with { Timeframe = 300 });
        var layout = StrategyScenarioLayout.For(strategy.Id);
        layout = layout.With(layout.Step(strategy.Steps[0].Id) with { Candles = [new(0, DeltaBody: 5, DeltaUpperWick: 3)] });
        var scenario = Build(strategy, layout);
        var series = scenario.ToSeries();
        Assert.Equal(300, series.BaseSeconds);

        var m15 = scenario.Steps[0].Candles.Single();
        var parts = series.Bars.Where(b => b.TimestampNanoseconds >= m15.OpenNanoseconds && b.TimestampNanoseconds < m15.EndNanoseconds).ToArray();
        Assert.Equal(3, parts.Length);
        Assert.Equal(m15.Candle.Open, parts[0].Open);
        Assert.Equal(m15.Candle.High, parts.Max(b => b.High));
        Assert.Equal(m15.Candle.Low, parts.Min(b => b.Low));
        Assert.Equal(m15.Candle.Close, parts[^1].Close);
        Assert.All(series.Bars, bar => Assert.True(bar.IsValid));
        Assert.True(series.Bars.Zip(series.Bars.Skip(1)).All(p => p.Second.TimestampNanoseconds - p.First.TimestampNanoseconds == 300_000_000_000L));

        var runner = new StrategyRunner(strategy, new Dictionary<Guid, PatternDocument>(), Presets, FuturesInstrument.Nq,
            TimeframeCatalog.Nanoseconds(series.BaseSeconds), series.BaseSeconds);
        StrategyFastBacktest.Run(runner, series.Bars, 0);
        Assert.Contains(runner.Attempts, a => a.AllStepsValidated(2));
    }

    [Fact]
    public void LayoutsAreSavedApartFromStrategies()
    {
        var store = new StrategyDefinitionStore(_root);
        var layouts = new StrategyScenarioLayoutStore(store.FilePath);
        var strategy = Strategy(When("A", CloseAbove(1)));
        store.Save(strategy);
        string definitions = File.ReadAllText(store.FilePath);

        var layout = StrategyScenarioLayout.For(strategy.Id) with { View = new(StrategyTimeAxisMode.Compressed, false, 100) };
        layout = layout.With(new StrategyStepLayout(strategy.Steps[0].Id, StrategyScenario.Origin, 4, 3, [new(1, DeltaY: 2, Inverted: true)]));
        layouts.Save(layout);
        Assert.Equal(definitions, File.ReadAllText(store.FilePath));
        Assert.NotEqual(store.FilePath, layouts.FilePath);

        var loaded = new StrategyScenarioLayoutStore(store.FilePath).Load(strategy.Id);
        Assert.Equal(StrategyTimeAxisMode.Compressed, loaded.Display.TimeAxis);
        Assert.Equal(100, loaded.Display.PriceOffset);
        var step = loaded.Step(strategy.Steps[0].Id);
        Assert.Equal((StrategyScenario.Origin, 4m, 3), (step.StartNanoseconds!.Value, step.ShiftY, step.PreviousCandles!.Value));
        Assert.Equal(new StrategyCandleEdit(1, DeltaY: 2, Inverted: true), step.Edit(1));

        // A strategy without layout gets an empty (automatic) one; a corrupt file never blocks.
        Assert.Empty(layouts.Load(Guid.NewGuid()).StepLayouts);
        File.WriteAllText(layouts.FilePath, "{ broken");
        Assert.Empty(layouts.Load(strategy.Id).StepLayouts);
        Assert.Equal(definitions, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void ResettingThePreviewKeepsThePosition()
    {
        var id = Guid.NewGuid();
        var step = new StrategyStepLayout(id, 42, 5, 2, [new(0, DeltaBody: 1)]);
        var reset = step.ResetPreview();
        Assert.Equal(42, reset.StartNanoseconds);
        Assert.Equal(2, reset.PreviousCandles);
        Assert.Equal(0, reset.ShiftY);
        Assert.Empty(reset.Edits);
        Assert.True(new StrategyStepLayout(id).WithEdit(new(0, DeltaY: 1)).WithEdit(new(0)).IsDefault);
    }

    [Fact]
    public void PatternDrawingsAreObjectsOfTheScenario_AndObjectComparisonsAreLinkedToThem()
    {
        var pattern = Bullish("Zone");
        var zone = pattern.Rectangles.Single();
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var top = StrategyTerm.Object(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), zone.Id, StrategyObjectField.Top);
        var second = When("Retour", Cmp(P(Low), "<", top));
        var scenario = Build(Strategy(first, second), null, pattern);

        var drawn = Assert.Single(scenario.Objects);
        var n = scenario.Step(first.Id)!.Candle(0)!.Candle;
        Assert.Equal((first.Id, zone.Id, false), (drawn.StepId, drawn.DrawingId, drawn.IsLine));
        Assert.Equal(n.High, drawn.Top);
        Assert.Equal(n.Low, drawn.Bottom);
        Assert.Equal(n.High, drawn.Value(StrategyObjectField.Top));

        var link = Assert.Single(scenario.Links, l => l.OwnerStepId == second.Id);
        Assert.Equal(zone.Id, link.Right!.DrawingId);
        Assert.Equal(n.High, link.RightValue);
        Assert.Equal(scenario.Step(second.Id)!.Candle(0)!.Candle.Low, link.LeftValue);
        Assert.NotNull(link.Holds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePositionPlanIsIllustratedAsARiskRewardAfterTheLastStep(bool isLong)
    {
        var direction = isLong ? StrategyDirection.Long : StrategyDirection.Short;
        var step = When("Signal", CloseAbove(1));
        var stop = direction == StrategyDirection.Long ? P(Low) : P(High);
        var strategy = Strategy(step) with
        {
            Position = new StrategyPositionPlan(direction, StrategyEntryKind.MarketNextOpen, null, stop, null, RiskReward: 2, Quantity: 3)
        };
        var scenario = Build(strategy);
        var candle = scenario.Steps[0].Candle(0)!.Candle;

        var trade = scenario.Trade(strategy.Position)!;
        Assert.True(trade.StartNanoseconds >= scenario.Steps[0].EndNanoseconds);
        Assert.Equal(candle.Close, trade.Entry);
        Assert.Equal(direction == StrategyDirection.Long ? candle.Low : candle.High, trade.StopLoss);
        decimal risk = Math.Abs(candle.Close - trade.StopLoss!.Value);
        Assert.Equal(direction == StrategyDirection.Long ? candle.Close + 2 * risk : candle.Close - 2 * risk, trade.TakeProfit);
        Assert.Equal(3, trade.Quantity);
        Assert.True(trade.IsComplete);
        Assert.True(trade.IsCoherent);
        Assert.False(trade.FromEngine);
        Assert.Null(scenario.Trade(null));

        // The chart reuses the manual RR object: same levels, same ratio.
        long Fixed(decimal price) => (long)(price * global::MarketData.Core.MarketDataFormat.FixedPointScale);
        var rr = ManualRiskReward.FromLevels(FuturesInstrument.Nq,
            direction == StrategyDirection.Long ? RiskRewardDirection.Long : RiskRewardDirection.Short, 3,
            trade.StartNanoseconds, trade.EndNanoseconds, Fixed(trade.Entry!.Value), Fixed(trade.StopLoss.Value), Fixed(trade.TakeProfit!.Value));
        Assert.Equal(Fixed(trade.Entry.Value), rr.EntryFixed);
        Assert.Equal(Fixed(trade.StopLoss.Value), rr.StopLossFixed);
        Assert.Equal(Fixed(trade.TakeProfit.Value), rr.TakeProfitFixed);
        Assert.Equal(3, rr.Quantity);
    }

    [Fact]
    public void AddingAComparisonKeepsTheMeaningOfTheExistingCondition()
    {
        var added = CloseAbove(5);
        var leaf = CloseAbove(1);
        var fromLeaf = leaf.And(added);
        Assert.Null(fromLeaf.Comparison);
        Assert.Equal([leaf, added], fromLeaf.Children);

        var group = StrategyCondition.All(leaf);
        Assert.Equal([leaf, added], group.And(added).Children);
        Assert.Equal(group.Id, group.And(added).Id);

        var any = StrategyCondition.Any(leaf, CloseBelow(0));
        var fromAny = any.And(added);
        Assert.False(fromAny.UseOr);
        Assert.Equal([any, added], fromAny.Children);
        Assert.Equal([leaf.Not(), added], leaf.Not().And(added).Children);
    }

    [Fact]
    public void DuplicatingAStepGivesNewIdentifiersAndKeepsTheOriginal()
    {
        var a = When("A", StrategyCondition.All(CloseAbove(1), CloseBelow(9)));
        var b = When("B", CloseAbove(1));
        var strategy = Strategy(a, b);
        var duplicated = strategy.DuplicateStep(a.Id, out var copy);

        Assert.Equal(["A", "A (copie)", "B"], duplicated.Steps.Select(s => s.Name));
        Assert.Same(copy, duplicated.Steps[1]);
        Assert.Equal(a, duplicated.Steps[0]);
        Assert.NotEqual(a.Id, copy.Id);
        Assert.Empty(a.Validation.Nodes().Select(n => n.Id).Intersect(copy.Validation.Nodes().Select(n => n.Id)));
        Assert.Equal(a.Validation.Describe(_ => "?"), copy.Validation.Describe(_ => "?"));
        Assert.Throws<InvalidOperationException>(() => strategy.DuplicateStep(Guid.NewGuid(), out _));
    }
}
