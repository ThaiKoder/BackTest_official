using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class BuilderCompositionIndicatorTests
{
    [Fact]
    public void Catalog_ExposesSourcesWindowsAndDrawingPrimitives()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        string[] expected =
        [
            "source.candle.current",
            "source.candle.select",
            "source.candle.matching",
            "source.number.constant",
            "operator.numeric.unary",
            "window.number.lag",
            "window.number.rolling",
            "drawing.point_from_number",
            "drawing.segment_from_points",
            "drawing.rectangle_from_points",
            "drawing.rectangle_when"
        ];

        Assert.All(expected, id => Assert.Contains(id, registry.Identifiers));
    }

    [Fact]
    public void HistoricalSelector_ExposesPreviousOhlcAndDrawablePoints()
    {
        var selector = new HistoricalCandleSelectorIndicator();
        selector.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["mode"] = CandleSelectionMode.BarsAgo,
            ["barsAgo"] = 1,
            ["lookback"] = 14,
            ["timestampUtc"] = string.Empty,
            ["historyLimit"] = 100
        }));
        PriceActionCandle first = Candle(1, 10, 12, 9, 11);
        PriceActionCandle second = Candle(2, 11, 15, 10, 14);
        _ = selector.Update(Context(first, 0));

        IndicatorResult result = selector.Update(Context(second, 1));

        Assert.Equal(10m, Number(result, CandleBuilderOutputKeys.Open));
        Assert.Equal(12m, Number(result, CandleBuilderOutputKeys.High));
        PricePoint high = result.Outputs[CandleBuilderOutputKeys.HighPoint]
            .Require<PricePoint>(IndicatorValueType.Point);
        Assert.Equal(first.TimestampNanoseconds, high.TimestampNanoseconds);
        Assert.Equal(12m, high.Price);
    }

    [Fact]
    public void Rectangle_ComposesCurrentAndHistoricalCandleCorners()
    {
        var rectangle = new RectangleFromPointsIndicator();
        rectangle.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["extendBars"] = 3
        }));
        long minute = TimeSpan.FromMinutes(1).Ticks * 100L;
        var first = new PricePoint(10 * minute, 100m);
        var second = new PricePoint(12 * minute, 110m);

        IndicatorResult result = rectangle.Update(new IndicatorUpdateContext(
            12 * minute,
            0,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["first"] = new(IndicatorValueType.Point, first),
                ["second"] = new(IndicatorValueType.Point, second)
            }));

        PriceZone zone = result.Outputs["rectangle"]
            .Require<PriceZone>(IndicatorValueType.Zone);
        Assert.Equal(100m, zone.Lower);
        Assert.Equal(110m, zone.Upper);
        Assert.Equal(first.TimestampNanoseconds, zone.CreatedAtNanoseconds);
        Assert.Equal(15 * minute, zone.EndTimestampNanoseconds);
    }

    [Fact]
    public void CandleSelection_SupportsUtcDatesAndConnectedMathematicalConditions()
    {
        var dated = new HistoricalCandleSelectorIndicator();
        dated.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["mode"] = CandleSelectionMode.AtOrBeforeUtc,
            ["barsAgo"] = 0,
            ["lookback"] = 20,
            ["timestampUtc"] = "1970-01-01T00:02:00Z",
            ["historyLimit"] = 100
        }));
        var matching = new MatchingCandleSelectorIndicator();
        matching.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["matchesAgo"] = 0,
            ["historyLimit"] = 100
        }));
        PriceActionCandle[] candles =
        [
            Candle(1, 10m),
            Candle(2, 20m),
            Candle(3, 15m)
        ];
        IndicatorResult? datedResult = null;
        IndicatorResult? matchingResult = null;
        for (int index = 0; index < candles.Length; index++)
        {
            datedResult = dated.Update(Context(candles[index], index));
            matchingResult = matching.Update(new IndicatorUpdateContext(
                candles[index].TimestampNanoseconds,
                index,
                candles[index],
                new Dictionary<string, IndicatorValue>
                {
                    ["condition"] = new(IndicatorValueType.Boolean, index == 1)
                }));
        }

        Assert.Equal(20m, Number(datedResult!, CandleBuilderOutputKeys.Close));
        Assert.Equal(20m, Number(matchingResult!, CandleBuilderOutputKeys.Close));
    }

    [Fact]
    public void ThreeCandleFvgCriteria_DrawsOnlyWhenTheConnectedConditionIsTrue()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        var builder = new IndicatorGraphBuilder();
        Guid current = Add(builder, registry, "source.candle.current");
        Guid twoBarsAgo = Add(builder, registry, "source.candle.select", new()
        {
            ["mode"] = CandleSelectionMode.BarsAgo,
            ["barsAgo"] = 2,
            ["lookback"] = 10,
            ["timestampUtc"] = string.Empty,
            ["historyLimit"] = 100
        });
        Guid condition = Add(builder, registry, "operator.comparison", new()
        {
            ["operation"] = ComparisonBuilderOperation.GreaterThan,
            ["tolerance"] = 0m
        });
        Guid rectangle = Add(builder, registry, "drawing.rectangle_when", new()
        {
            ["extendBars"] = 20
        });
        builder.Connect(current, CandleBuilderOutputKeys.Low, condition, "left");
        builder.Connect(twoBarsAgo, CandleBuilderOutputKeys.High, condition, "right");
        builder.Connect(condition, "result", rectangle, "condition");
        builder.Connect(twoBarsAgo, CandleBuilderOutputKeys.HighPoint, rectangle, "first");
        builder.Connect(current, CandleBuilderOutputKeys.LowPoint, rectangle, "second");
        IndicatorGraph graph = builder.Build(Initialization());
        PriceActionCandle[] candles =
        [
            Candle(1, 99m, 101m, 98m, 100m),
            Candle(2, 101m, 103m, 99m, 102m),
            Candle(3, 104m, 106m, 103m, 105m),
            Candle(4, 101m, 102m, 100m, 101m)
        ];

        IndicatorGraphResult first = graph.Update(
            candles[0].TimestampNanoseconds, 0, candles[0]);
        _ = graph.Update(candles[1].TimestampNanoseconds, 1, candles[1]);
        IndicatorGraphResult third = graph.Update(
            candles[2].TimestampNanoseconds, 2, candles[2]);
        IndicatorGraphResult fourth = graph.Update(
            candles[3].TimestampNanoseconds, 3, candles[3]);

        Assert.False(first.NodeResults[rectangle].Outputs["rectangle"].IsValid);
        PriceZone zone = third.NodeResults[rectangle].Outputs["rectangle"]
            .Require<PriceZone>(IndicatorValueType.Zone);
        Assert.Equal(101m, zone.Lower);
        Assert.Equal(103m, zone.Upper);
        Assert.Equal(candles[0].TimestampNanoseconds, zone.CreatedAtNanoseconds);
        Assert.False(fourth.NodeResults[rectangle].Outputs["rectangle"].IsValid);
    }

    [Fact]
    public void PrimitiveGraph_CanComposeAnRsiStyleFormulaFromCloses()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        var builder = new IndicatorGraphBuilder();
        Guid source = Add(builder, registry, "source.candle.current");
        Guid lag = Add(builder, registry, "window.number.lag", new() { ["barsAgo"] = 1 });
        Guid delta = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Subtract));
        Guid gain = Add(builder, registry, "operator.numeric.unary", Unary(UnaryNumericOperation.PositivePart));
        Guid loss = Add(builder, registry, "operator.numeric.unary", Unary(UnaryNumericOperation.NegativePart));
        Guid averageGain = Add(builder, registry, "window.number.rolling", Rolling(3));
        Guid averageLoss = Add(builder, registry, "window.number.rolling", Rolling(3));
        Guid epsilon = Add(builder, registry, "source.number.constant", new() { ["value"] = 0.000001m });
        Guid adjustedLoss = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Add));
        Guid rs = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Divide));
        Guid one = Add(builder, registry, "source.number.constant", new() { ["value"] = 1m });
        Guid hundred = Add(builder, registry, "source.number.constant", new() { ["value"] = 100m });
        Guid denominator = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Add));
        Guid fraction = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Divide));
        Guid rsi = Add(builder, registry, "operator.numeric", Numeric(NumericBuilderOperation.Subtract));
        builder.Connect(source, CandleBuilderOutputKeys.Close, lag, "value");
        builder.Connect(source, CandleBuilderOutputKeys.Close, delta, "left");
        builder.Connect(lag, "result", delta, "right");
        builder.Connect(delta, "result", gain, "value");
        builder.Connect(delta, "result", loss, "value");
        builder.Connect(gain, "result", averageGain, "value");
        builder.Connect(loss, "result", averageLoss, "value");
        builder.Connect(averageLoss, "result", adjustedLoss, "left");
        builder.Connect(epsilon, "value", adjustedLoss, "right");
        builder.Connect(averageGain, "result", rs, "left");
        builder.Connect(adjustedLoss, "result", rs, "right");
        builder.Connect(one, "value", denominator, "left");
        builder.Connect(rs, "result", denominator, "right");
        builder.Connect(hundred, "value", fraction, "left");
        builder.Connect(denominator, "result", fraction, "right");
        builder.Connect(hundred, "value", rsi, "left");
        builder.Connect(fraction, "result", rsi, "right");
        IndicatorGraph graph = builder.Build(Initialization());
        decimal[] closes = [44m, 45m, 43m, 46m, 44m];
        IndicatorGraphResult? latest = null;
        for (int index = 0; index < closes.Length; index++)
        {
            latest = graph.Update(index + 1, index, Candle(index + 1, closes[index]));
        }

        decimal value = latest!.NodeResults[rsi].Outputs["result"]
            .Require<decimal>(IndicatorValueType.Number);
        Assert.InRange(value, 42.8m, 42.9m);
    }

    [Fact]
    public void RollingWindows_ProvideTheMinAndMaxNeededForStochasticRsi()
    {
        var minimum = new RollingNumericWindowIndicator();
        var maximum = new RollingNumericWindowIndicator();
        minimum.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["lookback"] = 3,
            ["operation"] = RollingNumericOperation.Minimum
        }));
        maximum.Initialize(Initialization(new Dictionary<string, object?>
        {
            ["lookback"] = 3,
            ["operation"] = RollingNumericOperation.Maximum
        }));
        decimal[] rsiValues = [45m, 60m, 55m, 70m];
        IndicatorResult? low = null;
        IndicatorResult? high = null;
        for (int index = 0; index < rsiValues.Length; index++)
        {
            var context = new IndicatorUpdateContext(
                index + 1,
                index,
                null,
                new Dictionary<string, IndicatorValue>
                {
                    ["value"] = new(IndicatorValueType.Number, rsiValues[index])
                });
            low = minimum.Update(context);
            high = maximum.Update(context);
        }

        Assert.Equal(55m, Number(low!, "result"));
        Assert.Equal(70m, Number(high!, "result"));
        decimal stochasticRsi = (rsiValues[^1] - Number(low!, "result")) /
                                (Number(high!, "result") - Number(low!, "result")) * 100m;
        Assert.Equal(100m, stochasticRsi);
    }

    private static Guid Add(
        IndicatorGraphBuilder builder,
        IndicatorRegistry registry,
        string id,
        Dictionary<string, object?>? parameters = null)
    {
        Guid node = Guid.NewGuid();
        builder.Add(node, registry.Create(id), parameters);
        return node;
    }

    private static Dictionary<string, object?> Numeric(NumericBuilderOperation operation) =>
        new() { ["operation"] = operation };
    private static Dictionary<string, object?> Unary(UnaryNumericOperation operation) =>
        new() { ["operation"] = operation };
    private static Dictionary<string, object?> Rolling(int lookback) => new()
    {
        ["lookback"] = lookback,
        ["operation"] = RollingNumericOperation.Average
    };
    private static IndicatorInitializationContext Initialization(
        IReadOnlyDictionary<string, object?>? parameters = null) => new(
            "NQZ26", 0.25m, TimeSpan.FromMinutes(1),
            parameters ?? new Dictionary<string, object?>());
    private static IndicatorUpdateContext Context(PriceActionCandle candle, long sequence) =>
        new(candle.TimestampNanoseconds, sequence, candle,
            new Dictionary<string, IndicatorValue>());
    private static PriceActionCandle Candle(long minute, decimal close) =>
        Candle(minute, close, close, close, close);
    private static PriceActionCandle Candle(
        long minute, decimal open, decimal high, decimal low, decimal close) => new(
            minute * TimeSpan.FromMinutes(1).Ticks * 100L,
            open, high, low, close, 100m);
    private static decimal Number(IndicatorResult result, string key) =>
        result.Outputs[key].Require<decimal>(IndicatorValueType.Number);
}
