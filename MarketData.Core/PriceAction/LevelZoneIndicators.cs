namespace MarketData.Core.PriceAction;

public static class LevelZoneOutputKeys
{
    public const string Level = "level.value";
    public const string Zone = "zone.value";
    public const string LevelPrice = "level.price";
    public const string LevelAge = "level.age";
    public const string LevelDistance = "level.distance";
    public const string LevelSignedDistance = "level.signed_distance";
    public const string LevelTouchCount = "level.touch_count";
    public const string LevelCrossCount = "level.cross_count";
    public const string LevelRejectionCount = "level.rejection_count";
    public const string LevelTimeSinceTouch = "level.time_since_touch";
    public const string LevelReactionMagnitude = "level.reaction_magnitude";
    public const string ZoneUpper = "zone.upper";
    public const string ZoneLower = "zone.lower";
    public const string ZoneWidth = "zone.width";
    public const string ZoneMidpoint = "zone.midpoint";
    public const string ZonePosition = "zone.position";
    public const string ZoneDistance = "zone.distance";
    public const string ZoneTouchCount = "zone.touch_count";
}

public sealed class LevelGeneratorIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "level.from_point",
        "Level from point",
        "Creates a deterministic horizontal level from any point output.",
        IndicatorCategory.Level,
        new Version(1, 0),
        [new("point", IndicatorValueType.Point)],
        [new(LevelZoneOutputKeys.Level, IndicatorValueType.Level)],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) => history.Select(Update).ToArray();

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PricePoint point = update.Inputs["point"].Require<PricePoint>(IndicatorValueType.Point);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [LevelZoneOutputKeys.Level] = new(
                    IndicatorValueType.Level, PriceLevelFactory.FromPoint(point))
            });
    }

    public void Reset()
    {
    }
}

public sealed class ZoneGeneratorIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "zone.from_points",
        "Zone from points",
        "Creates a deterministic price zone from two point outputs.",
        IndicatorCategory.Level,
        new Version(1, 0),
        [
            new("first", IndicatorValueType.Point),
            new("second", IndicatorValueType.Point)
        ],
        [new(LevelZoneOutputKeys.Zone, IndicatorValueType.Zone)],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) => history.Select(Update).ToArray();

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PricePoint first = update.Inputs["first"].Require<PricePoint>(IndicatorValueType.Point);
        PricePoint second = update.Inputs["second"].Require<PricePoint>(IndicatorValueType.Point);
        PriceZone zone = PriceZoneFactory.Between(
            first.Price,
            second.Price,
            Math.Max(first.TimestampNanoseconds, second.TimestampNanoseconds));
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [LevelZoneOutputKeys.Zone] = new(IndicatorValueType.Zone, zone)
            });
    }

    public void Reset()
    {
    }
}

public sealed class LevelMetricsIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "level.metrics",
        "Level metrics",
        "Spatial level metrics with optional generic interaction history.",
        IndicatorCategory.Level,
        new Version(1, 0),
        [
            new("level", IndicatorValueType.Level),
            new("price", IndicatorValueType.Number),
            new("interactions", IndicatorValueType.Sequence, false)
        ],
        [
            Number(LevelZoneOutputKeys.LevelPrice),
            Number(LevelZoneOutputKeys.LevelAge),
            Number(LevelZoneOutputKeys.LevelDistance),
            Number(LevelZoneOutputKeys.LevelSignedDistance),
            Number(LevelZoneOutputKeys.LevelTouchCount),
            Number(LevelZoneOutputKeys.LevelCrossCount),
            Number(LevelZoneOutputKeys.LevelRejectionCount),
            Number(LevelZoneOutputKeys.LevelTimeSinceTouch),
            Number(LevelZoneOutputKeys.LevelReactionMagnitude)
        ],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) => history.Select(Update).ToArray();

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceLevel level = update.Inputs["level"].Require<PriceLevel>(IndicatorValueType.Level);
        decimal price = update.Inputs["price"].Require<decimal>(IndicatorValueType.Number);
        LevelInteractionSummary? summary = update.Inputs.TryGetValue("interactions", out IndicatorValue value)
            ? InteractionSummaries.ForLevel(
                value.Require<EventSequence>(IndicatorValueType.Sequence).Events)
            : null;
        LevelMetrics metrics = LevelZoneAnalysis.Describe(
            level, price, update.TimestampNanoseconds, summary);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [LevelZoneOutputKeys.LevelPrice] = Value(metrics.Price),
                [LevelZoneOutputKeys.LevelAge] = Value(metrics.AgeNanoseconds),
                [LevelZoneOutputKeys.LevelDistance] = Value(metrics.Distance),
                [LevelZoneOutputKeys.LevelSignedDistance] = Value(metrics.SignedDistance),
                [LevelZoneOutputKeys.LevelTouchCount] = Optional(metrics.TouchCount),
                [LevelZoneOutputKeys.LevelCrossCount] = Optional(metrics.CrossCount),
                [LevelZoneOutputKeys.LevelRejectionCount] = Optional(metrics.RejectionCount),
                [LevelZoneOutputKeys.LevelTimeSinceTouch] = Optional(metrics.TimeSinceTouchNanoseconds),
                [LevelZoneOutputKeys.LevelReactionMagnitude] = Optional(metrics.ReactionMagnitude)
            });
    }

    public void Reset()
    {
    }

    private static IndicatorPortDefinition Number(string key) =>
        new(key, IndicatorValueType.Number);

    private static IndicatorValue Value(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Optional(decimal? value) => value.HasValue
        ? Value(value.Value)
        : Missing("No interaction history was supplied.");

    private static IndicatorValue Missing(string error) =>
        IndicatorValue.Invalid(IndicatorValueType.Number, error);
}

public sealed class ZoneMetricsIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "zone.metrics",
        "Zone metrics",
        "Spatial zone metrics with optional generic interaction history.",
        IndicatorCategory.Level,
        new Version(1, 0),
        [
            new("zone", IndicatorValueType.Zone),
            new("price", IndicatorValueType.Number),
            new("interactions", IndicatorValueType.Sequence, false)
        ],
        [
            Number(LevelZoneOutputKeys.ZoneUpper),
            Number(LevelZoneOutputKeys.ZoneLower),
            Number(LevelZoneOutputKeys.ZoneWidth),
            Number(LevelZoneOutputKeys.ZoneMidpoint),
            Number(LevelZoneOutputKeys.ZonePosition),
            Number(LevelZoneOutputKeys.ZoneDistance),
            Number(LevelZoneOutputKeys.ZoneTouchCount)
        ],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) => history.Select(Update).ToArray();

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceZone zone = update.Inputs["zone"].Require<PriceZone>(IndicatorValueType.Zone);
        decimal price = update.Inputs["price"].Require<decimal>(IndicatorValueType.Number);
        int? touchCount = update.Inputs.TryGetValue("interactions", out IndicatorValue value)
            ? InteractionSummaries.ForLevel(
                value.Require<EventSequence>(IndicatorValueType.Sequence).Events).TouchCount
            : null;
        ZoneMetrics metrics = LevelZoneAnalysis.Describe(zone, price, touchCount);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [LevelZoneOutputKeys.ZoneUpper] = Value(metrics.Upper),
                [LevelZoneOutputKeys.ZoneLower] = Value(metrics.Lower),
                [LevelZoneOutputKeys.ZoneWidth] = Value(metrics.Width),
                [LevelZoneOutputKeys.ZoneMidpoint] = Value(metrics.Midpoint),
                [LevelZoneOutputKeys.ZonePosition] = metrics.Position.HasValue
                    ? Value(metrics.Position.Value)
                    : Missing("Position is undefined for a zero-width zone."),
                [LevelZoneOutputKeys.ZoneDistance] = Value(metrics.Distance),
                [LevelZoneOutputKeys.ZoneTouchCount] = metrics.TouchCount.HasValue
                    ? Value(metrics.TouchCount.Value)
                    : Missing("No interaction history was supplied.")
            });
    }

    public void Reset()
    {
    }

    private static IndicatorPortDefinition Number(string key) =>
        new(key, IndicatorValueType.Number);

    private static IndicatorValue Value(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Missing(string error) =>
        IndicatorValue.Invalid(IndicatorValueType.Number, error);
}
