using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class PivotDetectorTests
{
    [Fact]
    public void Default_Catalog_Registers_Composable_Pivot_Indicators()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<LocalPivotIndicator>(registry.Create("pivot.local"));
        Assert.IsType<ReversalPivotIndicator>(registry.Create("pivot.reversal"));
    }

    [Fact]
    public void LocalPivot_Confirms_Only_After_Right_Bars_Are_Available()
    {
        var detector = new LocalPivotDetector(new LocalPivotOptions(2, 2));
        PriceActionCandle[] candles =
        [
            Candle(0, 1, 0),
            Candle(1, 2, 1),
            Candle(2, 5, 2),
            Candle(3, 4, 1),
            Candle(4, 3, 0)
        ];

        PivotDetectionResult beforeConfirmation = detector.Update(0, candles[0]);
        detector.Update(1, candles[1]);
        detector.Update(2, candles[2]);
        PivotDetectionResult oneRightBar = detector.Update(3, candles[3]);
        PivotDetectionResult confirmed = detector.Update(4, candles[4]);

        Assert.Null(beforeConfirmation.Confirmed);
        Assert.Null(oneRightBar.Confirmed);
        PricePivot pivot = Assert.IsType<PricePivot>(confirmed.Confirmed);
        Assert.Equal(2, pivot.Point.TimestampNanoseconds);
        Assert.Equal(5, pivot.Point.Price);
        Assert.Equal(PriceDirection.Up, pivot.Direction);
        Assert.Equal(4, pivot.ConfirmationTimestampNanoseconds);
        Assert.Equal(ConfirmationState.Confirmed, pivot.State);
    }

    [Theory]
    [InlineData(PricePlateauPolicy.First, 1L)]
    [InlineData(PricePlateauPolicy.Last, 2L)]
    public void LocalPivot_Plateau_Policy_Selects_Documented_Occurrence(
        PricePlateauPolicy policy,
        long expectedTimestamp)
    {
        var detector = new LocalPivotDetector(new LocalPivotOptions(1, 1, policy));
        PricePivot? found = null;
        PriceActionCandle[] candles =
        [
            Candle(0, 1, 0),
            Candle(1, 5, 2),
            Candle(2, 5, 2),
            Candle(3, 3, 1)
        ];

        for (int index = 0; index < candles.Length; index++)
        {
            found ??= detector.Update(index, candles[index]).Confirmed;
        }

        Assert.NotNull(found);
        Assert.Equal(expectedTimestamp, found.Point.TimestampNanoseconds);
    }

    [Fact]
    public void LocalPivot_Rejects_Plateaus_When_Configured()
    {
        var detector = new LocalPivotDetector(new LocalPivotOptions(
            1, 1, PricePlateauPolicy.Reject));

        Assert.All(
            new[]
            {
                Candle(0, 1, 0),
                Candle(1, 5, 2),
                Candle(2, 5, 2),
                Candle(3, 3, 1)
            }.Select((candle, index) => detector.Update(index, candle)),
            result => Assert.Null(result.Confirmed));
    }

    [Fact]
    public void LocalPivot_Confirmed_Prefix_Is_Invariant_When_Future_Data_Is_Appended()
    {
        PriceActionCandle[] prefix =
        [
            Candle(0, 1, 0),
            Candle(1, 2, 1),
            Candle(2, 5, 2),
            Candle(3, 4, 1),
            Candle(4, 3, 0)
        ];
        PricePivot first = Detect(prefix).Single();
        PricePivot withFuture = Detect(prefix.Concat(
            [Candle(5, 10, 4), Candle(6, 8, 3), Candle(7, 7, 2)]).ToArray()).First();

        Assert.Equal(first, withFuture);
    }

    [Fact]
    public void LocalPivot_KeepsOnlyItsConfiguredSlidingWindow()
    {
        var detector = new LocalPivotDetector(new LocalPivotOptions(4, 3));

        for (int index = 0; index < 50_000; index++)
        {
            decimal center = 100 + (index % 17);
            detector.Update(index, Candle(index, center + 2, center - 2));
        }

        Assert.InRange(detector.BufferedCandleCount, 1, 8);
    }

    [Theory]
    [InlineData(ReversalDetectionMethod.ZigZag)]
    [InlineData(ReversalDetectionMethod.DirectionalChange)]
    public void ReversalDetector_Shares_Reversal_Rules_And_Separates_Provisional_From_Confirmed(
        ReversalDetectionMethod method)
    {
        var detector = new ReversalPivotDetector(
            new ReversalPivotOptions(method, 2, MeasurementUnit.Points),
            tickSize: 0.25m);

        Assert.Null(detector.Update(0, Point(0, 100)).Confirmed);
        PivotDetectionResult low = detector.Update(1, Point(1, 102));
        detector.Update(2, Point(2, 105));
        PivotDetectionResult high = detector.Update(3, Point(3, 102));

        Assert.Equal(PriceDirection.Down, low.Confirmed!.Direction);
        Assert.Equal(100, low.Confirmed.Point.Price);
        Assert.Equal(1, low.Confirmed.ConfirmationTimestampNanoseconds);
        Assert.Equal(ConfirmationState.Provisional, low.Provisional!.State);
        Assert.Equal(PriceDirection.Up, high.Confirmed!.Direction);
        Assert.Equal(105, high.Confirmed.Point.Price);
        Assert.Equal(3, high.Confirmed.ConfirmationTimestampNanoseconds);
    }

    [Fact]
    public void ReversalDetector_Uses_Real_Tick_Size_And_Stable_Identifiers()
    {
        var detector = new ReversalPivotDetector(
            new ReversalPivotOptions(
                ReversalDetectionMethod.ZigZag, 8, MeasurementUnit.Ticks),
            tickSize: 0.25m);

        detector.Update(0, Point(10, 100));
        PricePivot first = detector.Update(1, Point(20, 102)).Confirmed!;
        detector.Reset();
        detector.Update(0, Point(10, 100));
        PricePivot repeated = detector.Update(1, Point(20, 102)).Confirmed!;

        Assert.Equal(first.Id, repeated.Id);
        Assert.Equal(first, repeated);
    }

    [Fact]
    public void ReversalDetector_Requires_Configured_Depth_Before_Confirmation()
    {
        var detector = new ReversalPivotDetector(
            new ReversalPivotOptions(
                ReversalDetectionMethod.ZigZag,
                2,
                MeasurementUnit.Points,
                MinimumDepthBars: 2),
            tickSize: 0.25m);

        detector.Update(0, Point(0, 100));
        Assert.Null(detector.Update(1, Point(1, 103)).Confirmed);
        Assert.NotNull(detector.Update(2, Point(2, 104)).Confirmed);
    }

    [Fact]
    public void ReversalIndicator_Exposes_Typed_Provisional_And_Confirmed_Outputs()
    {
        var indicator = new ReversalPivotIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["method"] = ReversalDetectionMethod.ZigZag,
                ["source"] = CandlePriceSource.Close,
                ["reversalAmount"] = 2m,
                ["unit"] = MeasurementUnit.Points,
                ["minimumDepthBars"] = 1,
                ["minimumDistanceBars"] = 1
            }));

        IndicatorResult first = indicator.Update(Context(0, 100));
        IndicatorResult confirmed = indicator.Update(Context(1, 102));

        Assert.True(first.Outputs[PivotOutputKeys.Provisional].IsValid);
        Assert.False(first.Outputs[PivotOutputKeys.Confirmed].IsValid);
        PricePivot pivot = confirmed.Outputs[PivotOutputKeys.Confirmed]
            .Require<PricePivot>(IndicatorValueType.Pivot);
        Assert.Equal(ConfirmationState.Confirmed, pivot.State);
        Assert.Equal(0, pivot.Point.TimestampNanoseconds);
        Assert.Equal(1, pivot.ConfirmationTimestampNanoseconds);
    }

    private static IReadOnlyList<PricePivot> Detect(IReadOnlyList<PriceActionCandle> candles)
    {
        var detector = new LocalPivotDetector(new LocalPivotOptions(2, 2));
        var pivots = new List<PricePivot>();
        for (int index = 0; index < candles.Count; index++)
        {
            PricePivot? pivot = detector.Update(index, candles[index]).Confirmed;
            if (pivot is not null)
            {
                pivots.Add(pivot);
            }
        }

        return pivots;
    }

    private static PriceActionCandle Candle(long timestamp, decimal high, decimal low) =>
        new(timestamp, low, high, low, high, 1);

    private static PricePoint Point(long timestamp, decimal price) => new(timestamp, price);

    private static IndicatorUpdateContext Context(long timestamp, decimal close) => new(
        timestamp,
        timestamp,
        new PriceActionCandle(timestamp, close, close, close, close, 0),
        new Dictionary<string, IndicatorValue>());
}
