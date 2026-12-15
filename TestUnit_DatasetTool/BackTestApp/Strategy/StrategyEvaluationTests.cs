using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;
using STK = BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyEvaluationTests
{
    private const string NewYork = StrategyTime.NewYork;
    private static readonly long Minute = 60_000_000_000L;

    private static long Ns(int year, int month, int day, int hour, int minute) =>
        StrategyTime.FromUtc(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero));

    private static PriceActionCandle Bar(long open, decimal o, decimal h, decimal l, decimal c) => new(open, o, h, l, c, 1);

    private static StrategyMarketContext Context(PatternPresetLibrary? presets = null) =>
        new(presets ?? new PatternPresetLibrary(), FuturesInstrument.Nq, Minute);

    private static StrategyCondition Compare(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));

    private static StrategyCondition NewYorkWindow() => StrategyCondition.All(
        Compare(StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.Now(), NewYork), ">=", StrategyTerm.Clock(9, 30, NewYork)),
        Compare(StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.Now(), NewYork), "<", StrategyTerm.Clock(11, 0, NewYork)));

    private static StrategyCondition PriceAbove(PatternTerm left, PatternTerm right) =>
        Compare(StrategyTerm.Of(left), ">", StrategyTerm.Of(right));

    private static PatternTerm Preset(PatternPresetLibrary library, string name, int offset = 0) =>
        new(PatternTermKind.Preset, Reference: library.Items.Single(p => p.Name == name).Id, Offset: offset);

    // ───────────── evaluation at the opening ─────────────

    [Fact]
    public void TimeCondition_IsTrueAtTheOpeningWithoutWaitingForTheClose()
    {
        // Monday 9 March 2026 (EDT): the 09:30 New York bar opens at 13:30:00 UTC.
        var window = NewYorkWindow();
        StrategyExpressionEvaluator.Check(window, new PatternPresetLibrary(), StrategyEvaluationMode.OnBarOpen);
        long open = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] closed = [Bar(open - Minute, 100, 101, 99, 100)];
        var context = Context();
        var evaluator = new StrategyExpressionEvaluator(context);

        context.MoveToBarOpen(open, 100.25m, 1, i => closed[^(i + 1)]);
        Assert.True(evaluator.Evaluate(window).Value);
        Assert.Equal(open, context.CurrentTimeNanoseconds);

        // At the close of the previous (09:29) bar the window was not open yet.
        context.MoveTo(open - 1, 1, i => closed[^(i + 1)]);
        Assert.False(evaluator.Evaluate(window).Value);
    }

    [Fact]
    public void TimePattern_NeedsNoOhlcAndWorksWithoutAnyBar()
    {
        var context = Context();
        var evaluator = new StrategyExpressionEvaluator(context);
        context.MoveToBarOpen(Ns(2026, 3, 9, 14, 0), 100m, 0, _ => throw new InvalidOperationException());
        Assert.True(evaluator.Evaluate(NewYorkWindow()).Value);
        context.MoveTo(Ns(2026, 3, 9, 16, 0), 0, _ => throw new InvalidOperationException());
        Assert.False(evaluator.Evaluate(NewYorkWindow()).Value);
    }

    [Fact]
    public void AtTheOpening_OnlyOpenAndOpenTimeOfN_AreAccepted()
    {
        var library = new PatternPresetLibrary();
        void Accepted(StrategyCondition condition) =>
            StrategyExpressionEvaluator.Check(condition, library, StrategyEvaluationMode.OnBarOpen);
        void Refused(StrategyCondition condition)
        {
            Assert.Throws<InvalidOperationException>(() =>
                StrategyExpressionEvaluator.Check(condition, library, StrategyEvaluationMode.OnBarOpen));
            // The same condition is valid once N is closed.
            StrategyExpressionEvaluator.Check(condition, library, StrategyEvaluationMode.OnBarClose);
        }

        Accepted(PriceAbove(new(Open), new(Close, Offset: 1)));
        Accepted(PriceAbove(new(Open), Preset(library, "Range", 1)));
        Accepted(PriceAbove(new(Open), new(Average, new(Close, Offset: 1), new(Constant, Value: 3))));
        Accepted(Compare(StrategyTerm.OpenOf(), ">", StrategyTerm.CloseOf(1)));

        Refused(PriceAbove(new(High), new(Open)));
        Refused(PriceAbove(new(Close), new(Open)));
        Refused(PriceAbove(new(Open), Preset(library, "Body")));
        Refused(PriceAbove(new(Open), Preset(library, "ATR")));
        Refused(PriceAbove(new(Open), new(Average, new(Close), new(Constant, Value: 3))));
        Refused(Compare(StrategyTerm.CloseOf(), ">", StrategyTerm.OpenOf()));
    }

    [Fact]
    public void FieldsOfN_FollowPresetsAnchorsAndAverages()
    {
        var library = new PatternPresetLibrary();
        var anchored = new PatternPreset(Guid.NewGuid(), "AnchoredClose", new(Close, FromN: true));
        library.Save(anchored);

        Assert.Equal([High, Low], StrategyPriceReads.FieldsOfN(Preset(library, "Range"), library).Order());
        Assert.Empty(StrategyPriceReads.FieldsOfN(Preset(library, "Range", 1), library));
        Assert.Equal([Open, Close], StrategyPriceReads.FieldsOfN(Preset(library, "Body"), library).Order());
        // An anchored reference reads N wherever the preset is evaluated.
        Assert.Equal([Close], StrategyPriceReads.FieldsOfN(
            new(PatternTermKind.Preset, Reference: anchored.Id, Offset: 2), library));
        Assert.Equal([Close], StrategyPriceReads.FieldsOfN(
            new(Average, new(PatternTermKind.Preset, Reference: anchored.Id, Offset: 1), new(Constant, Value: 3)), library));
    }

    [Fact]
    public void AtTheOpening_UnvalidatedReadsOfNAreUnavailableAtRunTime()
    {
        long open = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] closed = [Bar(open - Minute, 100m, 102m, 98m, 101m)];
        var context = Context();
        var evaluator = new StrategyExpressionEvaluator(context);
        context.MoveToBarOpen(open, 101.5m, 1, i => closed[^(i + 1)]);

        Assert.Equal(101.5m, evaluator.Evaluate(StrategyTerm.Of(new(Open))).Value!.Value.Number);
        Assert.Equal(101m, evaluator.Evaluate(StrategyTerm.Of(new(Close, Offset: 1))).Value!.Value.Number);
        Assert.Equal(StrategyValue.OfTimestamp(open), evaluator.Evaluate(StrategyTerm.OpenOf()).Value);
        Assert.Equal(StrategyValue.OfTimestamp(open - 1), evaluator.Evaluate(StrategyTerm.CloseOf(1)).Value);
        foreach (var unavailable in new[]
        {
            StrategyTerm.Of(new(High)), StrategyTerm.Of(new(Close)), StrategyTerm.Of(new(Low)), StrategyTerm.CloseOf()
        })
        {
            var result = evaluator.Evaluate(unavailable);
            Assert.Null(result.Value);
            Assert.True(result.Missing);
        }
    }

    [Fact]
    public void Opening_RefusesAPreviousBarThatIsNotClosedYet()
    {
        long open = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] closed = [Bar(open, 100, 101, 99, 100)];
        Assert.Throws<InvalidOperationException>(() =>
            Context().MoveToBarOpen(open + Minute / 2, 100m, 1, i => closed[^(i + 1)]));
        Context().MoveToBarOpen(open + Minute, 100m, 1, i => closed[^(i + 1)]);
    }

    // ───────────── patterns of Price Action Studio as events ─────────────

    private static PatternDocument Bullish(bool withRectangle = false)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var id = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(id, new(Close), ">", new(Open)), [])]);
        doc = doc with { Name = "Bullish", Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule) };
        return withRectangle
            ? doc with
            {
                Rectangles = [new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                    new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low))
                    { Options = new() { Width = WidthMode.OpenRight } }]
            }
            : doc;
    }

    private static PriceActionCandle[] Series(long start, int count) => Enumerable.Range(0, count)
        .Select(i => i % 3 == 1 ? Bar(start + i * Minute, 100, 103, 99, 102) : Bar(start + i * Minute, 102, 103, 99, 100))
        .ToArray();

    private static List<(int Index, StrategyEvent Detection)> DetectAll(StrategyPatternDetector detector,
        IReadOnlyList<PriceActionCandle> bars)
    {
        var found = new List<(int, StrategyEvent)>();
        var context = Context();
        for (int n = 0; n < bars.Count; n++)
        {
            int last = n;
            context.MoveTo(context.CloseTimeOf(bars[n]), n + 1, i => bars[last - i]);
            if (detector.Detect(context, out var detection).Value == true) found.Add((n, detection!.Value));
        }
        return found;
    }

    [Fact]
    public void PatternDetector_MatchesTheChartDetectionExactly()
    {
        var bars = Series(Ns(2026, 3, 9, 13, 30), 30);
        var document = Bullish(withRectangle: true);
        var detector = new StrategyPatternDetector(document);
        var detections = DetectAll(detector, bars);

        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(document);
        foreach (var bar in bars) session.Append(bar);

        Assert.Equal(runtime.Occurrences.Ranks, detections.Select(d => d.Index));
        Assert.Equal(10, detections.Count);
        Assert.All(detections, d =>
        {
            Assert.Equal(document.Sequence.Id, d.Detection.Key.DefinitionId);
            Assert.Equal(bars[d.Index].TimestampNanoseconds, d.Detection.Key.BarTimestampNanoseconds);
            Assert.Equal(0, d.Detection.Key.Ordinal);
            Assert.Equal(bars[d.Index].TimestampNanoseconds + Minute - 1, d.Detection.AvailableAtNanoseconds);
        });
    }

    [Fact]
    public void PatternDetector_NeedsNoDrawing_IsDeterministic_AndRanksEqualTimestamps()
    {
        long t = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] bars =
        [
            Bar(t, 100, 103, 99, 102), Bar(t, 100, 103, 99, 102), Bar(t + Minute, 102, 103, 99, 100)
        ];
        var detector = new StrategyPatternDetector(Bullish());
        var first = DetectAll(detector, bars);
        var again = DetectAll(new StrategyPatternDetector(Bullish() with { }), bars);

        Assert.Equal([0, 1], first.Select(d => d.Detection.Key.Ordinal));
        Assert.Equal(first.Select(d => (d.Index, d.Detection.Key.BarTimestampNanoseconds, d.Detection.Key.Ordinal)),
            again.Select(d => (d.Index, d.Detection.Key.BarTimestampNanoseconds, d.Detection.Key.Ordinal)));
        Assert.NotEqual(first[0].Detection.Key, first[1].Detection.Key);
    }

    [Fact]
    public void PatternDetector_RefusesTheOpeningAndReportsMissingHistory()
    {
        var detector = new StrategyPatternDetector(Bullish());
        var context = Context();
        context.MoveTo(Ns(2026, 3, 9, 13, 30), 0, _ => throw new InvalidOperationException());
        var empty = detector.Detect(context, out var none);
        Assert.Null(empty.Value);
        Assert.True(empty.Missing);
        Assert.Null(none);

        context.MoveToBarOpen(Ns(2026, 3, 9, 13, 30), 100m, 0, _ => throw new InvalidOperationException());
        Assert.Throws<InvalidOperationException>(() => detector.Detect(context, out _));
    }

    // ───────────── events and states ─────────────

    [Fact]
    public void State_TriggersOnceWhileTrue_AndRearmsOnlyAfterBecomingFalse()
    {
        var window = NewYorkWindow();
        var context = Context();
        var evaluator = new StrategyExpressionEvaluator(context);
        var latch = new StrategyStateLatch();
        var triggers = new List<long>();

        // Two sessions, every minute from 09:00 to 11:30 New York (13:00–15:30 UTC in March after the switch).
        foreach (int day in new[] { 9, 10 })
            for (long now = Ns(2026, 3, day, 13, 0); now <= Ns(2026, 3, day, 15, 30); now += Minute)
            {
                context.MoveTo(now, 0, _ => default);
                if (latch.Observe(evaluator.Evaluate(window)))
                {
                    triggers.Add(now);
                    latch.Consume();
                }
            }

        Assert.Equal([Ns(2026, 3, 9, 13, 30), Ns(2026, 3, 10, 13, 30)], triggers);
    }

    [Fact]
    public void State_AlreadyTrueAtTheStartOfTheBacktest_CanTrigger()
    {
        var latch = new StrategyStateLatch();
        Assert.True(latch.Observe(new(true)));
        latch.Consume();
        Assert.False(latch.Observe(new(true)));
        // An unavailable observation is not "false": it does not re-arm.
        Assert.False(latch.Observe(new(null, "indisponible", true)));
        Assert.False(latch.Observe(new(true)));
        Assert.False(latch.Observe(new(false)));
        Assert.True(latch.Observe(new(true)));
    }

    [Fact]
    public void Event_IsNeverUsedRetroactivelyNorTwice_AndRewindForgetsLaterConsumptions()
    {
        var ledger = new StrategyEventLedger();
        long t = Ns(2026, 3, 9, 13, 30);
        var early = new StrategyEvent(new(Guid.NewGuid(), t, 0), t + Minute - 1);
        var late = new StrategyEvent(new(early.Key.DefinitionId, t + Minute, 0), t + 2 * Minute - 1);

        // A step activated after the event cannot use it.
        Assert.False(ledger.TryConsume(early, activationNanoseconds: t + Minute, nowNanoseconds: t + Minute));
        // Activation at the same instant (cascade) can.
        Assert.True(ledger.TryConsume(late, activationNanoseconds: late.AvailableAtNanoseconds,
            nowNanoseconds: late.AvailableAtNanoseconds));
        Assert.False(ledger.TryConsume(late, late.AvailableAtNanoseconds, late.AvailableAtNanoseconds));

        ledger.Rewind(late.AvailableAtNanoseconds - 1);
        Assert.Equal(0, ledger.Count);
        Assert.True(ledger.IsUsable(late, late.AvailableAtNanoseconds));
    }

    [Fact]
    public void ConditionBlock_IsUserDefinedAndValidatedForItsMode()
    {
        var library = new PatternPresetLibrary();
        var block = new StrategyConditionBlock(Guid.NewGuid(), "New York Trading Window", "",
            StrategyEvaluationMode.OnBarOpen, NewYorkWindow());
        block.Validate(library);

        Assert.Throws<InvalidOperationException>(() => (block with
        {
            Condition = StrategyCondition.All(NewYorkWindow(), PriceAbove(new(Close), new(Open)))
        }).Validate(library));
        (block with
        {
            Mode = StrategyEvaluationMode.OnBarClose,
            Condition = StrategyCondition.All(NewYorkWindow(), PriceAbove(new(Close), new(Open)))
        }).Validate(library);
        Assert.Throws<InvalidOperationException>(() => (block with { Name = " " }).Validate(library));
        Assert.Throws<InvalidOperationException>(() => (block with { Mode = (StrategyEvaluationMode)42 }).Validate(library));
    }
}
