using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class CompositePresetTests
{
    [Fact]
    public void Default_Catalog_Covers_Every_Requested_Composite_Family()
    {
        CompositePresetRegistry registry = DefaultCompositePresets.Create();
        string[] requiredIds =
        [
            "structure.hh.standard.v1", "structure.hl.standard.v1",
            "structure.lh.standard.v1", "structure.ll.standard.v1",
            "structure.trend.bullish.v1", "structure.trend.bearish.v1",
            "structure.range.standard.v1", "structure.break.bullish.v1",
            "structure.reversal.bearish.v1", "structure.major.standard.v1",
            "structure.minor.standard.v1",
            "movement.impulse.standard.v1", "movement.correction.standard.v1",
            "movement.pullback.standard.v1", "movement.continuation.standard.v1",
            "movement.reversal.standard.v1", "regime.compression.standard.v1",
            "regime.expansion.standard.v1", "regime.consolidation.standard.v1",
            "movement.exhaustion.standard.v1", "movement.overextension.standard.v1",
            "movement.acceleration.standard.v1", "movement.deceleration.standard.v1",
            "candle.doji.standard.v1", "candle.hammer.standard.v1",
            "candle.hanging_man.standard.v1", "candle.inverted_hammer.standard.v1",
            "candle.shooting_star.standard.v1", "candle.pin_bar.bullish.standard.v1",
            "candle.marubozu.standard.v1", "candle.spinning_top.standard.v1",
            "candle.inside_bar.standard.v1", "candle.outside_bar.standard.v1",
            "candle.engulfing.bullish.v1", "candle.harami.bearish.v1",
            "candle.harami_cross.bullish.v1", "candle.tweezer.bearish.v1",
            "candle.morning_evening_star.bullish.v1",
            "candle.three_soldiers_crows.bearish.v1",
            "candle.piercing_dark_cloud.bullish.v1", "candle.three_inside.bearish.v1",
            "candle.three_outside.bullish.v1", "candle.three_methods.bearish.v1",
            "candle.abandoned_baby.bullish.v1", "candle.kicker.bearish.v1",
            "candle.fakey.bullish.v1", "candle.railway_tracks.bearish.v1",
            "pattern.double.bullish.v1", "pattern.triple.bearish.v1",
            "pattern.head_and_shoulders.bullish.v1", "pattern.triangle.bearish.v1",
            "pattern.channel.bullish.v1", "pattern.rectangle.standard.v1",
            "pattern.wedge.bearish.v1", "pattern.flag.bullish.v1",
            "pattern.pennant.bearish.v1", "pattern.diamond.standard.v1",
            "pattern.broadening_formation.standard.v1", "pattern.rounding.bullish.v1",
            "pattern.cup_and_handle.bearish.v1", "pattern.v_reversal.bullish.v1",
            "pattern.adam_and_eve.bearish.v1",
            "reaction.breakout.standard.v1", "reaction.breakdown.standard.v1",
            "reaction.fakeout.bullish.v1", "reaction.retest.standard.v1",
            "reaction.sfp.bearish.v1", "reaction.bull_trap.standard.v1",
            "reaction.bear_trap.standard.v1", "reaction.rejection.standard.v1",
            "reaction.acceptance.standard.v1", "reaction.sr_flip.standard.v1",
            "reaction.opening_range_break.bullish.v1"
        ];

        Assert.True(registry.Presets.Count >= 100);
        Assert.All(requiredIds, id => Assert.Equal(id, registry.Get(id).Id));
        Assert.Equal(Enum.GetValues<CompositePresetCategory>().Length,
            registry.Presets.Select(item => item.Category).Distinct().Count());
    }

    [Fact]
    public void Every_Preset_Is_Versioned_Documented_And_Declarative()
    {
        CompositePresetRegistry registry = DefaultCompositePresets.Create();

        Assert.All(registry.Presets, preset =>
        {
            Assert.True(preset.Version.Major >= 1);
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
            Assert.False(string.IsNullOrWhiteSpace(preset.CriteriaDocumentation));
            Assert.NotEmpty(preset.Criteria);
            Assert.True(preset.Criteria.Count > 0 || preset.Sequence is not null);
        });
    }

    [Fact]
    public void Symmetric_Variants_Share_Family_And_Component_Shape()
    {
        CompositePresetRegistry registry = DefaultCompositePresets.Create();
        CompositePreset hammer = registry.Get("candle.hammer.standard.v1");
        CompositePreset hangingMan = registry.Get("candle.hanging_man.standard.v1");
        CompositePreset doubleBottom = registry.Get("pattern.double.bullish.v1");
        CompositePreset doubleTop = registry.Get("pattern.double.bearish.v1");

        Assert.Equal(hammer.SymmetryFamily, hangingMan.SymmetryFamily);
        Assert.Equal(
            hammer.Criteria.Select(item => item.SourceKey),
            hangingMan.Criteria.Select(item => item.SourceKey));
        Assert.Equal(doubleBottom.SymmetryFamily, doubleTop.SymmetryFamily);
        Assert.Equal(CompositeBias.Bullish, doubleBottom.Bias);
        Assert.Equal(CompositeBias.Bearish, doubleTop.Bias);
        Assert.Equal(doubleBottom.Sequence!.Steps.Count, doubleTop.Sequence!.Steps.Count);
    }

    [Fact]
    public void Thresholds_Are_Overrideable_And_Bounded()
    {
        CompositePreset doji = DefaultCompositePresets.Create()
            .Get("candle.doji.standard.v1");
        var observation = Observation(
            new Dictionary<string, decimal> { [CandleMetricKeys.BodyRatio] = 0.05m });

        Assert.True(CompositePresetEvaluator.Evaluate(doji, observation));
        Assert.False(CompositePresetEvaluator.Evaluate(
            doji,
            observation,
            new Dictionary<string, decimal> { ["maximum_body_ratio"] = 0.01m }));
        Assert.Throws<ArgumentOutOfRangeException>(() => CompositePresetEvaluator.Evaluate(
            doji,
            observation,
            new Dictionary<string, decimal> { ["maximum_body_ratio"] = 2m }));
        Assert.Throws<ArgumentException>(() => CompositePresetEvaluator.Evaluate(
            doji,
            observation,
            new Dictionary<string, decimal> { ["unknown"] = 1m }));
    }

    [Fact]
    public void Missing_Metrics_Do_Not_Default_To_Zero_Or_Create_False_Matches()
    {
        CompositePreset compression = DefaultCompositePresets.Create()
            .Get("regime.compression.standard.v1");

        Assert.False(CompositePresetEvaluator.Evaluate(
            compression,
            Observation(new Dictionary<string, decimal>())));
    }

    [Fact]
    public void Event_Presets_Expose_Ordered_Sequence_Definitions()
    {
        CompositePreset breakout = DefaultCompositePresets.Create()
            .Get("reaction.breakout.standard.v1");
        var wrongOrder = new PriceSequenceEngine([breakout.Sequence!]);
        wrongOrder.Process(Event(InteractionEventKinds.Persistence, 0));
        SequenceEngineResult wrong = wrongOrder.Process(Event(InteractionEventKinds.CrossAbove, 10));
        var correctOrder = new PriceSequenceEngine([breakout.Sequence!]);
        correctOrder.Process(Event(InteractionEventKinds.CrossAbove, 0));
        SequenceEngineResult correct = correctOrder.Process(
            Event(InteractionEventKinds.Persistence, 10));

        Assert.DoesNotContain(wrong.Instances, item => item.State == SequenceState.Confirmed);
        Assert.Contains(correct.Instances, item => item.State == SequenceState.Confirmed);
        Assert.True(CompositePresetEvaluator.Evaluate(
            breakout,
            Observation(
                new Dictionary<string, decimal>(),
                InteractionEventKinds.CrossAbove,
                InteractionEventKinds.Persistence)));
        Assert.False(CompositePresetEvaluator.Evaluate(
            breakout,
            Observation(
                new Dictionary<string, decimal>(),
                InteractionEventKinds.Persistence,
                InteractionEventKinds.CrossAbove)));
    }

    [Fact]
    public void Concepts_Can_Have_Multiple_Registered_Definitions()
    {
        CompositePresetRegistry registry = DefaultCompositePresets.Create();

        Assert.True(registry.FindByConcept("Doji").Count >= 2);
        Assert.True(registry.FindByConcept("Breakout").Count >= 2);
    }

    [Fact]
    public void Composite_Indicator_Evaluates_Selected_Preset_With_User_Overrides()
    {
        var indicator = new CompositePresetIndicator();
        indicator.Initialize(Initialization(
            "candle.doji.standard.v1",
            new Dictionary<string, decimal> { ["maximum_body_ratio"] = 0.05m }));
        var context = Observation(
            new Dictionary<string, decimal> { [CandleMetricKeys.BodyRatio] = 0.04m });

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            10,
            1,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["context"] = new(IndicatorValueType.CompositeContext, context)
            }));

        Assert.True(result.Outputs[CompositeOutputKeys.Match]
            .Require<bool>(IndicatorValueType.Boolean));
        Assert.Equal(1m, result.Outputs[CompositeOutputKeys.Version]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Registry_Accepts_Custom_Presets_But_Rejects_Duplicate_Ids()
    {
        var registry = new CompositePresetRegistry();
        var preset = new CompositePreset(
            "custom.v1",
            "Custom",
            CompositePresetCategory.MovementRegime,
            CompositeBias.Neutral,
            new Version(1, 0),
            "Custom description.",
            "A configurable event must occur.",
            [new CompositeCriterion("custom.event", CompositeComparison.EventOccurred)],
            []);

        registry.Register(preset);

        Assert.Equal(preset, registry.Get("custom.v1"));
        Assert.Throws<InvalidOperationException>(() => registry.Register(preset));
    }

    [Fact]
    public void Default_Indicator_Catalog_Registers_Composite_Evaluator()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<CompositePresetIndicator>(registry.Create("composite.preset"));
    }

    private static CompositeObservation Observation(
        IReadOnlyDictionary<string, decimal> metrics,
        params string[] events) => new(
            metrics,
            events);

    private static PriceActionEvent Event(string kind, long timestamp) => new(
        Guid.NewGuid(), kind, timestamp, timestamp,
        ConfirmationState.Confirmed, timestamp);

    private static IndicatorInitializationContext Initialization(
        string presetId,
        IReadOnlyDictionary<string, decimal> overrides) => new(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["presetId"] = presetId,
                ["parameterOverrides"] = overrides
            });
}
