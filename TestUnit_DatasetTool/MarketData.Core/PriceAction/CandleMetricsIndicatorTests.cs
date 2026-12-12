using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class CandleMetricsIndicatorTests
{
    [Fact]
    public void ExplicitCandleInputOverridesTheContextCandle()
    {
        var indicator = new SelectedCandleMetricsIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));
        var context = new PriceActionCandle(1, 100, 120, 90, 110, 1);
        var selected = new PriceActionCandle(0, 40, 55, 30, 50, 1);

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1,
            0,
            context,
            new Dictionary<string, IndicatorValue>
            {
                ["candle"] = new(IndicatorValueType.Candle, selected)
            }));

        Assert.Equal(10m, result.Outputs[CandleMetricKeys.Body]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(25m, result.Outputs[CandleMetricKeys.Range]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Default_Catalog_Registers_Candle_Metrics()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.Contains("candle.metrics", registry.Identifiers);
        Assert.Contains("candle.metrics.selected", registry.Identifiers);
        Assert.IsType<CandleMetricsIndicator>(registry.Create("candle.metrics"));
        Assert.IsType<SelectedCandleMetricsIndicator>(registry.Create("candle.metrics.selected"));
        Assert.Empty(registry.Create("candle.metrics").Descriptor.Inputs);
        Assert.True(registry.Create("candle.metrics.selected").Descriptor.Inputs.Single().IsRequired);
    }

    [Fact]
    public void Update_Calculates_All_Atomic_Metrics()
    {
        var indicator = new CandleMetricsIndicator();
        indicator.Initialize(Initialization());

        IndicatorResult result = indicator.Update(Update(
            1,
            new PriceActionCandle(1, 100, 115, 90, 110, 50)));

        Assert.Equal(CandleMetricKeys.All.Count, result.Outputs.Count);
        AssertNumber(result, CandleMetricKeys.Body, 10);
        AssertNumber(result, CandleMetricKeys.SignedBody, 10);
        AssertNumber(result, CandleMetricKeys.Range, 25);
        AssertNumber(result, CandleMetricKeys.UpperWick, 5);
        AssertNumber(result, CandleMetricKeys.LowerWick, 10);
        AssertNumber(result, CandleMetricKeys.Direction, 1);
        AssertNumber(result, CandleMetricKeys.BodyRatio, 0.4m);
        AssertNumber(result, CandleMetricKeys.UpperWickRatio, 0.2m);
        AssertNumber(result, CandleMetricKeys.LowerWickRatio, 0.4m);
        AssertNumber(result, CandleMetricKeys.ClosePosition, 0.8m);
        AssertNumber(result, CandleMetricKeys.OpenPosition, 0.4m);
        AssertNumber(result, CandleMetricKeys.Midpoint, 102.5m);
        AssertNumber(result, CandleMetricKeys.BodyMidpoint, 105);
        AssertNumber(result, CandleMetricKeys.TrueRange, 25);
        AssertNumber(result, CandleMetricKeys.BodyHigh, 110);
        AssertNumber(result, CandleMetricKeys.BodyLow, 100);
    }

    [Fact]
    public void Update_Uses_Previous_Close_For_True_Range_Without_Future_Data()
    {
        var indicator = new CandleMetricsIndicator();
        indicator.Initialize(Initialization());
        indicator.Update(Update(1, new PriceActionCandle(1, 100, 105, 95, 100, 1)));

        IndicatorResult result = indicator.Update(Update(
            2,
            new PriceActionCandle(2, 120, 125, 115, 121, 1)));

        AssertNumber(result, CandleMetricKeys.TrueRange, 25);
        indicator.Reset();
        IndicatorResult resetResult = indicator.Update(Update(
            2,
            new PriceActionCandle(2, 120, 125, 115, 121, 1)));
        AssertNumber(resetResult, CandleMetricKeys.TrueRange, 10);
    }

    [Fact]
    public void Update_Marks_Ratios_Invalid_For_Zero_Range_Candle()
    {
        var indicator = new CandleMetricsIndicator();
        indicator.Initialize(Initialization());

        IndicatorResult result = indicator.Update(Update(
            1,
            new PriceActionCandle(1, 100, 100, 100, 100, 0)));

        Assert.All(
            new[]
            {
                CandleMetricKeys.BodyRatio,
                CandleMetricKeys.UpperWickRatio,
                CandleMetricKeys.LowerWickRatio,
                CandleMetricKeys.ClosePosition,
                CandleMetricKeys.OpenPosition
            },
            key =>
            {
                Assert.False(result.Outputs[key].IsValid);
                Assert.NotNull(result.Outputs[key].Error);
            });
    }

    [Fact]
    public void Update_Rejects_Inconsistent_Ohlc()
    {
        var indicator = new CandleMetricsIndicator();
        indicator.Initialize(Initialization());

        Assert.Throws<ArgumentException>(() => indicator.Update(Update(
            1,
            new PriceActionCandle(1, 100, 99, 90, 101, 1))));
    }

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>());

    private static IndicatorUpdateContext Update(long timestamp, PriceActionCandle candle) => new(
        timestamp,
        timestamp,
        candle,
        new Dictionary<string, IndicatorValue>());

    private static void AssertNumber(IndicatorResult result, string key, decimal expected) =>
        Assert.Equal(expected, result.Outputs[key].Require<decimal>(IndicatorValueType.Number));
}
