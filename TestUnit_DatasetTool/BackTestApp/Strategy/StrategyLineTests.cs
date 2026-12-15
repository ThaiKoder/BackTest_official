using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;
using E = BacktestApp.Strategy.StrategyLineExtension;
using F = BacktestApp.Strategy.StrategyObjectField;
using STK = BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyLineTests
{
    private static readonly long Minute = 60_000_000_000L;
    private static readonly long T0 = StrategyTime.FromUtc(new DateTimeOffset(2026, 3, 9, 13, 30, 0, TimeSpan.Zero));

    // ───────────── geometry ─────────────

    private static decimal? At(StrategyLineGeometry line, long time, E extension = E.None) =>
        line.PriceAt(time, extension, out _);

    [Fact]
    public void PriceAt_InterpolatesHorizontalAscendingDescendingAndSwappedLines()
    {
        var horizontal = new StrategyLineGeometry(T0, 100m, T0 + 10 * Minute, 100m);
        var ascending = new StrategyLineGeometry(T0, 100m, T0 + 10 * Minute, 110m);
        var descending = new StrategyLineGeometry(T0, 110m, T0 + 10 * Minute, 100m);
        var swapped = new StrategyLineGeometry(T0 + 10 * Minute, 110m, T0, 100m);

        Assert.Equal(100m, At(horizontal, T0 + 3 * Minute));
        Assert.Equal(103m, At(ascending, T0 + 3 * Minute));
        Assert.Equal(107m, At(descending, T0 + 3 * Minute));
        Assert.Equal(103m, At(swapped, T0 + 3 * Minute));
        Assert.Equal(100m, At(ascending, T0));
        Assert.Equal(110m, At(ascending, T0 + 10 * Minute));
        Assert.Equal(1m, ascending.SlopePerMinute);
        Assert.Equal(-1m, descending.SlopePerMinute);
        Assert.Equal(1m, swapped.SlopePerMinute);
        Assert.Equal(0m, horizontal.SlopePerMinute);
        Assert.Equal((100m, 110m), (descending.MinPrice, descending.MaxPrice));
    }

    [Fact]
    public void PriceAt_OutsideTheEnds_RequiresAnExplicitExtension()
    {
        var line = new StrategyLineGeometry(T0, 100m, T0 + 10 * Minute, 110m);
        Assert.Null(line.PriceAt(T0 - Minute, E.None, out string? before));
        Assert.Contains("antérieur", before);
        Assert.Null(line.PriceAt(T0 + 11 * Minute, E.None, out string? after));
        Assert.Contains("postérieur", after);
        Assert.Null(At(line, T0 + 11 * Minute, E.Backward));
        Assert.Null(At(line, T0 - Minute, E.Forward));
        Assert.Equal(99m, At(line, T0 - Minute, E.Backward));
        Assert.Equal(111m, At(line, T0 + 11 * Minute, E.Forward));
        Assert.Equal(99m, At(line, T0 - Minute, E.Both));
        Assert.Equal(111m, At(line, T0 + 11 * Minute, E.Both));
    }

    [Fact]
    public void VerticalLine_HasNoSinglePrice_AndOpenEndsAreForHorizontalLinesOnly()
    {
        var vertical = new StrategyLineGeometry(T0, 100m, T0, 110m);
        Assert.True(vertical.IsVertical);
        Assert.Null(vertical.PriceAt(T0, E.Both, out string? reason));
        Assert.Contains("verticale", reason);
        Assert.Null(vertical.SlopePerMinute);

        var openRight = new StrategyLineGeometry(T0, 100m, null, 100m);
        Assert.Equal(100m, At(openRight, T0 + 1000 * Minute));
        Assert.Null(At(openRight, T0 - Minute));
        var openLeft = new StrategyLineGeometry(null, 100m, T0, 100m);
        Assert.Equal(100m, At(openLeft, T0 - 1000 * Minute));
        Assert.Null(new StrategyLineGeometry(T0, 100m, null, 105m).PriceAt(T0, E.Both, out _));
    }

    // ───────────── pattern lines ─────────────

    private sealed record Setup(PatternDocument Document, Guid Bounded, Guid OpenRight, Guid Zone);

    // Wide bullish bar (Close > Open and Range > 3): a line at High(N) from N − 2 to N,
    // a line at High(N) open to the right, and a rectangle.
    private static Setup Pattern()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group(
        [
            new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), []),
            new(Guid.NewGuid(), new(n, new(Subtract, new(High), new(Low)), ">", new(Constant, Value: 3)), [])
        ]);
        PatternRectangle Line(int left, int right, WidthMode width) =>
            new(Guid.NewGuid(), RectangleAnchors.Top, left, right, new(n, CandleCharacteristic.High),
                new(Guid.Empty, CandleCharacteristic.Low))
            { Options = new() { Kind = PatternDrawingKind.HorizontalLine, Width = width, Style = new(ShowFill: false) } };
        var bounded = Line(-2, 0, WidthMode.Bounds);
        var open = Line(0, 1, WidthMode.OpenRight);
        var zone = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, -2, 0,
            new(n, CandleCharacteristic.High), new(n, CandleCharacteristic.Low));
        doc = doc with
        {
            Name = "Breakout", Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule),
            Rectangles = [bounded, open, zone]
        };
        return new(doc, bounded.Id, open.Id, zone.Id);
    }

    private static PriceActionCandle Bar(int i, decimal o, decimal h, decimal l, decimal c) => new(T0 + i * Minute, o, h, l, c, 1);

    private static readonly PriceActionCandle[] Series =
    [
        Bar(0, 100m, 101m, 99m, 99.5m),
        Bar(1, 99.5m, 100m, 98m, 98.5m),
        Bar(2, 98.5m, 102m, 98m, 101.5m),     // detection: lines at 102
        Bar(3, 101.5m, 101.9m, 100m, 100.2m), // below the line
        Bar(4, 101m, 103m, 100.8m, 102.6m),   // bullish body crossing
        Bar(5, 103m, 103.2m, 101.5m, 101.7m), // bearish body crossing
        Bar(6, 101.8m, 102.3m, 101m, 101.2m)  // upper wick above the line, close below
    ];

    private static StrategyExpressionEvaluator Through(int lastIndex, Setup setup)
    {
        var feed = new StrategyPatternFeed([setup.Document], Minute);
        for (int i = 0; i <= lastIndex; i++) feed.Append(Series[i]);
        var context = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, Minute) { Occurrences = feed };
        var bars = feed.Bars;
        context.MoveTo(context.CloseTimeOf(bars[^1]), bars.Count, i => bars[bars.Count - 1 - i]);
        Assert.Single(feed.OccurrencesOf(setup.Document.Sequence.Id));
        return new StrategyExpressionEvaluator(context);
    }

    private static StrategyOccurrenceReference Latest(Setup s) => new(s.Document.Sequence.Id);
    private static StrategyTerm LineAt(Setup s, Guid line, StrategyTerm instant, E extension = E.None) =>
        StrategyTerm.LineAt(Latest(s), line, instant, extension: extension);
    private static StrategyTerm Price(PatternTermKind kind, int offset = 0) => StrategyTerm.Of(new PatternTerm(kind, Offset: offset));
    private static StrategyCondition Cmp(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));

    private static StrategyValue Value(StrategyExpressionEvaluator evaluator, StrategyTerm term)
    {
        var result = evaluator.Evaluate(term);
        Assert.True(result.Value.HasValue, result.Label);
        return result.Value!.Value;
    }

    private static bool? Truth(StrategyExpressionEvaluator evaluator, StrategyCondition condition)
    {
        StrategyExpressionEvaluator.Check(condition, new PatternPresetLibrary());
        return evaluator.Evaluate(condition).Value;
    }

    [Fact]
    public void LineCharacteristics_ComeFromBusinessCoordinates()
    {
        var s = Pattern();
        var evaluator = Through(3, s);
        StrategyValue Field(Guid line, F field) => Value(evaluator, StrategyTerm.Object(Latest(s), line, field));

        Assert.Equal(102m, Field(s.Bounded, F.Price1).Number);
        Assert.Equal(102m, Field(s.Bounded, F.Price2).Number);
        Assert.Equal(T0, Field(s.Bounded, F.Time1).Integer);
        Assert.Equal(T0 + 2 * Minute, Field(s.Bounded, F.Time2).Integer);
        Assert.Equal(102m, Field(s.Bounded, F.MinPrice).Number);
        Assert.Equal(102m, Field(s.Bounded, F.MaxPrice).Number);
        Assert.Equal(0m, Field(s.Bounded, F.PriceChange).Number);
        Assert.Equal(0m, Field(s.Bounded, F.Slope).Number);
        Assert.Equal(StrategyValue.OfDuration(2 * Minute), Field(s.Bounded, F.Duration));
        Assert.True(evaluator.Evaluate(StrategyTerm.Object(Latest(s), s.OpenRight, F.Time2)).Missing);
    }

    [Fact]
    public void PriceAt_OfAPatternLine_RespectsItsEndsUnlessExtended()
    {
        var s = Pattern();
        var evaluator = Through(3, s);
        var closeTime = StrategyTerm.CloseOf();
        // The bounded line ends at N − 1's open: N's close is beyond it.
        Assert.True(evaluator.Evaluate(LineAt(s, s.Bounded, closeTime)).Missing);
        Assert.Equal(102m, Value(evaluator, LineAt(s, s.Bounded, closeTime, E.Forward)).Number);
        Assert.Equal(102m, Value(evaluator, LineAt(s, s.Bounded, StrategyTerm.OpenOf(1))).Number);
        Assert.True(evaluator.Evaluate(LineAt(s, s.Bounded, StrategyTerm.Binary(STK.Subtract, StrategyTerm.OpenOf(3),
            StrategyTerm.During(TimeSpan.FromMinutes(1))))).Missing);
        // The open line extends to the right by construction.
        Assert.Equal(102m, Value(evaluator, LineAt(s, s.OpenRight, closeTime)).Number);
        Assert.True(evaluator.Evaluate(LineAt(s, s.OpenRight, StrategyTerm.OpenOf(3))).Missing);
    }

    private static StrategyCondition CloseAbove(Setup s) => Cmp(Price(Close), ">", LineAt(s, s.OpenRight, StrategyTerm.CloseOf()));
    private static StrategyCondition CloseBelow(Setup s) => Cmp(Price(Close), "<", LineAt(s, s.OpenRight, StrategyTerm.CloseOf()));
    private static StrategyCondition OpenAbove(Setup s) => Cmp(Price(Open), ">", LineAt(s, s.OpenRight, StrategyTerm.OpenOf()));
    private static StrategyCondition OpenBelow(Setup s) => Cmp(Price(Open), "<", LineAt(s, s.OpenRight, StrategyTerm.OpenOf()));
    private static StrategyCondition WickAbove(Setup s) => StrategyCondition.All(
        Cmp(Price(High), ">", LineAt(s, s.OpenRight, StrategyTerm.CloseOf())), CloseBelow(s));
    private static StrategyCondition CrossedSinceLastClose(Setup s) => StrategyCondition.All(
        Cmp(Price(Close, 1), "<", LineAt(s, s.OpenRight, StrategyTerm.CloseOf(1))), CloseAbove(s));

    [Theory]
    //          bar  closeAbove closeBelow bullCross bearCross wick  crossedSinceLastClose
    [InlineData(3, false, true, false, false, false, false)]
    [InlineData(4, true, false, true, false, false, true)]
    [InlineData(5, false, true, false, true, true, false)]
    [InlineData(6, false, true, false, false, true, false)]
    public void LineConditions_AreBuiltFromGenericOperators(int bar, bool closeAbove, bool closeBelow, bool bullCross,
        bool bearCross, bool wick, bool crossed)
    {
        var s = Pattern();
        var evaluator = Through(bar, s);
        Assert.Equal(closeAbove, Truth(evaluator, CloseAbove(s)));
        Assert.Equal(closeBelow, Truth(evaluator, CloseBelow(s)));
        Assert.Equal(bullCross, Truth(evaluator, StrategyCondition.All(OpenBelow(s), CloseAbove(s))));
        Assert.Equal(bearCross, Truth(evaluator, StrategyCondition.All(OpenAbove(s), CloseBelow(s))));
        Assert.Equal(wick, Truth(evaluator, WickAbove(s)));
        Assert.Equal(crossed, Truth(evaluator, CrossedSinceLastClose(s)));
        // Distance to the line.
        Assert.Equal(Math.Abs(Series[bar].Close - 102m), Value(evaluator, StrategyTerm.Unary(STK.Absolute,
            StrategyTerm.Binary(STK.Subtract, Price(Close), LineAt(s, s.OpenRight, StrategyTerm.CloseOf())))).Number);
    }

    [Fact]
    public void LineReferences_AreTypedAndRefuseRectangles()
    {
        var s = Pattern();
        var evaluator = Through(3, s);
        var onRectangle = evaluator.Evaluate(LineAt(s, s.Zone, StrategyTerm.CloseOf()));
        Assert.False(onRectangle.Missing);
        Assert.Equal("Ce dessin n'est pas une ligne.", onRectangle.Error);
        Assert.False(evaluator.Evaluate(StrategyTerm.Object(Latest(s), s.Zone, F.Price1)).Missing);

        var presets = new PatternPresetLibrary();
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(
            LineAt(s, s.OpenRight, StrategyTerm.Const(5)), presets));
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.TypeOf(
            StrategyTerm.Object(Latest(s), s.OpenRight, F.Top) with { Extension = E.Forward }, presets));
        Assert.Equal(new StrategyType(StrategyValueKind.Number),
            StrategyExpressionEvaluator.TypeOf(LineAt(s, s.OpenRight, StrategyTerm.Now()), presets));
        Assert.Equal("Breakout.Latest.OpenRight.PriceAt(CloseTime(N)) (capturé) [prolongement Forward]",
            LineAt(s, s.OpenRight, StrategyTerm.CloseOf(), E.Forward).Describe(id =>
                id == s.Document.Sequence.Id ? "Breakout" : id == s.OpenRight ? "OpenRight" : throw new KeyNotFoundException()));
    }
}
