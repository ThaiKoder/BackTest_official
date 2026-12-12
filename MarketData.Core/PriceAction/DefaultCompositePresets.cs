namespace MarketData.Core.PriceAction;

public static class DefaultCompositePresets
{
    private static readonly Version Version1 = new(1, 0);

    public static CompositePresetRegistry Create()
    {
        var registry = new CompositePresetRegistry();
        RegisterMarketStructure(registry);
        RegisterMovements(registry);
        RegisterCandlesticks(registry);
        RegisterChartPatterns(registry);
        RegisterLevelReactions(registry);
        return registry;
    }

    private static void RegisterMarketStructure(CompositePresetRegistry registry)
    {
        AddEvent(registry, "structure.hh.standard.v1", "HH", CompositePresetCategory.MarketStructure,
            CompositeBias.Bullish, ["pivot.hh"], "Confirmed pivot high exceeds the preceding confirmed high.",
            "structure.extreme_progression");
        AddEvent(registry, "structure.hl.standard.v1", "HL", CompositePresetCategory.MarketStructure,
            CompositeBias.Bullish, ["pivot.hl"], "Confirmed pivot low exceeds the preceding confirmed low.",
            "structure.retracement_progression");
        AddEvent(registry, "structure.lh.standard.v1", "LH", CompositePresetCategory.MarketStructure,
            CompositeBias.Bearish, ["pivot.lh"], "Confirmed pivot high is below the preceding confirmed high.",
            "structure.retracement_progression");
        AddEvent(registry, "structure.ll.standard.v1", "LL", CompositePresetCategory.MarketStructure,
            CompositeBias.Bearish, ["pivot.ll"], "Confirmed pivot low is below the preceding confirmed low.",
            "structure.extreme_progression");
        AddNamedSymmetricEventPair(registry, "structure.trend", "Bullish Trend", "Bearish Trend", CompositePresetCategory.MarketStructure,
            ["pivot.hh", "pivot.hl"], ["pivot.ll", "pivot.lh"],
            "Alternating higher highs/lows or lower lows/highs confirm directional structure.");
        AddEvent(registry, "structure.range.standard.v1", "Range", CompositePresetCategory.MarketStructure,
            CompositeBias.Neutral, ["pivot.equal_high", "pivot.equal_low"],
            "Comparable confirmed boundaries contain price without a confirmed break.");
        AddSymmetricEventPair(registry, "structure.break", "Break of Structure",
            CompositePresetCategory.MarketStructure,
            ["structure.high", InteractionEventKinds.CrossAbove],
            ["structure.low", InteractionEventKinds.CrossBelow],
            "A close transition crosses the latest structural boundary in trend direction.");
        AddSymmetricEventPair(registry, "structure.reversal", "Market Structure Reversal",
            CompositePresetCategory.MarketStructure,
            ["pivot.ll", InteractionEventKinds.CrossAbove],
            ["pivot.hh", InteractionEventKinds.CrossBelow],
            "Price breaks the opposing structural boundary after contrary structure.");
        AddEvent(registry, "structure.major.standard.v1", "Major Structure",
            CompositePresetCategory.MarketStructure, CompositeBias.Neutral,
            ["pivot.major"], "Pivots selected by the configurable major-strength filter.");
        AddEvent(registry, "structure.minor.standard.v1", "Minor Structure",
            CompositePresetCategory.MarketStructure, CompositeBias.Neutral,
            ["pivot.minor"], "Pivots selected by the configurable minor-strength filter.");
    }

    private static void RegisterMovements(CompositePresetRegistry registry)
    {
        CompositeParameterDefinition minMagnitude = Parameter("minimum_magnitude", 1, 0);
        CompositeParameterDefinition minEfficiency = Parameter("minimum_efficiency", 0.65m, 0, 1);
        AddMetric(registry, "movement.impulse.standard.v1", "Impulse", CompositeBias.Neutral,
            "Magnitude and path efficiency exceed configurable minima.",
            [minMagnitude, minEfficiency],
            [AtLeast(MovementOutputKeys.Magnitude, minMagnitude.Key),
             AtLeast(MovementOutputKeys.Efficiency, minEfficiency.Key)]);
        AddMetric(registry, "movement.correction.standard.v1", "Correction", CompositeBias.Neutral,
            "Retracement remains inside a configurable corrective interval.",
            [Parameter("minimum_retracement", 0.2m, 0, 10), Parameter("maximum_retracement", 0.8m, 0, 10)],
            [AtLeast(MovementOutputKeys.Retracement, "minimum_retracement"),
             AtMost(MovementOutputKeys.Retracement, "maximum_retracement")]);
        AddEvent(registry, "movement.pullback.standard.v1", "Pullback",
            CompositePresetCategory.MovementRegime, CompositeBias.Neutral,
            ["movement.impulse", "movement.correction"],
            "A correction follows a directional impulse without invalidating its origin.");
        AddEvent(registry, "movement.continuation.standard.v1", "Continuation",
            CompositePresetCategory.MovementRegime, CompositeBias.Neutral,
            ["movement.impulse", "movement.correction", "movement.resume"],
            "Price resumes the initial impulse direction after a correction.");
        AddEvent(registry, "movement.reversal.standard.v1", "Reversal",
            CompositePresetCategory.MovementRegime, CompositeBias.Neutral,
            ["movement.impulse", "movement.opposite_break"],
            "An opposing movement invalidates the initial impulse boundary.");
        AddMetric(registry, "regime.compression.standard.v1", "Compression", CompositeBias.Neutral,
            "Relative range is below a configurable ceiling.",
            [Parameter("maximum_relative_range", 0.75m, 0)],
            [AtMost(VolatilityOutputKeys.RelativeRange, "maximum_relative_range")]);
        AddMetric(registry, "regime.expansion.standard.v1", "Expansion", CompositeBias.Neutral,
            "Relative range is above a configurable floor.",
            [Parameter("minimum_relative_range", 1.25m, 0)],
            [AtLeast(VolatilityOutputKeys.RelativeRange, "minimum_relative_range")]);
        AddMetric(registry, "regime.consolidation.standard.v1", "Consolidation", CompositeBias.Neutral,
            "Low path efficiency and low relative range coexist.",
            [Parameter("maximum_efficiency", 0.35m, 0, 1), Parameter("maximum_relative_range", 0.9m, 0)],
            [AtMost(MovementOutputKeys.Efficiency, "maximum_efficiency"),
             AtMost(VolatilityOutputKeys.RelativeRange, "maximum_relative_range")]);
        AddMetric(registry, "movement.exhaustion.standard.v1", "Exhaustion", CompositeBias.Neutral,
            "Acceleration falls below a configurable ceiling after extension.",
            [Parameter("maximum_acceleration", 0m), Parameter("minimum_extension", 1m, 0)],
            [AtMost(MovementOutputKeys.Acceleration, "maximum_acceleration"),
             AtLeast(MovementOutputKeys.Extension, "minimum_extension")]);
        AddMetric(registry, "movement.overextension.standard.v1", "Overextension", CompositeBias.Neutral,
            "Extension relative to its reference exceeds a configurable multiple.",
            [Parameter("minimum_extension", 1.5m, 0)],
            [AtLeast(MovementOutputKeys.Extension, "minimum_extension")]);
        AddMetric(registry, "movement.acceleration.standard.v1", "Acceleration", CompositeBias.Neutral,
            "Movement acceleration exceeds a configurable threshold.",
            [Parameter("minimum_acceleration", 0m)],
            [AtLeast(MovementOutputKeys.Acceleration, "minimum_acceleration")]);
        AddMetric(registry, "movement.deceleration.standard.v1", "Deceleration", CompositeBias.Neutral,
            "Movement acceleration falls below a configurable threshold.",
            [Parameter("maximum_acceleration", 0m)],
            [AtMost(MovementOutputKeys.Acceleration, "maximum_acceleration")]);
    }

    private static void RegisterCandlesticks(CompositePresetRegistry registry)
    {
        AddMetric(registry, "candle.doji.standard.v1", "Doji", CompositeBias.Neutral,
            "Body ratio does not exceed the configurable doji ceiling.",
            [Parameter("maximum_body_ratio", 0.1m, 0, 1)],
            [AtMost(CandleMetricKeys.BodyRatio, "maximum_body_ratio")]);
        AddMetric(registry, "candle.doji.long_legged.v1", "Doji", CompositeBias.Neutral,
            "Small body with both wick ratios above configurable minima.",
            [Parameter("maximum_body_ratio", 0.1m, 0, 1), Parameter("minimum_wick_ratio", 0.35m, 0, 1)],
            [AtMost(CandleMetricKeys.BodyRatio, "maximum_body_ratio"),
             AtLeast(CandleMetricKeys.UpperWickRatio, "minimum_wick_ratio"),
             AtLeast(CandleMetricKeys.LowerWickRatio, "minimum_wick_ratio")]);
        AddWickBodyPair(registry, "hammer", "Hammer", lowerWick: true,
            CompositeBias.Bullish, "Long lower wick and compact body after bearish context.",
            "long_lower_wick");
        AddWickBodyPair(registry, "hanging_man", "Hanging Man", lowerWick: true,
            CompositeBias.Bearish, "Hammer geometry after bullish context.",
            "long_lower_wick");
        AddWickBodyPair(registry, "inverted_hammer", "Inverted Hammer", lowerWick: false,
            CompositeBias.Bullish, "Long upper wick and compact body after bearish context.",
            "long_upper_wick");
        AddWickBodyPair(registry, "shooting_star", "Shooting Star", lowerWick: false,
            CompositeBias.Bearish, "Inverted-hammer geometry after bullish context.",
            "long_upper_wick");
        AddAlias(
            registry,
            "candle.pin_bar.bullish.standard.v1",
            "Pin Bar",
            "candle.hammer.standard.v1",
            "Dominant lower rejection wick.",
            "pin_bar");
        AddAlias(
            registry,
            "candle.pin_bar.bearish.standard.v1",
            "Pin Bar",
            "candle.shooting_star.standard.v1",
            "Dominant upper rejection wick.",
            "pin_bar");
        AddMetric(registry, "candle.marubozu.standard.v1", "Marubozu", CompositeBias.Neutral,
            "Body ratio is high and both wick ratios stay below their ceiling.",
            [Parameter("minimum_body_ratio", 0.9m, 0, 1), Parameter("maximum_wick_ratio", 0.05m, 0, 1)],
            [AtLeast(CandleMetricKeys.BodyRatio, "minimum_body_ratio"),
             AtMost(CandleMetricKeys.UpperWickRatio, "maximum_wick_ratio"),
             AtMost(CandleMetricKeys.LowerWickRatio, "maximum_wick_ratio")]);
        AddMetric(registry, "candle.spinning_top.standard.v1", "Spinning Top", CompositeBias.Neutral,
            "Small body and two material wicks.",
            [Parameter("maximum_body_ratio", 0.3m, 0, 1), Parameter("minimum_wick_ratio", 0.2m, 0, 1)],
            [AtMost(CandleMetricKeys.BodyRatio, "maximum_body_ratio"),
             AtLeast(CandleMetricKeys.UpperWickRatio, "minimum_wick_ratio"),
             AtLeast(CandleMetricKeys.LowerWickRatio, "minimum_wick_ratio")]);

        string[] neutral = ["Inside Bar", "Outside Bar"];
        foreach (string concept in neutral)
        {
            AddNamedEvent(registry, concept, CompositeBias.Neutral, $"candle.{Slug(concept)}");
        }

        (string Family, string Bullish, string Bearish)[] directional =
        [
            ("Engulfing", "Bullish Engulfing", "Bearish Engulfing"),
            ("Harami", "Bullish Harami", "Bearish Harami"),
            ("Harami Cross", "Bullish Harami Cross", "Bearish Harami Cross"),
            ("Tweezer", "Tweezer Bottom", "Tweezer Top"),
            ("Morning Evening Star", "Morning Star", "Evening Star"),
            ("Three Soldiers Crows", "Three White Soldiers", "Three Black Crows"),
            ("Piercing Dark Cloud", "Piercing Line", "Dark Cloud Cover"),
            ("Three Inside", "Three Inside Up", "Three Inside Down"),
            ("Three Outside", "Three Outside Up", "Three Outside Down"),
            ("Three Methods", "Rising Three Methods", "Falling Three Methods"),
            ("Abandoned Baby", "Bullish Abandoned Baby", "Bearish Abandoned Baby"),
            ("Kicker", "Bullish Kicker", "Bearish Kicker"),
            ("Fakey", "Bullish Fakey", "Bearish Fakey"),
            ("Railway Tracks", "Bullish Railway Tracks", "Bearish Railway Tracks")
        ];
        foreach ((string family, string bullish, string bearish) in directional)
        {
            string slug = Slug(family);
            AddNamedSymmetricEventPair(
                registry,
                $"candle.{slug}",
                bullish,
                bearish,
                CompositePresetCategory.Candlestick,
                [$"candle.{slug}.bullish"],
                [$"candle.{slug}.bearish"],
                "Configured multi-candle interval, direction and gap relations are satisfied.");
        }
    }

    private static void RegisterChartPatterns(CompositePresetRegistry registry)
    {
        (string Family, string Bullish, string Bearish)[] symmetric =
        [
            ("Double", "Double Bottom", "Double Top"),
            ("Triple", "Triple Bottom", "Triple Top"),
            ("Head and Shoulders", "Inverse Head and Shoulders", "Head and Shoulders"),
            ("Rounding", "Rounding Bottom", "Rounding Top"),
            ("Cup and Handle", "Cup and Handle", "Inverse Cup and Handle"),
            ("V Reversal", "V Bottom", "V Top"),
            ("Adam and Eve", "Adam and Eve Bottom", "Adam and Eve Top")
        ];
        foreach ((string family, string bullish, string bearish) in symmetric)
        {
            string slug = Slug(family);
            AddNamedSymmetricEventPair(
                registry,
                $"pattern.{slug}",
                bullish,
                bearish,
                CompositePresetCategory.ChartPattern,
                [$"pattern.{slug}.formation.bullish", "pattern.confirm.bullish"],
                [$"pattern.{slug}.formation.bearish", "pattern.confirm.bearish"],
                "Pivot/curve similarity forms the shape, then an interaction confirms it.");
        }

        (string Family, string Bullish, string Bearish)[] directional =
        [
            ("Triangle", "Ascending Triangle", "Descending Triangle"),
            ("Channel", "Bullish Channel", "Bearish Channel"),
            ("Wedge", "Falling Wedge", "Rising Wedge"),
            ("Flag", "Bull Flag", "Bear Flag"),
            ("Pennant", "Bull Pennant", "Bear Pennant")
        ];
        foreach ((string family, string bullish, string bearish) in directional)
        {
            string slug = Slug(family);
            AddNamedSymmetricEventPair(
                registry,
                $"pattern.{slug}",
                bullish,
                bearish,
                CompositePresetCategory.ChartPattern,
                [$"geometry.{slug}.bullish", "pattern.confirm.bullish"],
                [$"geometry.{slug}.bearish", "pattern.confirm.bearish"],
                "Pivot-derived boundaries satisfy directional geometry before confirmation.");
        }

        string[] neutral = ["Symmetrical Triangle", "Rectangle", "Diamond", "Broadening Formation"];
        foreach (string concept in neutral)
        {
            AddEvent(
                registry,
                $"pattern.{Slug(concept)}.standard.v1",
                concept,
                CompositePresetCategory.ChartPattern,
                CompositeBias.Neutral,
                [$"geometry.{Slug(concept)}", "pattern.confirm"],
                "Pivot-derived boundaries satisfy the configured geometry before confirmation.");
        }
    }

    private static void RegisterLevelReactions(CompositePresetRegistry registry)
    {
        AddEvent(registry, "reaction.breakout.standard.v1", "Breakout",
            CompositePresetCategory.LevelReaction, CompositeBias.Bullish,
            [InteractionEventKinds.CrossAbove, InteractionEventKinds.Persistence],
            "An upward close-cross is accepted beyond the target.", "reaction.break");
        AddEvent(registry, "reaction.breakout.conservative.v1", "Breakout",
            CompositePresetCategory.LevelReaction, CompositeBias.Bullish,
            [InteractionEventKinds.CrossAbove, InteractionEventKinds.Return,
             InteractionEventKinds.MoveAway],
            "An upward cross survives a return and renewed move away.", "reaction.break");
        AddEvent(registry, "reaction.breakdown.standard.v1", "Breakdown",
            CompositePresetCategory.LevelReaction, CompositeBias.Bearish,
            [InteractionEventKinds.CrossBelow, InteractionEventKinds.Persistence],
            "A downward close-cross is accepted beyond the target.", "reaction.break");
        AddSymmetricEventPair(registry, "reaction.fakeout", "Fakeout",
            CompositePresetCategory.LevelReaction,
            [InteractionEventKinds.CrossBelow, InteractionEventKinds.Reentry],
            [InteractionEventKinds.CrossAbove, InteractionEventKinds.Reentry],
            "A cross fails and price returns to its initial side.");
        AddEvent(registry, "reaction.retest.standard.v1", "Retest",
            CompositePresetCategory.LevelReaction, CompositeBias.Neutral,
            [InteractionEventKinds.CloseCross, InteractionEventKinds.Return,
             InteractionEventKinds.Rejection],
            "A confirmed cross is followed by a return and rejection.");
        AddSymmetricEventPair(registry, "reaction.sfp", "Swing Failure Pattern",
            CompositePresetCategory.LevelReaction,
            [InteractionEventKinds.WickCross, InteractionEventKinds.Rejection],
            [InteractionEventKinds.WickCross, InteractionEventKinds.Rejection],
            "A wick crosses a swing target while the close remains inside, then rejects.");
        AddEvent(registry, "reaction.bull_trap.standard.v1", "Bull Trap",
            CompositePresetCategory.LevelReaction, CompositeBias.Bearish,
            [InteractionEventKinds.CrossAbove, InteractionEventKinds.Reentry],
            "An upward breakout fails back below its target.", "reaction.trap");
        AddEvent(registry, "reaction.bear_trap.standard.v1", "Bear Trap",
            CompositePresetCategory.LevelReaction, CompositeBias.Bullish,
            [InteractionEventKinds.CrossBelow, InteractionEventKinds.Reentry],
            "A downward breakdown fails back above its target.", "reaction.trap");
        AddEvent(registry, "reaction.rejection.standard.v1", "Rejection",
            CompositePresetCategory.LevelReaction, CompositeBias.Neutral,
            [InteractionEventKinds.Touch, InteractionEventKinds.Rejection],
            "A target contact is followed by the configured minimum move away.");
        AddEvent(registry, "reaction.acceptance.standard.v1", "Acceptance",
            CompositePresetCategory.LevelReaction, CompositeBias.Neutral,
            [InteractionEventKinds.CloseCross, InteractionEventKinds.Persistence],
            "Price persists beyond a crossed target for the configured closes/duration.");
        AddAlias(
            registry,
            "reaction.sr_flip.standard.v1",
            "Support/Resistance Flip",
            "reaction.retest.standard.v1",
            "A crossed target rejects price from its opposite side.");
        AddSymmetricEventPair(registry, "reaction.opening_range_break", "Opening Range Breakout",
            CompositePresetCategory.LevelReaction,
            ["opening_range.complete", InteractionEventKinds.CrossAbove],
            ["opening_range.complete", InteractionEventKinds.CrossBelow],
            "Price crosses a completed opening-range boundary.");
    }

    private static void AddWickBodyPair(
        CompositePresetRegistry registry,
        string id,
        string concept,
        bool lowerWick,
        CompositeBias bias,
        string documentation,
        string? symmetryFamily = null)
    {
        CompositeParameterDefinition minWick = Parameter("minimum_wick_ratio", 0.6m, 0, 1);
        CompositeParameterDefinition maxBody = Parameter("maximum_body_ratio", 0.35m, 0, 1);
        AddMetric(
            registry,
            $"candle.{id}.standard.v1",
            concept,
            bias,
            documentation,
            [minWick, maxBody],
            [AtLeast(
                 lowerWick ? CandleMetricKeys.LowerWickRatio : CandleMetricKeys.UpperWickRatio,
                 minWick.Key),
             AtMost(CandleMetricKeys.BodyRatio, maxBody.Key)],
            symmetryFamily ?? id);
    }

    private static void AddAlias(
        CompositePresetRegistry registry,
        string id,
        string concept,
        string canonicalId,
        string documentation,
        string? symmetryFamily = null)
    {
        CompositePreset canonical = registry.Get(canonicalId);
        registry.Register(canonical with
        {
            Id = id,
            Concept = concept,
            Description = $"Compatibility alias for {canonical.Concept}.",
            CriteriaDocumentation = documentation,
            SymmetryFamily = symmetryFamily ?? canonical.SymmetryFamily
        });
    }

    private static void AddNamedEvent(
        CompositePresetRegistry registry,
        string concept,
        CompositeBias bias,
        string eventKind) => AddEvent(
            registry,
            $"candle.{Slug(concept)}.standard.v1",
            concept,
            CompositePresetCategory.Candlestick,
            bias,
            [eventKind],
            "The configured candle interval relations emit the named event.");

    private static void AddSymmetricEventPair(
        CompositePresetRegistry registry,
        string idPrefix,
        string concept,
        CompositePresetCategory category,
        IReadOnlyList<string> bullishEvents,
        IReadOnlyList<string> bearishEvents,
        string documentation)
    {
        AddNamedSymmetricEventPair(
            registry,
            idPrefix,
            concept,
            concept,
            category,
            bullishEvents,
            bearishEvents,
            documentation);
    }

    private static void AddNamedSymmetricEventPair(
        CompositePresetRegistry registry,
        string idPrefix,
        string bullishConcept,
        string bearishConcept,
        CompositePresetCategory category,
        IReadOnlyList<string> bullishEvents,
        IReadOnlyList<string> bearishEvents,
        string documentation)
    {
        AddEvent(registry, $"{idPrefix}.bullish.v1", bullishConcept, category,
            CompositeBias.Bullish, bullishEvents, documentation, idPrefix);
        AddEvent(registry, $"{idPrefix}.bearish.v1", bearishConcept, category,
            CompositeBias.Bearish, bearishEvents, documentation, idPrefix);
    }

    private static void AddEvent(
        CompositePresetRegistry registry,
        string id,
        string concept,
        CompositePresetCategory category,
        CompositeBias bias,
        IReadOnlyList<string> eventKinds,
        string documentation,
        string? symmetryFamily = null)
    {
        SequenceStepDefinition[] steps = eventKinds
            .Select((kind, index) => new SequenceStepDefinition(
                $"step_{index + 1}",
                new HashSet<string>([kind], StringComparer.Ordinal)))
            .ToArray();
        registry.Register(new CompositePreset(
            id,
            concept,
            category,
            bias,
            Version1,
            $"Composable {concept} preset.",
            documentation,
            eventKinds.Select(kind => new CompositeCriterion(
                kind, CompositeComparison.EventOccurred)).ToArray(),
            [],
            new SequenceDefinition(id, steps),
            symmetryFamily));
    }

    private static void AddMetric(
        CompositePresetRegistry registry,
        string id,
        string concept,
        CompositeBias bias,
        string documentation,
        IReadOnlyList<CompositeParameterDefinition> parameters,
        IReadOnlyList<CompositeCriterion> criteria,
        string? symmetryFamily = null) => registry.Register(new CompositePreset(
            id,
            concept,
            concept is "Doji" or "Hammer" or "Hanging Man" or "Inverted Hammer" or
                "Shooting Star" or "Pin Bar" or "Marubozu" or "Spinning Top"
                ? CompositePresetCategory.Candlestick
                : CompositePresetCategory.MovementRegime,
            bias,
            Version1,
            $"Composable {concept} preset.",
            documentation,
            criteria,
            parameters,
            SymmetryFamily: symmetryFamily));

    private static CompositeCriterion AtLeast(string source, string parameter) =>
        new(source, CompositeComparison.GreaterOrEqual, parameter);

    private static CompositeCriterion AtMost(string source, string parameter) =>
        new(source, CompositeComparison.LessOrEqual, parameter);

    private static CompositeParameterDefinition Parameter(
        string key,
        decimal value,
        decimal? minimum = null,
        decimal? maximum = null) => new(key, value, minimum, maximum);

    private static string Slug(string value) => string.Join(
        "_",
        value.ToLowerInvariant()
            .Split([' ', '/', '-'], StringSplitOptions.RemoveEmptyEntries));
}
