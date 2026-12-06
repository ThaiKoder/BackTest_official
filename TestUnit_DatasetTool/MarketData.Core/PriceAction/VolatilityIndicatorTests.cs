using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class VolatilityIndicatorTests
{
    [Fact]
    public void Update_Uses_Previous_Observations_As_Default_Reference()
    {
        var calculator = new VolatilityCalculator(new VolatilityOptions(Lookback: 3), 0.25m);
        calculator.Update(Candle(0, 10, 100));
        calculator.Update(Candle(1, 20, 100));
        calculator.Update(Candle(2, 30, 100));

        VolatilityMetrics metrics = calculator.Update(Candle(3, 40, 100));

        Assert.Equal(20, metrics.MeanRange);
        Assert.Equal(20, metrics.MedianRange);
        Assert.Equal(20, metrics.MeanTrueRange);
        Assert.Equal(100, metrics.RangePercentile);
        Assert.InRange(metrics.RangeZScore!.Value, 2.44m, 2.45m);
        Assert.Equal(2, metrics.RelativeRange);
        Assert.Equal(1m / 3m, metrics.RangeChange);
        Assert.Equal(200m / 3m, metrics.Dispersion);
        Assert.Equal(10, metrics.MinimumRange);
        Assert.Equal(30, metrics.MaximumRange);
    }

    [Fact]
    public void IncludeCurrent_Controls_First_Observation_Reference()
    {
        var excluded = new VolatilityCalculator(new VolatilityOptions(), 0.25m);
        var included = new VolatilityCalculator(
            new VolatilityOptions(IncludeCurrentInReference: true), 0.25m);

        VolatilityMetrics excludedMetrics = excluded.Update(Candle(0, 10, 100));
        VolatilityMetrics includedMetrics = included.Update(Candle(0, 10, 100));

        Assert.Null(excludedMetrics.MeanRange);
        Assert.Equal(10, includedMetrics.MeanRange);
        Assert.Equal(1, includedMetrics.RelativeRange);
        Assert.Equal(100, includedMetrics.RangePercentile);
        Assert.Null(includedMetrics.RangeZScore);
    }

    [Fact]
    public void TrueRange_Uses_Only_Previous_Close_And_Handles_Gaps()
    {
        var calculator = new VolatilityCalculator(
            new VolatilityOptions(
                Lookback: 2,
                ReferenceSource: VolatilityReferenceSource.TrueRange),
            0.25m);
        calculator.Update(new PriceActionCandle(0, 95, 100, 90, 100, 1));
        calculator.Update(new PriceActionCandle(1, 110, 120, 110, 115, 1));

        VolatilityMetrics metrics = calculator.Update(
            new PriceActionCandle(2, 115, 120, 110, 115, 1));

        Assert.Equal(15, metrics.MeanTrueRange);
        Assert.Equal(10m / 15m, metrics.RelativeRange);
    }

    [Fact]
    public void Range_Units_Use_Tick_Size_And_Percentage_Reference()
    {
        var ticks = new VolatilityCalculator(
            new VolatilityOptions(Unit: MeasurementUnit.Ticks,
                IncludeCurrentInReference: true),
            0.25m);
        var percentage = new VolatilityCalculator(
            new VolatilityOptions(Unit: MeasurementUnit.Percentage,
                IncludeCurrentInReference: true),
            0.25m);

        Assert.Equal(4, ticks.Update(Candle(0, 1, 100)).MeanRange);
        Assert.Equal(1, percentage.Update(Candle(0, 1, 100)).MeanRange);
    }

    [Fact]
    public void Smoothing_And_Reference_Method_Are_Configurable()
    {
        var calculator = new VolatilityCalculator(
            new VolatilityOptions(
                Lookback: 3,
                ReferenceMethod: VolatilityReferenceMethod.Median,
                Smoothing: VolatilitySmoothingMethod.SimpleMovingAverage,
                SmoothingPeriod: 2),
            0.25m);
        calculator.Update(Candle(0, 10, 100));
        calculator.Update(Candle(1, 100, 100));
        calculator.Update(Candle(2, 10, 100));

        VolatilityMetrics metrics = calculator.Update(Candle(3, 20, 100));

        Assert.Equal(20m / 55m, metrics.RelativeRange);
    }

    [Fact]
    public void ReturnDeviation_Uses_Close_Returns_From_The_Reference_Window()
    {
        var calculator = new VolatilityCalculator(new VolatilityOptions(Lookback: 3), 0.25m);
        calculator.Update(Candle(0, 10, 100));
        calculator.Update(Candle(1, 10, 110));
        calculator.Update(Candle(2, 10, 99));

        VolatilityMetrics metrics = calculator.Update(Candle(3, 10, 100));

        Assert.Equal(0.1m, metrics.ReturnStandardDeviation);
    }

    [Fact]
    public void Relative_Metrics_Expose_Compression_And_Expansion_Without_New_Formulas()
    {
        var calculator = new VolatilityCalculator(new VolatilityOptions(Lookback: 2), 0.25m);
        calculator.Update(Candle(0, 20, 100));
        calculator.Update(Candle(1, 20, 100));
        VolatilityMetrics compression = calculator.Update(Candle(2, 10, 100));
        VolatilityMetrics expansion = calculator.Update(Candle(3, 40, 100));

        Assert.True(compression.RelativeRange < 1);
        Assert.True(expansion.RelativeRange > 1);
        Assert.Null(compression.RangeZScore);
        Assert.True(expansion.RangeZScore > 0);
    }

    [Fact]
    public void Indicator_Publishes_Invalid_Values_Until_History_Is_Available()
    {
        var indicator = new VolatilityIndicator();
        indicator.Initialize(Initialization());

        IndicatorResult first = indicator.Update(Context(0, 10));
        IndicatorResult second = indicator.Update(Context(1, 20));

        Assert.False(first.Outputs[VolatilityOutputKeys.MeanRange].IsValid);
        Assert.Equal(10m, second.Outputs[VolatilityOutputKeys.MeanRange]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.False(second.Outputs[VolatilityOutputKeys.RangeZScore].IsValid);
    }

    [Fact]
    public void Reset_Makes_Incremental_Replay_Reproducible()
    {
        var calculator = new VolatilityCalculator(new VolatilityOptions(Lookback: 2), 0.25m);
        PriceActionCandle[] candles =
        [Candle(0, 10, 100), Candle(1, 20, 101), Candle(2, 30, 99)];
        VolatilityMetrics[] first = candles.Select(calculator.Update).ToArray();

        calculator.Reset();
        VolatilityMetrics[] replay = candles.Select(calculator.Update).ToArray();

        Assert.Equal(first, replay);
    }

    [Fact]
    public void Default_Catalog_Registers_Volatility_Metrics()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<VolatilityIndicator>(registry.Create("volatility.metrics"));
    }

    private static PriceActionCandle Candle(long timestamp, decimal range, decimal close)
    {
        decimal half = range / 2;
        return new PriceActionCandle(
            timestamp,
            close,
            close + half,
            close - half,
            close,
            1);
    }

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>
        {
            ["lookback"] = 2,
            ["referenceSource"] = VolatilityReferenceSource.Range,
            ["referenceMethod"] = VolatilityReferenceMethod.Mean,
            ["unit"] = MeasurementUnit.Points,
            ["smoothing"] = VolatilitySmoothingMethod.None,
            ["smoothingPeriod"] = 3,
            ["includeCurrent"] = false
        });

    private static IndicatorUpdateContext Context(long timestamp, decimal range) => new(
        timestamp,
        timestamp,
        Candle(timestamp, range, 100),
        new Dictionary<string, IndicatorValue>());
}
