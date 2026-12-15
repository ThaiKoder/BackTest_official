using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;
using F = BacktestApp.Strategy.StrategyObjectField;
using STK = BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyRectangleTests
{
    private static readonly long Minute = 60_000_000_000L;
    private static readonly long T0 = StrategyTime.FromUtc(new DateTimeOffset(2026, 3, 9, 13, 30, 0, TimeSpan.Zero));

    private static PriceActionCandle Bar(int i, decimal o, decimal h, decimal l, decimal c) => new(T0 + i * Minute, o, h, l, c, 1);

    // Bullish N creates a detection. Zone A spans N − 2 → N between Low(N) and High(N).
    // Zone B spans N → N + 1 extended by two bars, between Close(N) and High(N).
    private sealed record Setup(PatternDocument Document, Guid ZoneA, Guid ZoneB, Guid Open);

    private static Setup Pattern()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), [])]);
        PatternRectangle Zone(int left, int right, CandleCharacteristic bottom, RectangleOptions? options = null) =>
            new(Guid.NewGuid(), RectangleAnchors.Left, left, right, new(n, CandleCharacteristic.High), new(n, bottom))
            { Options = options ?? new() };
        var a = Zone(-2, 0, CandleCharacteristic.Low);
        var b = Zone(0, 1, CandleCharacteristic.Close, new() { Right = new(ExtensionMode.Bars, 2) });
        var open = Zone(0, 1, CandleCharacteristic.Low, new() { Width = WidthMode.OpenRight });
        doc = doc with
        {
            Name = "Zone", Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule),
            Rectangles = [a, b, open]
        };
        return new(doc, a.Id, b.Id, open.Id);
    }

    private static readonly PriceActionCandle[] Series =
    [
        Bar(0, 100m, 101m, 99m, 99.5m),
        Bar(1, 99.5m, 100m, 98m, 98.5m),
        Bar(2, 98.5m, 102m, 98m, 101.5m),     // detection: A = [98; 102], B = [101.5; 102]
        Bar(3, 101.5m, 101.8m, 100m, 100.5m), // close and whole candle inside A
        Bar(4, 100.5m, 100.7m, 96m, 97m),     // close below A, candle intersects A
        Bar(5, 97m, 97.5m, 95m, 95.5m),       // candle entirely below A
        Bar(6, 103.5m, 104m, 103m, 103.2m)    // candle entirely above A
    ];

    private static (StrategyPatternFeed Feed, StrategyExpressionEvaluator Evaluator, StrategyMarketContext Context)
        Through(int lastIndex, Setup setup)
    {
        var feed = new StrategyPatternFeed([setup.Document], Minute);
        for (int i = 0; i <= lastIndex; i++) feed.Append(Series[i]);
        var context = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, Minute) { Occurrences = feed };
        var bars = feed.Bars;
        context.MoveTo(context.CloseTimeOf(bars[^1]), bars.Count, i => bars[bars.Count - 1 - i]);
        return (feed, new StrategyExpressionEvaluator(context), context);
    }

    private static StrategyOccurrenceReference Latest(Setup setup, int back = 0) => new(setup.Document.Sequence.Id, Back: back);
    private static StrategyTerm Field(Setup setup, Guid drawing, F field, bool live = false) =>
        StrategyTerm.Object(Latest(setup), drawing, field, live);
    private static StrategyTerm Price(PatternTermKind kind) => StrategyTerm.Of(new PatternTerm(kind));
    private static StrategyCondition Cmp(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));

    private static bool? Truth(StrategyExpressionEvaluator evaluator, StrategyCondition condition)
    {
        StrategyExpressionEvaluator.Check(condition, new PatternPresetLibrary());
        return evaluator.Evaluate(condition).Value;
    }

    private static StrategyValue Value(StrategyExpressionEvaluator evaluator, StrategyTerm term)
    {
        var result = evaluator.Evaluate(term);
        Assert.True(result.Value.HasValue, result.Label);
        return result.Value!.Value;
    }

    // ───────────── characteristics ─────────────

    [Fact]
    public void RectangleCharacteristics_ComeFromBusinessCoordinates()
    {
        var setup = Pattern();
        var (_, evaluator, _) = Through(3, setup);
        decimal Number(F field) => Value(evaluator, Field(setup, setup.ZoneA, field)).Number;
        long Time(F field) => Value(evaluator, Field(setup, setup.ZoneA, field)).Integer;

        Assert.Equal(102m, Number(F.Top));
        Assert.Equal(98m, Number(F.Bottom));
        Assert.Equal(102m, Number(F.InitialTop));
        Assert.Equal(98m, Number(F.InitialBottom));
        Assert.Equal(100m, Number(F.Midpoint));
        Assert.Equal(4m, Number(F.Height));
        Assert.Equal(16m, Number(F.HeightTicks));
        Assert.Equal(T0, Time(F.Start));
        Assert.Equal(T0 + 2 * Minute, Time(F.End));
        Assert.Equal(T0 + Minute, Time(F.MidTime));
        Assert.Equal(StrategyValue.OfDuration(2 * Minute), Value(evaluator, Field(setup, setup.ZoneA, F.Duration)));
        // Occurrence level: N opened at T0 + 2 min and was known at its close.
        Assert.Equal(T0 + 2 * Minute, Value(evaluator, StrategyTerm.OccurrenceField(Latest(setup), F.BarTime)).Integer);
        Assert.Equal(T0 + 3 * Minute - 1, Value(evaluator, StrategyTerm.OccurrenceField(Latest(setup), F.DetectedAt)).Integer);
        // Distances and offsets with the generic operators.
        Assert.Equal(0.5m, Value(evaluator, StrategyTerm.Unary(STK.Absolute,
            StrategyTerm.Binary(STK.Subtract, Price(Close), Field(setup, setup.ZoneA, F.Midpoint)))).Number);
        Assert.Equal(96.75m, Value(evaluator, StrategyTerm.Binary(STK.Subtract, Field(setup, setup.ZoneA, F.Bottom),
            StrategyTerm.Binary(STK.Multiply, StrategyTerm.Const(5), new StrategyTerm(STK.TickSize)))).Number);
        Assert.Equal(-1.5m, Value(evaluator, StrategyTerm.Binary(STK.Subtract, Price(Close), Field(setup, setup.ZoneA, F.Top))).Number);
    }

    [Fact]
    public void SeveralDrawingsOfOneOccurrence_AreSelectedByTheirStableIdentifier()
    {
        var setup = Pattern();
        var (feed, evaluator, _) = Through(3, setup);
        Assert.Equal(98m, Value(evaluator, Field(setup, setup.ZoneA, F.Bottom)).Number);
        Assert.Equal(101.5m, Value(evaluator, Field(setup, setup.ZoneB, F.Bottom)).Number);
        var occurrence = Assert.Single(feed.OccurrencesOf(setup.Document.Sequence.Id));
        Assert.Equal(3, occurrence.Objects.Length);
        Assert.All(occurrence.Objects, o => Assert.Equal(StrategyObjectShape.Rectangle, o.Shape));
    }

    // ───────────── Y axis ─────────────

    private static StrategyCondition Inside(Setup s, PatternTermKind price) => StrategyCondition.All(
        Cmp(Price(price), ">=", Field(s, s.ZoneA, F.Bottom)), Cmp(Price(price), "<=", Field(s, s.ZoneA, F.Top)));
    private static StrategyCondition Outside(Setup s) => StrategyCondition.Any(
        Cmp(Price(Close), "<", Field(s, s.ZoneA, F.Bottom)), Cmp(Price(Close), ">", Field(s, s.ZoneA, F.Top)));
    private static StrategyCondition FullyInside(Setup s) => StrategyCondition.All(
        Cmp(Price(High), "<=", Field(s, s.ZoneA, F.Top)), Cmp(Price(Low), ">=", Field(s, s.ZoneA, F.Bottom)));
    private static StrategyCondition Intersects(Setup s) => StrategyCondition.All(
        Cmp(Price(High), ">=", Field(s, s.ZoneA, F.Bottom)), Cmp(Price(Low), "<=", Field(s, s.ZoneA, F.Top)));
    private static StrategyCondition Above(Setup s) => Cmp(Price(Low), ">", Field(s, s.ZoneA, F.Top));
    private static StrategyCondition Below(Setup s) => Cmp(Price(High), "<", Field(s, s.ZoneA, F.Bottom));

    [Theory]
    //          bar  inside outside fully  intersects above  below
    [InlineData(3, true, false, true, true, false, false)]
    [InlineData(4, false, true, false, true, false, false)]
    [InlineData(5, false, true, false, false, false, true)]
    [InlineData(6, false, true, false, false, true, false)]
    public void PriceAxisConditions_AreBuiltFromGenericOperators(int bar, bool inside, bool outside, bool fully,
        bool intersects, bool above, bool below)
    {
        var s = Pattern();
        var (_, evaluator, _) = Through(bar, s);
        Assert.Equal(inside, Truth(evaluator, Inside(s, Close)));
        Assert.Equal(outside, Truth(evaluator, Outside(s)));
        Assert.Equal(fully, Truth(evaluator, FullyInside(s)));
        Assert.Equal(intersects, Truth(evaluator, Intersects(s)));
        Assert.Equal(above, Truth(evaluator, Above(s)));
        Assert.Equal(below, Truth(evaluator, Below(s)));
        // BodyHigh(N) and BodyLow(N) come from the existing presets.
        var library = new PatternPresetLibrary();
        var bodyHigh = StrategyTerm.Of(new PatternTerm(Preset, Reference: library.Items.Single(p => p.Name == "BodyHigh").Id));
        Assert.Equal(Series[bar].Open <= 102m && Series[bar].Close <= 102m,
            Truth(evaluator, Cmp(bodyHigh, "<=", Field(s, s.ZoneA, F.Top))));
    }

    // ───────────── X axis and combinations ─────────────

    [Fact]
    public void TimeAxisConditions_CompareInstantsWithTheRectangleBounds()
    {
        var s = Pattern();
        var (_, evaluator, _) = Through(3, s);
        var now = StrategyTerm.Now();
        Assert.True(Truth(evaluator, Cmp(now, ">", Field(s, s.ZoneA, F.End))));
        Assert.False(Truth(evaluator, Cmp(now, "<", Field(s, s.ZoneA, F.Start))));
        Assert.False(Truth(evaluator, StrategyCondition.All(
            Cmp(now, ">=", Field(s, s.ZoneA, F.Start)), Cmp(now, "<=", Field(s, s.ZoneA, F.End)))));
        Assert.True(Truth(evaluator, StrategyCondition.Any(
            Cmp(now, "<", Field(s, s.ZoneA, F.Start)), Cmp(now, ">", Field(s, s.ZoneA, F.End)))));
        Assert.Equal(StrategyValue.OfDuration(4 * Minute - 1),
            Value(evaluator, StrategyTerm.Binary(STK.Subtract, now, Field(s, s.ZoneA, F.Start))));
        Assert.Equal(StrategyValue.OfDuration(2 * Minute - 1),
            Value(evaluator, StrategyTerm.Binary(STK.Subtract, now, Field(s, s.ZoneA, F.End))));
        // Bar interval against the rectangle interval: N opens after A ends.
        Assert.True(Truth(evaluator, Cmp(StrategyTerm.OpenOf(), ">", Field(s, s.ZoneA, F.End))));
        // N − 1 (the detection bar) opened inside A and closed after its end: partial intersection.
        Assert.True(Truth(evaluator, StrategyCondition.All(
            Cmp(StrategyTerm.OpenOf(1), "<=", Field(s, s.ZoneA, F.End)),
            Cmp(StrategyTerm.CloseOf(1), ">", Field(s, s.ZoneA, F.End)))));
    }

    [Fact]
    public void PriceAndTimeAxes_AreIndependentAndFreelyCombined()
    {
        var s = Pattern();
        var (_, evaluator, _) = Through(3, s);
        // Inside the price zone, but after the rectangle has ended.
        Assert.True(Truth(evaluator, StrategyCondition.All(Inside(s, Close),
            Cmp(StrategyTerm.CloseOf(), ">", Field(s, s.ZoneA, F.End)))));
        Assert.False(Truth(evaluator, StrategyCondition.All(Inside(s, Close),
            Cmp(StrategyTerm.CloseOf(), "<=", Field(s, s.ZoneA, F.End)))));
        // A price-only condition does not depend on time, and conversely.
        Assert.True(Truth(evaluator, Inside(s, Close)));
        Assert.True(Truth(evaluator, Cmp(StrategyTerm.Now(), ">", Field(s, s.ZoneA, F.End))));
    }

    // ───────────── availability ─────────────

    [Fact]
    public void CapturedAndLiveStates_AreDistinct_AndUnknownBoundsAreUnavailable()
    {
        var s = Pattern();
        var (_, early, _) = Through(3, s);
        // B ends two bars after N + 1: unknown until bar 5 closes, whatever the state read.
        Assert.True(early.Evaluate(Field(s, s.ZoneB, F.End, live: true)).Missing);
        Assert.True(early.Evaluate(Field(s, s.ZoneB, F.End)).Missing);

        var (_, late, _) = Through(5, s);
        Assert.Equal(T0 + 5 * Minute, Value(late, Field(s, s.ZoneB, F.End, live: true)).Integer);
        // The capture made at the detection never receives the later extension.
        Assert.True(late.Evaluate(Field(s, s.ZoneB, F.End)).Missing);
        Assert.Equal(StrategyValue.OfDuration(3 * Minute), Value(late, Field(s, s.ZoneB, F.Duration, live: true)));
        Assert.True(late.Evaluate(StrategyCondition.All(
            Cmp(StrategyTerm.OpenOf(), ">=", Field(s, s.ZoneB, F.Start, live: true)),
            Cmp(StrategyTerm.OpenOf(), "<=", Field(s, s.ZoneB, F.End, live: true)))).Value);

        // An open side has no date.
        var open = late.Evaluate(Field(s, s.Open, F.End, live: true));
        Assert.True(open.Missing);
        Assert.Contains("ouverte", open.Error);
    }

    [Fact]
    public void BeforeAnyDetection_TheRectangleIsUnavailableNotFalse()
    {
        var s = Pattern();
        var (_, evaluator, _) = Through(1, s);
        var result = evaluator.Evaluate(Inside(s, Close));
        Assert.Null(result.Value);
        Assert.True(result.Missing);
    }

    // ───────────── occurrences and display limit ─────────────

    [Fact]
    public void OlderOccurrences_StayUsableWhateverTheChartDisplayLimit()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), [])]);
        var zone = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
            new(n, CandleCharacteristic.High), new(n, CandleCharacteristic.Low)) { Options = new() { Width = WidthMode.OpenRight } };
        doc = doc with { Name = "Bull", Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule), Rectangles = [zone] };
        var bars = Enumerable.Range(0, 30).Select(i => i % 3 == 0
            ? new PriceActionCandle(T0 + i * Minute, 100, 110 + i, 90, 105, 1)
            : new PriceActionCandle(T0 + i * Minute, 105, 106, 99, 100, 1)).ToArray();

        var feed = new StrategyPatternFeed([doc], Minute);
        foreach (var bar in bars) feed.Append(bar);
        var chart = new PatternRectangleSession(Minute);
        var runtime = chart.Configure(doc);
        foreach (var bar in bars) chart.Append(bar);

        var occurrences = feed.OccurrencesOf(doc.Sequence.Id);
        Assert.Equal(runtime.Occurrences.Ranks, occurrences.Select(o => o.Rank));
        // A chart limited to three occurrences no longer draws the first one…
        Assert.True(runtime.Occurrences.FirstDisplayed(3) > occurrences[0].Rank);
        // …but the strategy still reads it.
        var context = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, Minute) { Occurrences = feed };
        context.MoveTo(context.CloseTimeOf(bars[^1]), bars.Length, i => bars[^(i + 1)]);
        var evaluator = new StrategyExpressionEvaluator(context);
        var oldest = new StrategyOccurrenceReference(doc.Sequence.Id, Back: occurrences.Count - 1);
        Assert.Equal(110m, Value(evaluator, StrategyTerm.Object(oldest, zone.Id, F.Top)).Number);
        Assert.Equal(110m + 27, Value(evaluator, StrategyTerm.Object(new(doc.Sequence.Id), zone.Id, F.Top)).Number);
        Assert.True(evaluator.Evaluate(StrategyTerm.Object(oldest with { Back = occurrences.Count }, zone.Id, F.Top)).Missing);
    }

    [Fact]
    public void ObjectReferences_AreValidatedBeforeEvaluation()
    {
        var presets = new PatternPresetLibrary();
        var pattern = new StrategyOccurrenceReference(Guid.NewGuid());
        void Refused(StrategyTerm term) =>
            Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(term, presets));

        Refused(new StrategyTerm(STK.ObjectField, Occurrence: pattern, Field: F.Top));
        Refused(StrategyTerm.Object(pattern, Guid.NewGuid(), F.BarTime));
        Refused(StrategyTerm.Object(pattern with { PatternId = Guid.Empty }, Guid.NewGuid(), F.Top));
        Refused(StrategyTerm.Object(pattern with { Back = -1 }, Guid.NewGuid(), F.Top));
        Refused(StrategyTerm.Object(pattern with { Selector = StrategyOccurrenceSelector.Step }, Guid.NewGuid(), F.Top));
        Assert.Equal(new StrategyType(StrategyValueKind.Timestamp),
            StrategyExpressionEvaluator.TypeOf(StrategyTerm.Object(pattern, Guid.NewGuid(), F.Start), presets));
        Assert.Equal(new StrategyType(StrategyValueKind.Duration),
            StrategyExpressionEvaluator.TypeOf(StrategyTerm.Object(pattern, Guid.NewGuid(), F.Duration), presets));
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.Check(new StrategyComparison(
            StrategyTerm.Object(pattern, Guid.NewGuid(), F.Top), ">", StrategyTerm.Now()), presets));
    }
}
