using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class MovementAnalysisTests
{
    private const long Second = 1_000_000_000;

    [Fact]
    public void Describe_Calculates_Close_Based_Path_Without_Assuming_Intrabar_Order()
    {
        PriceMovement movement = PriceMovement.FromCloses(
        [
            Candle(0, 100, 120, 80),
            Candle(Second, 110, 150, 70),
            Candle(2 * Second, 105, 160, 60)
        ]);

        MovementMetrics metrics = MovementAnalysis.Describe(movement);

        Assert.Equal(5, metrics.Displacement);
        Assert.Equal(5, metrics.Magnitude);
        Assert.Equal(PriceDirection.Up, metrics.Direction);
        Assert.Equal(2 * Second, metrics.DurationNanoseconds);
        Assert.Equal(2, metrics.BarCount);
        Assert.Equal(2.5m, metrics.Speed);
        Assert.Equal(15, metrics.PathLength);
        Assert.Equal(1m / 3m, metrics.Efficiency);
        Assert.Equal(1, metrics.Count);
    }

    [Fact]
    public void Acceleration_Uses_One_Consistent_Time_Unit()
    {
        PriceSegment previous = Segment(0, 100, 2 * Second, 110);
        PriceSegment current = Segment(2 * Second, 110, 3 * Second, 114);

        Assert.Equal(5, MovementAnalysis.Speed(previous, MeasurementUnit.Seconds));
        Assert.Equal(4, MovementAnalysis.Speed(current, MeasurementUnit.Seconds));
        Assert.Equal(-1, MovementAnalysis.Acceleration(
            previous, current, MeasurementUnit.Seconds));
        Assert.Equal(240, MovementAnalysis.Speed(current, MeasurementUnit.Minutes));
    }

    [Fact]
    public void Retracement_Requires_Opposite_Direction_When_Configured()
    {
        PriceSegment reference = Segment(0, 100, Second, 110);
        PriceSegment correction = Segment(Second, 110, 2 * Second, 105);
        PriceSegment continuation = Segment(Second, 110, 2 * Second, 115);

        Assert.Equal(0.5m, MovementAnalysis.Retracement(correction, reference));
        Assert.Null(MovementAnalysis.Retracement(continuation, reference));
        Assert.Equal(0.5m, MovementAnalysis.Extension(correction, reference));
        Assert.Equal(5, MovementAnalysis.Overlap(correction, reference));
    }

    [Fact]
    public void Similarity_Is_Configurable_And_Bounded()
    {
        PriceSegment up = Segment(0, 100, 2 * Second, 110);
        PriceSegment equalDown = Segment(0, 110, 2 * Second, 100);
        PriceSegment similarUp = Segment(0, 100, 3 * Second, 109);

        Assert.Equal(0, MovementAnalysis.Similarity(up, equalDown));
        Assert.Equal(1, MovementAnalysis.Similarity(
            up,
            equalDown,
            new MovementSimilarityOptions(RequireSameDirection: false)));
        Assert.InRange(MovementAnalysis.Similarity(up, similarUp), 0, 1);
    }

    [Fact]
    public void Metrics_Enable_Impulse_Correction_And_Efficiency_Composition()
    {
        PriceMovement impulse = new(
            Segment(0, 100, 2 * Second, 120),
            [Point(0, 100), Point(Second, 112), Point(2 * Second, 120)]);
        PriceMovement correction = new(
            Segment(2 * Second, 120, 3 * Second, 110),
            [Point(2 * Second, 120), Point(3 * Second, 110)]);

        MovementMetrics impulseMetrics = MovementAnalysis.Describe(impulse);
        MovementMetrics correctionMetrics = MovementAnalysis.Describe(
            correction, reference: impulse.Segment);

        Assert.Equal(PriceDirection.Up, impulseMetrics.Direction);
        Assert.Equal(1, impulseMetrics.Efficiency);
        Assert.Equal(PriceDirection.Down, correctionMetrics.Direction);
        Assert.Equal(0.5m, correctionMetrics.Retracement);
    }

    [Fact]
    public void MovementIndicator_Publishes_Typed_Outputs_And_Invalid_Optional_Metrics()
    {
        var indicator = new MovementMetricsIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["speedUnit"] = MeasurementUnit.Seconds
            }));
        PriceSegment segment = Segment(0, 100, 2 * Second, 105);
        var path = new TimeSeries(
            IndicatorValueType.Number,
            [0, Second, 2 * Second],
            [100m, 110m, 105m]);

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            2 * Second,
            2,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["movement"] = new(IndicatorValueType.Segment, segment),
                ["path"] = new(IndicatorValueType.Series, path)
            }));

        Assert.Equal(5m, Number(result, MovementOutputKeys.Displacement));
        Assert.Equal(15m, Number(result, MovementOutputKeys.PathLength));
        Assert.Equal(1m / 3m, Number(result, MovementOutputKeys.Efficiency));
        Assert.False(result.Outputs[MovementOutputKeys.Retracement].IsValid);
        Assert.False(result.Outputs[MovementOutputKeys.Acceleration].IsValid);
    }

    [Fact]
    public void Default_Catalog_Registers_Movement_Metrics()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<MovementMetricsIndicator>(registry.Create("movement.metrics"));
    }

    [Fact]
    public void PathLength_Rejects_A_Path_That_Does_Not_Match_The_Segment()
    {
        var movement = new PriceMovement(
            Segment(0, 100, Second, 110),
            [Point(0, 101), Point(Second, 110)]);

        Assert.Throws<ArgumentException>(() => MovementAnalysis.PathLength(movement));
    }

    private static PriceActionCandle Candle(
        long timestamp,
        decimal close,
        decimal high,
        decimal low) => new(timestamp, close, high, low, close, 1);

    private static PricePoint Point(long timestamp, decimal price) => new(timestamp, price);

    private static PriceSegment Segment(
        long startTime,
        decimal startPrice,
        long endTime,
        decimal endPrice) => new(
            Point(startTime, startPrice),
            Point(endTime, endPrice));

    private static decimal Number(IndicatorResult result, string key) =>
        result.Outputs[key].Require<decimal>(IndicatorValueType.Number);
}
