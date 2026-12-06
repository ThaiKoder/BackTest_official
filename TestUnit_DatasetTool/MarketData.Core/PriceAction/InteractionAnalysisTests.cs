using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class InteractionAnalysisTests
{
    [Fact]
    public void Targets_Evaluate_Levels_Zones_Lines_And_Curves_Through_One_Contract()
    {
        PriceLevel level = PriceLevelFactory.Manual(100, 0);
        PriceZone zone = PriceZoneFactory.Between(90, 110, 0);
        var line = new LineInteractionTarget(Guid.NewGuid(), new PriceLine(2, 100));
        var curve = new CurveInteractionTarget(
            Guid.NewGuid(), new PriceCurve([0, 10, 100], 0, 10));

        Assert.Equal(new InteractionTargetRange(100, 100),
            new HorizontalInteractionTarget(level).Evaluate(5));
        Assert.Equal(new InteractionTargetRange(90, 110),
            new ZoneInteractionTarget(zone).Evaluate(5));
        Assert.Equal(new InteractionTargetRange(110, 110), line.Evaluate(5));
        Assert.Equal(new InteractionTargetRange(105, 105), curve.Evaluate(5));
    }

    [Fact]
    public void Touch_Is_A_Transition_And_Consecutive_Inside_Bars_Do_Not_Repeat_It()
    {
        var detector = Detector(new InteractionOptions(Tolerance: 1));

        detector.Update(Candle(0, 95));
        InteractionUpdateResult entered = detector.Update(Candle(10, 100));
        InteractionUpdateResult remained = detector.Update(Candle(20, 100.5m));

        Assert.Contains(entered.Events, item => item.Kind == InteractionEventKinds.Touch);
        Assert.Contains(entered.Events, item => item.Kind == InteractionEventKinds.EnterZone);
        Assert.DoesNotContain(remained.Events, item => item.Kind == InteractionEventKinds.Touch);
    }

    [Fact]
    public void Close_Cross_Is_Emitted_Once_While_Price_Remains_Beyond_Target()
    {
        var detector = Detector();
        detector.Update(Candle(0, 95));

        InteractionUpdateResult crossed = detector.Update(Candle(10, 105, 106, 94));
        InteractionUpdateResult remained = detector.Update(Candle(20, 106));

        Assert.Contains(crossed.Events, item => item.Kind == InteractionEventKinds.CrossAbove);
        Assert.Contains(crossed.Events, item => item.Kind == InteractionEventKinds.CloseCross);
        Assert.Contains(crossed.Events, item => item.Kind == InteractionEventKinds.Touch);
        Assert.DoesNotContain(remained.Events, item =>
            item.Kind is InteractionEventKinds.CrossAbove or InteractionEventKinds.CloseCross);
    }

    [Fact]
    public void Wick_Cross_Is_Distinct_From_Close_Cross()
    {
        var detector = Detector();
        detector.Update(Candle(0, 95));

        InteractionUpdateResult wick = detector.Update(Candle(10, 95, 105, 94));

        Assert.Contains(wick.Events, item => item.Kind == InteractionEventKinds.WickCross);
        Assert.DoesNotContain(wick.Events, item => item.Kind == InteractionEventKinds.CloseCross);
    }

    [Fact]
    public void High_Source_Can_Cross_Without_Producing_A_Close_Cross()
    {
        var detector = Detector(new InteractionOptions(Source: InteractionPriceSource.High));
        detector.Update(Candle(0, 95));

        InteractionUpdateResult result = detector.Update(Candle(10, 95, 105, 94));

        Assert.Contains(result.Events, item => item.Kind == InteractionEventKinds.CrossAbove);
        Assert.Contains(result.Events, item => item.Kind == InteractionEventKinds.WickCross);
        Assert.DoesNotContain(result.Events, item => item.Kind == InteractionEventKinds.CloseCross);
    }

    [Fact]
    public void Rejection_Requires_A_Touch_Then_Minimum_Move_In_Initial_Direction()
    {
        var detector = Detector(new InteractionOptions(
            Direction: PriceDirection.Down,
            MinimumDistance: 5,
            MaximumDurationNanoseconds: 20));
        detector.Update(Candle(0, 95));
        detector.Update(Candle(10, 100));

        InteractionUpdateResult rejected = detector.Update(Candle(20, 94));

        PriceActionEvent rejection = Assert.Single(
            rejected.Events.Where(item => item.Kind == InteractionEventKinds.Rejection));
        Assert.Equal(6m, rejection.Data!["reaction_magnitude"]);
    }

    [Fact]
    public void Persistence_Requires_Configured_Number_Of_Closes_After_Cross()
    {
        var detector = Detector(new InteractionOptions(RequiredCloses: 2));
        detector.Update(Candle(0, 95));

        InteractionUpdateResult first = detector.Update(Candle(10, 105));
        InteractionUpdateResult second = detector.Update(Candle(20, 106));
        InteractionUpdateResult third = detector.Update(Candle(30, 107));

        Assert.DoesNotContain(first.Events, item => item.Kind == InteractionEventKinds.Persistence);
        Assert.Contains(second.Events, item => item.Kind == InteractionEventKinds.Persistence);
        Assert.DoesNotContain(third.Events, item => item.Kind == InteractionEventKinds.Persistence);
    }

    [Fact]
    public void Cross_Waits_For_Minimum_Penetration_Without_Repeating_After_Confirmation()
    {
        var detector = Detector(new InteractionOptions(MinimumDepth: 2));
        detector.Update(Candle(0, 95));

        InteractionUpdateResult shallow = detector.Update(Candle(10, 101));
        InteractionUpdateResult confirmed = detector.Update(Candle(20, 103));
        InteractionUpdateResult remained = detector.Update(Candle(30, 104));

        Assert.DoesNotContain(shallow.Events, item => item.Kind == InteractionEventKinds.CrossAbove);
        Assert.Contains(confirmed.Events, item => item.Kind == InteractionEventKinds.CrossAbove);
        Assert.DoesNotContain(remained.Events, item => item.Kind == InteractionEventKinds.CrossAbove);
    }

    [Fact]
    public void Explicit_Confirmation_Produces_Provisional_Events()
    {
        var detector = Detector(new InteractionOptions(
            ConfirmationMode: ConfirmationMode.Explicit));
        detector.Update(Candle(0, 95));

        InteractionUpdateResult result = detector.Update(Candle(10, 105));

        Assert.NotEmpty(result.Events);
        Assert.All(result.Events, item => Assert.Equal(ConfirmationState.Provisional, item.State));
        Assert.All(result.Events, item => Assert.Null(item.ConfirmationTimestampNanoseconds));
    }

    [Fact]
    public void Consecutive_Touches_Are_Only_Countable_When_Explicitly_Enabled()
    {
        var detector = Detector(new InteractionOptions(CountConsecutiveTouches: true));

        InteractionUpdateResult first = detector.Update(Candle(0, 100));
        InteractionUpdateResult second = detector.Update(Candle(10, 100));

        Assert.Contains(first.Events, item => item.Kind == InteractionEventKinds.Touch);
        Assert.Contains(second.Events, item => item.Kind == InteractionEventKinds.Touch);
    }

    [Fact]
    public void Cross_Return_And_Reentry_Are_Separate_Transitions()
    {
        var detector = Detector();
        detector.Update(Candle(0, 95));
        detector.Update(Candle(10, 105));

        InteractionUpdateResult returned = detector.Update(Candle(20, 100));
        InteractionUpdateResult reentered = detector.Update(Candle(30, 95));

        Assert.Contains(returned.Events, item => item.Kind == InteractionEventKinds.Return);
        Assert.Contains(returned.Events, item => item.Kind == InteractionEventKinds.EnterZone);
        Assert.Contains(reentered.Events, item => item.Kind == InteractionEventKinds.Reentry);
        Assert.Contains(reentered.Events, item => item.Kind == InteractionEventKinds.ExitZone);
    }

    [Fact]
    public void Detector_Tracks_Time_Inside_Time_Outside_Depth_And_Maximum_Excursion()
    {
        var detector = Detector();
        detector.Update(Candle(0, 95));
        detector.Update(Candle(10, 100));
        detector.Update(Candle(20, 100));

        InteractionUpdateResult result = detector.Update(Candle(30, 108));

        Assert.Equal(20, result.TimeInsideNanoseconds);
        Assert.Equal(10, result.TimeOutsideNanoseconds);
        Assert.Equal(8, result.PenetrationDepth);
        Assert.Equal(8, result.MaximumExcursion);
    }

    [Fact]
    public void Indicator_History_Composes_With_Level_Metrics_And_Summaries()
    {
        PriceLevel level = PriceLevelFactory.Manual(100, 0);
        IPriceInteractionTarget target = new HorizontalInteractionTarget(level);
        var indicator = new PriceInteractionIndicator();
        indicator.Initialize(Initialization());
        indicator.Update(Update(0, Candle(0, 95), target));
        IndicatorResult crossed = indicator.Update(Update(10, Candle(10, 105), target));
        EventSequence sequence = crossed.Outputs[InteractionOutputKeys.Events]
            .Require<EventSequence>(IndicatorValueType.Sequence);
        var metrics = new LevelMetricsIndicator();
        metrics.Initialize(Initialization());

        IndicatorResult measured = metrics.Update(new IndicatorUpdateContext(
            10,
            2,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["level"] = new(IndicatorValueType.Level, level),
                ["price"] = new(IndicatorValueType.Number, 105m),
                ["interactions"] = new(IndicatorValueType.Sequence, sequence)
            }));

        Assert.Equal(1m, measured.Outputs[LevelZoneOutputKeys.LevelTouchCount]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(1m, measured.Outputs[LevelZoneOutputKeys.LevelCrossCount]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(0m, measured.Outputs[LevelZoneOutputKeys.LevelTimeSinceTouch]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Default_Catalog_Registers_Target_Adapters_And_Interaction_Detector()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<LevelInteractionTargetIndicator>(registry.Create("interaction.target.level"));
        Assert.IsType<ZoneInteractionTargetIndicator>(registry.Create("interaction.target.zone"));
        Assert.IsType<LineInteractionTargetIndicator>(registry.Create("interaction.target.line"));
        Assert.IsType<CurveInteractionTargetIndicator>(registry.Create("interaction.target.curve"));
        Assert.IsType<PriceInteractionIndicator>(registry.Create("interaction.detect"));
    }

    private static PriceInteractionDetector Detector(InteractionOptions? options = null) =>
        new(
            new HorizontalInteractionTarget(PriceLevelFactory.Manual(100, 0)),
            options);

    private static PriceActionCandle Candle(
        long timestamp,
        decimal close,
        decimal? high = null,
        decimal? low = null) => new(
            timestamp,
            close,
            high ?? close,
            low ?? close,
            close,
            1);

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>());

    private static IndicatorUpdateContext Update(
        long timestamp,
        PriceActionCandle candle,
        IPriceInteractionTarget target) => new(
            timestamp,
            timestamp,
            candle,
            new Dictionary<string, IndicatorValue>
            {
                ["target"] = new(IndicatorValueType.InteractionTarget, target)
            });
}
