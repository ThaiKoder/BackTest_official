using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;
using O = BacktestApp.Strategy.StrategyAttemptOutcome;
using STK = BacktestApp.Strategy.StrategyTermKind;
using TK = BacktestApp.Strategy.StrategyTransitionKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyRunnerTests
{
    internal static readonly long Minute = 60_000_000_000L;
    // 13:30 UTC = 09:30 New York (daylight saving time since 2026-03-08).
    internal static readonly long T0 = StrategyTime.FromUtc(new DateTimeOffset(2026, 3, 9, 13, 30, 0, TimeSpan.Zero));

    internal static PriceActionCandle Bar(int i, decimal o, decimal h, decimal l, decimal c) => new(T0 + i * Minute, o, h, l, c, 1);

    /// <summary>Bars whose close follows <paramref name="closes"/>; open = previous close, range ± 0.25 around the body.</summary>
    internal static PriceActionCandle[] Closes(params decimal[] closes) => closes.Select((c, i) =>
    {
        decimal open = i == 0 ? c : closes[i - 1];
        return Bar(i, open, Math.Max(open, c) + 0.25m, Math.Min(open, c) - 0.25m, c);
    }).ToArray();

    internal static StrategyTerm P(PatternTermKind kind, int offset = 0) => StrategyTerm.Of(new PatternTerm(kind, Offset: offset));
    internal static StrategyCondition Cmp(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));
    internal static StrategyCondition CloseAbove(decimal level) => Cmp(P(Close), ">", StrategyTerm.Const(level));
    internal static StrategyCondition CloseBelow(decimal level) => Cmp(P(Close), "<", StrategyTerm.Const(level));

    internal static StrategyStep When(string name, StrategyCondition validation) => StrategyStep.New(name) with { Validation = validation };

    internal static PatternDocument Bullish(string name = "Haussière")
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), [])]);
        var zone = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
            new(n, CandleCharacteristic.High), new(n, CandleCharacteristic.Low));
        return doc with { Name = name, Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule), Rectangles = [zone] };
    }

    internal static StrategyRunner Run(IEnumerable<PriceActionCandle> bars, params StrategyStep[] steps) =>
        Run(bars, [], steps);

    internal static StrategyRunner Run(IEnumerable<PriceActionCandle> bars, PatternDocument[] patterns, params StrategyStep[] steps) =>
        Run(bars, StrategyDocument.New("Test") with { Steps = [.. steps] }, patterns);

    internal static StrategyRunner Run(IEnumerable<PriceActionCandle> bars, StrategyDocument strategy, PatternDocument[] patterns)
    {
        var runner = new StrategyRunner(strategy, patterns.ToDictionary(p => p.Sequence.Id),
            new PatternPresetLibrary(), FuturesInstrument.Nq, Minute);
        foreach (var bar in bars) runner.Append(bar);
        return runner;
    }

    private static long CloseOf(int bar) => T0 + (bar + 1) * Minute - 1;

    [Fact]
    public void WaitingIsNotAnAttempt_AndStepsTrueAtTheSameInstantCascade()
    {
        var runner = Run(Closes(99, 99.5m, 101, 102), When("A", CloseAbove(100)), When("B", CloseAbove(100.5m)));
        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(O.Completed, attempt.Outcome);
        Assert.Equal(1, attempt.Number);
        Assert.Equal([CloseOf(2), CloseOf(2)], attempt.Bindings.Select(b => b.ValidatedAtNanoseconds));
        Assert.Equal([TK.Started, TK.Validated, TK.Activated, TK.Validated, TK.Completed], attempt.Transitions.Select(t => t.Kind));
    }

    [Fact]
    public void TimePatternWithExplicitNewYorkZone_StartsAtTheConfiguredLocalTime()
    {
        var clock = StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.OpenOf(), StrategyTime.NewYork);
        var session = When("Séance", Cmp(clock, ">=", StrategyTerm.Clock(9, 33, StrategyTime.NewYork)));
        var runner = Run(Closes(100, 100, 100, 100, 100), session, When("Haussier", CloseAbove(100)));
        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(CloseOf(3), attempt.StartedAtNanoseconds);
        Assert.Equal(O.Active, attempt.Outcome);
    }

    [Fact]
    public void PatternEvents_AreNeverUsedBeforeTheStepActivation_ButCountAtTheSameClose()
    {
        var pattern = Bullish();
        var detection = StrategyStep.New("Détection") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        // Bullish bars: 1 (before activation), 3 (activation close: step 1 true) and 5.
        var bars = Closes(100, 101, 100.5m, 102, 101.5m, 103);
        var runner = Run(bars, [pattern], When("Au-dessus", CloseAbove(101.75m)), detection);
        // Bar 4 re-arms step 1 (false) and bar 5 starts a second attempt.
        Assert.Equal(2, runner.Attempts.Count);
        var attempt = runner.Attempts[0];
        Assert.Equal(O.Completed, attempt.Outcome);
        var retained = attempt.Bindings[1].Occurrence!;
        Assert.Equal(T0 + 3 * Minute, retained.Key.BarTimestampNanoseconds);
        Assert.Equal(CloseOf(3), attempt.Bindings[1].ValidatedAtNanoseconds);

        // Step 1 true only on bar 4: the detection of bar 3 is in the past, bar 5's counts.
        runner = Run(bars, [pattern], When("Fenêtre", Cmp(StrategyTerm.OpenOf(), "==", StrategyTerm.At(
            new DateTimeOffset(2026, 3, 9, 13, 34, 0, TimeSpan.Zero)))), detection);
        attempt = Assert.Single(runner.Attempts);
        Assert.Equal(T0 + 5 * Minute, attempt.Bindings[1].Occurrence!.Key.BarTimestampNanoseconds);
    }

    [Fact]
    public void InvalidationEndsTheAttempt_AndAStateMustBecomeFalseBeforeANewAttempt()
    {
        var first = When("Au-dessus de 100", CloseAbove(100));
        var second = When("Cassure", CloseAbove(105)) with { Invalidation = CloseBelow(100.5m) };
        // 1: start · 2: invalidated (100.25 < 100.5, still above 100) · 3: still true, no restart
        // 4: false (re-arm) · 5: new attempt · 6: validated.
        var runner = Run(Closes(99, 101, 100.25m, 101, 99, 101, 106), first, second);
        Assert.Equal(2, runner.Attempts.Count);
        var failed = runner.Attempts[0];
        Assert.Equal(O.Invalidated, failed.Outcome);
        Assert.True(failed.IsInvalid);
        Assert.Equal(second.Id, failed.EndStepId);
        Assert.Equal(CloseOf(2), failed.EndedAtNanoseconds);
        Assert.Equal(TK.Invalidated, failed.Transitions[^1].Kind);
        var success = runner.Attempts[1];
        Assert.Equal(2, success.Number);
        Assert.Equal(CloseOf(5), success.StartedAtNanoseconds);
        Assert.Equal(O.Completed, success.Outcome);
    }

    [Fact]
    public void Delays_UseSimulatedTimeAndBars()
    {
        var never = CloseAbove(1000);
        var bars = Closes(99, 101, 101, 101, 101, 101, 101);
        StrategyAttempt Expire(StrategyTimeout timeout) =>
            Assert.Single(Run(bars, When("A", CloseAbove(100)), When("B", never) with { Timeout = timeout }).Attempts);

        // Activated at the close of bar 1: bars 2 and 3 may still validate, expired at bar 4.
        var byBars = Expire(new(StrategyTimeoutKind.Bars, 2));
        Assert.Equal(O.Expired, byBars.Outcome);
        Assert.Equal(CloseOf(4), byBars.EndedAtNanoseconds);
        Assert.Contains("2 bougie", byBars.Reason);
        var byDuration = Expire(new(StrategyTimeoutKind.Duration, 2 * Minute));
        Assert.Equal(T0 + 4 * Minute, byDuration.EndedAtNanoseconds); // first instant after close(1) + 2 min: opening of bar 4
        var byDate = Expire(new(StrategyTimeoutKind.Until, T0 + 3 * Minute));
        Assert.Equal(CloseOf(3), byDate.EndedAtNanoseconds);
        Assert.Equal(O.Active, Expire(StrategyTimeout.Unlimited).Outcome);
    }

    [Fact]
    public void PersistentStep_InvalidatesWhenItStopsHolding_WhileAcquiredStepsDoNot()
    {
        var bars = Closes(99, 101, 102, 99.5m, 101);
        var persistent = Run(bars, When("A", CloseAbove(100)) with { Persistent = true }, When("B", CloseAbove(1000)));
        // Bar 3 breaks the persistent step and re-arms it; bar 4 starts a new attempt.
        Assert.Equal(2, persistent.Attempts.Count);
        var attempt = persistent.Attempts[0];
        Assert.Equal(O.Invalidated, attempt.Outcome);
        Assert.Equal(TK.PersistenceBroken, attempt.Transitions[^1].Kind);
        Assert.Equal(CloseOf(3), attempt.EndedAtNanoseconds);

        var acquired = Run(bars, When("A", CloseAbove(100)), When("B", CloseAbove(1000)));
        Assert.Equal(O.Active, Assert.Single(acquired.Attempts).Outcome);
    }

    [Fact]
    public void SimultaneousValidationAndInvalidation_FollowTheStepPolicy()
    {
        var bars = Closes(99, 101, 102);
        var step = When("B", CloseAbove(101.5m)) with { Invalidation = CloseAbove(101.75m) };
        Assert.Equal(O.Invalidated, Assert.Single(Run(bars, When("A", CloseAbove(100)), step).Attempts).Outcome);
        var validationFirst = step with { Conflict = StrategyConflictPolicy.ValidationFirst };
        Assert.Equal(O.Completed, Assert.Single(Run(bars, When("A", CloseAbove(100)), validationFirst).Attempts).Outcome);
    }

    [Fact]
    public void UnavailableDataAndErrors_AreNotMarketInvalidations()
    {
        var bars = Closes(99, 101, 101, 101);
        var missing = When("B", CloseAbove(1000)) with { Invalidation = Cmp(P(High, 50), ">", StrategyTerm.Const(0)) };
        var attempt = Assert.Single(Run(bars, When("A", CloseAbove(100)), missing).Attempts);
        Assert.Equal(O.Active, attempt.Outcome);

        var error = When("B", Cmp(StrategyTerm.Binary(STK.Divide, P(Close), StrategyTerm.Const(0)), ">", StrategyTerm.Const(1)));
        attempt = Assert.Single(Run(bars, When("A", CloseAbove(100)), error).Attempts);
        Assert.Equal(O.Active, attempt.Outcome);
        var issue = Assert.Single(attempt.Transitions, t => t.Kind == TK.Issue);
        Assert.Equal("Division par zéro.", issue.Detail);
    }

    [Fact]
    public void OpeningSteps_AreEvaluatedAtTheOpenWithOnlyTheOpenPrice()
    {
        var bars = new[] { Bar(0, 100, 101, 99, 100.5m), Bar(1, 100.5m, 103, 100, 102), Bar(2, 102.5m, 103, 102, 102.75m) };
        var gap = When("Ouverture au-dessus", Cmp(P(Open), ">", StrategyTerm.Const(102.25m))) with { Mode = StrategyEvaluationMode.OnBarOpen };
        var attempt = Assert.Single(Run(bars, When("A", CloseAbove(101)), gap).Attempts);
        Assert.Equal(O.Completed, attempt.Outcome);
        Assert.Equal(T0 + 2 * Minute, attempt.Bindings[1].ValidatedAtNanoseconds);
    }

    [Fact]
    public void ConditionEvents_RequireAnEdgeAfterActivation()
    {
        var edge = When("Repasse au-dessus", CloseAbove(100.5m)) with { Signal = StrategySignalKind.Event };
        // Already above 100.5 before the activation (bar 1), activated at bar 2 without edge:
        // waits for a fall (bar 3) and a new rise (bar 4).
        var runner = Run(Closes(99, 100.6m, 101, 100, 101), When("A", CloseAbove(100.75m)), edge);
        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal(CloseOf(2), attempt.StartedAtNanoseconds);
        Assert.Equal(CloseOf(4), attempt.Bindings[1].ValidatedAtNanoseconds);
        // An edge at the activation instant itself counts (same-instant cascade).
        attempt = Run(Closes(99, 101), When("A", CloseAbove(100.75m)), edge).Attempts.Single();
        Assert.Equal(O.Completed, attempt.Outcome);
    }

    [Fact]
    public void Rewind_KeepsTheEarlierStateAndReplaysIdentically()
    {
        var pattern = Bullish();
        var steps = new[]
        {
            When("A", CloseAbove(100)),
            StrategyStep.New("Détection") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event },
            When("Retour", Cmp(P(Low), "<=", StrategyTerm.Object(StrategyTerm.FromStep(Guid.Empty, pattern.Sequence.Id),
                pattern.Rectangles[0].Id, StrategyObjectField.Top)))
        };
        steps[2] = steps[2] with
        {
            Validation = Cmp(P(Low), "<=", StrategyTerm.Object(StrategyTerm.FromStep(steps[1].Id, pattern.Sequence.Id),
                pattern.Rectangles[0].Id, StrategyObjectField.Top)),
            Invalidation = CloseBelow(99)
        };
        var bars = Closes(99, 101, 102, 103, 101.5m, 98, 101, 102, 104, 103, 102.5m, 101);
        static string Shape(IReadOnlyList<StrategyAttempt> attempts) => string.Join(" | ", attempts.Select(a =>
            $"{a.Number}:{a.Outcome}:{a.StartedAtNanoseconds}:{string.Join(",", a.Transitions.Select(t => $"{t.Kind}@{t.TimeNanoseconds}"))}"));

        var full = Run(bars, [pattern], steps);
        Assert.True(full.Attempts.Count >= 2, Shape(full.Attempts));
        var runner = Run(bars, [pattern], steps);
        runner.Rewind(5);
        Assert.Equal(Shape(Run(bars.Take(5), [pattern], steps).Attempts), Shape(runner.Attempts));
        foreach (var bar in bars.Skip(5)) runner.Append(bar);
        Assert.Equal(Shape(full.Attempts), Shape(runner.Attempts));
    }

    [Fact]
    public void AStrategyWithDiagnostics_IsNotExecuted()
    {
        var pattern = Bullish();
        var orphan = StrategyStep.New("Détection") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        Assert.Contains("non exécutable", Assert.Throws<InvalidOperationException>(() => Run([], [], orphan)).Message);
    }
}
