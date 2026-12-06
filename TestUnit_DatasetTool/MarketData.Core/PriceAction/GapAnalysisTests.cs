using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class GapAnalysisTests
{
    [Fact]
    public void Detector_Distinguishes_Opening_Gap_From_Range_Gap()
    {
        PriceActionCandle previous = Candle(0, 100, 110, 90, 100);
        PriceActionCandle current = Candle(10, 105, 108, 95, 100);

        GapDetectionResult result = PriceGapDetector.Detect(previous, current);

        PriceGap opening = Assert.IsType<PriceGap>(result.OpeningGap);
        Assert.Null(result.RangeGap);
        Assert.Equal(PriceGapKind.Opening, opening.Kind);
        Assert.Equal(PriceDirection.Up, opening.Direction);
        Assert.Equal((100m, 105m), (opening.Zone.Lower, opening.Zone.Upper));
    }

    [Fact]
    public void Upward_Range_Gap_Uses_Previous_High_And_Current_Low()
    {
        PriceActionCandle previous = Candle(0, 100, 110, 90, 100);
        PriceActionCandle current = Candle(10, 115, 120, 112, 118);

        GapDetectionResult first = PriceGapDetector.Detect(previous, current);
        GapDetectionResult repeated = PriceGapDetector.Detect(previous, current);

        PriceGap range = Assert.IsType<PriceGap>(first.RangeGap);
        Assert.NotNull(first.OpeningGap);
        Assert.Equal((110m, 112m), (range.Zone.Lower, range.Zone.Upper));
        Assert.Equal(2, range.InitialSize);
        Assert.Equal(PriceDirection.Up, range.Direction);
        Assert.Equal(range.Id, repeated.RangeGap!.Id);
    }

    [Fact]
    public void Downward_Range_Gap_Uses_Current_High_And_Previous_Low()
    {
        PriceActionCandle previous = Candle(0, 100, 110, 90, 100);
        PriceActionCandle current = Candle(10, 80, 85, 75, 82);

        PriceGap range = Assert.IsType<PriceGap>(
            PriceGapDetector.Detect(previous, current).RangeGap);

        Assert.Equal((85m, 90m), (range.Zone.Lower, range.Zone.Upper));
        Assert.Equal(PriceDirection.Down, range.Direction);
    }

    [Fact]
    public void Minimum_Size_Filters_Opening_And_Range_Independently()
    {
        PriceActionCandle previous = Candle(0, 100, 110, 90, 100);
        PriceActionCandle current = Candle(10, 112, 115, 111, 114);

        GapDetectionResult result = PriceGapDetector.Detect(previous, current, minimumSize: 5);

        Assert.NotNull(result.OpeningGap);
        Assert.Null(result.RangeGap);
    }

    [Fact]
    public void Upward_Gap_Tracks_Maximum_Penetration_And_Clamps_Fill_To_One_Hundred()
    {
        PriceGap gap = Assert.IsType<PriceGap>(PriceGapDetector.Detect(
            Candle(0, 100, 105, 95, 100),
            Candle(10, 110, 112, 108, 111)).OpeningGap);
        var tracker = new PriceGapTracker(gap);

        GapMetrics initial = tracker.Update(Candle(10, 110, 112, 108, 111));
        GapMetrics partial = tracker.Update(Candle(20, 109, 111, 106, 108));
        GapMetrics filled = tracker.Update(Candle(30, 101, 105, 90, 100));

        Assert.Equal(20, initial.Gap.FillRatio);
        Assert.Equal(40, partial.Gap.FillRatio);
        Assert.Equal(100, filled.Gap.FillRatio);
        Assert.Equal(0, filled.Gap.RemainingSize);
        Assert.True(filled.Gap.IsFilled);
        Assert.Equal(20, filled.FillDurationNanoseconds);
    }

    [Fact]
    public void Downward_Gap_Fills_From_Lower_Bound_Toward_Upper_Bound()
    {
        PriceGap gap = Assert.IsType<PriceGap>(PriceGapDetector.Detect(
            Candle(0, 100, 105, 95, 100),
            Candle(10, 90, 92, 88, 89)).OpeningGap);
        var tracker = new PriceGapTracker(gap);

        GapMetrics away = tracker.Update(Candle(10, 90, 92, 88, 89));
        GapMetrics partial = tracker.Update(Candle(20, 94, 96, 90, 95));
        GapMetrics filled = tracker.Update(Candle(30, 101, 110, 99, 105));

        Assert.Equal(20, away.Gap.FillRatio);
        Assert.Equal(60, partial.Gap.FillRatio);
        Assert.Equal(100, filled.Gap.FillRatio);
    }

    [Fact]
    public void Tracker_Does_Not_Infer_Fill_When_Candle_Remains_Away_From_Zone()
    {
        PriceGap gap = Assert.IsType<PriceGap>(PriceGapDetector.Detect(
            Candle(0, 100, 105, 95, 100),
            Candle(10, 110, 115, 110, 112)).OpeningGap);
        var tracker = new PriceGapTracker(gap);

        GapMetrics result = tracker.Update(Candle(10, 110, 115, 110, 112));

        Assert.Equal(0, result.Gap.MaximumFillSize);
        Assert.Equal(0, result.Gap.FillRatio);
        Assert.Equal(10, result.Gap.RemainingSize);
    }

    [Fact]
    public void Engine_Keeps_Each_Gap_Persistent_And_Selects_The_Latest_Active_One()
    {
        var engine = new PriceGapEngine();
        engine.Update(Candle(0, 100, 105, 95, 100));

        GapEngineResult created = engine.Update(Candle(10, 110, 115, 110, 112));
        GapEngineResult tracked = engine.Update(Candle(20, 112, 116, 108, 114));

        Assert.Equal(2, created.CreatedGaps.Count);
        Assert.Equal(2, tracked.Gaps.Count);
        Assert.NotNull(tracked.SelectedGap);
        Assert.Equal(PriceGapKind.Range, tracked.SelectedGap!.Gap.Kind);
        Assert.All(tracked.Gaps, item => Assert.Equal(10, item.Gap.CreatedAtNanoseconds));
    }

    [Fact]
    public void Indicator_Exposes_New_Gaps_Persistent_Zone_And_Fill_Metrics()
    {
        var indicator = new GapIndicator();
        indicator.Initialize(Initialization());
        indicator.Update(Update(Candle(0, 100, 105, 95, 100)));

        IndicatorResult created = indicator.Update(Update(
            Candle(10, 110, 115, 110, 112)));
        IndicatorResult tracked = indicator.Update(Update(
            Candle(20, 112, 116, 108, 114)));

        Assert.True(created.Outputs[GapOutputKeys.Opening].IsValid);
        Assert.True(created.Outputs[GapOutputKeys.Range].IsValid);
        Assert.Equal(PriceGapKind.Range, created.Outputs[GapOutputKeys.Value]
            .Require<PriceGap>(IndicatorValueType.Gap).Kind);
        Assert.Equal(5m, created.Outputs[GapOutputKeys.Size]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.False(tracked.Outputs[GapOutputKeys.Opening].IsValid);
        Assert.True(tracked.Outputs[GapOutputKeys.Zone].IsValid);
        decimal fill = tracked.Outputs[GapOutputKeys.FillRatio]
            .Require<decimal>(IndicatorValueType.Number);
        Assert.InRange(fill, 0, 100);
    }

    [Fact]
    public void Historical_And_Incremental_Indicator_Execution_Agree_After_Reset()
    {
        IndicatorUpdateContext[] history =
        [
            Update(Candle(0, 100, 105, 95, 100)),
            Update(Candle(10, 110, 115, 110, 112)),
            Update(Candle(20, 105, 112, 100, 108))
        ];
        var indicator = new GapIndicator();
        indicator.Initialize(Initialization());

        IReadOnlyList<IndicatorResult> historical = indicator.CalculateHistory(history);
        indicator.Reset();
        IndicatorResult[] incremental = history.Select(indicator.Update).ToArray();

        Assert.Equal(
            historical.Select(result => result.Outputs[GapOutputKeys.FillRatio]),
            incremental.Select(result => result.Outputs[GapOutputKeys.FillRatio]));
    }

    [Fact]
    public void Default_Catalog_Registers_Gap_Indicator()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<GapIndicator>(registry.Create("gap.detect_and_track"));
    }

    private static PriceActionCandle Candle(
        long timestamp,
        decimal open,
        decimal high,
        decimal low,
        decimal close) => new(timestamp, open, high, low, close, 1);

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>());

    private static IndicatorUpdateContext Update(PriceActionCandle candle) => new(
        candle.TimestampNanoseconds,
        candle.TimestampNanoseconds,
        candle,
        new Dictionary<string, IndicatorValue>());
}
