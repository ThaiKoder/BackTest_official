namespace MarketData.Core.PriceAction;

public static class MovementOutputKeys
{
    public const string Displacement = "movement.displacement";
    public const string Magnitude = "movement.magnitude";
    public const string Direction = "movement.direction";
    public const string Duration = "movement.duration";
    public const string BarCount = "movement.bar_count";
    public const string Speed = "movement.speed";
    public const string Acceleration = "movement.acceleration";
    public const string PathLength = "movement.path_length";
    public const string Efficiency = "movement.efficiency";
    public const string Retracement = "movement.retracement";
    public const string Extension = "movement.extension";
    public const string Overlap = "movement.overlap";
    public const string Similarity = "movement.similarity";
    public const string Count = "movement.count";

    public static IReadOnlyList<string> All { get; } =
    [
        Displacement, Magnitude, Direction, Duration, BarCount, Speed,
        Acceleration, PathLength, Efficiency, Retracement, Extension,
        Overlap, Similarity, Count
    ];
}

public sealed class MovementMetricsIndicator : IPriceActionIndicator
{
    private MeasurementUnit _speedUnit;

    public IndicatorDescriptor Descriptor { get; } = new(
        "movement.metrics",
        "Movement metrics",
        "Metrics for a segment and an optional close-based path and references.",
        IndicatorCategory.Movement,
        new Version(1, 0),
        [
            new("movement", IndicatorValueType.Segment),
            new("path", IndicatorValueType.Series, false),
            new("previous", IndicatorValueType.Segment, false),
            new("reference", IndicatorValueType.Segment, false)
        ],
        MovementOutputKeys.All
            .Select(key => new IndicatorPortDefinition(key, IndicatorValueType.Number))
            .ToArray(),
        [new("speedUnit", IndicatorParameterKind.Unit, typeof(MeasurementUnit), MeasurementUnit.Seconds)],
        0);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _speedUnit = context.Parameters.TryGetValue("speedUnit", out object? value) &&
            value is MeasurementUnit unit
            ? unit
            : MeasurementUnit.Seconds;
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceSegment segment = update.Inputs["movement"]
            .Require<PriceSegment>(IndicatorValueType.Segment);
        PriceMovement movement = CreateMovement(segment, update.Inputs.GetValueOrDefault("path"));
        PriceMovement? previous = update.Inputs.TryGetValue("previous", out IndicatorValue previousValue) &&
            previousValue.IsValid
            ? new PriceMovement(
                previousValue.Require<PriceSegment>(IndicatorValueType.Segment),
                [previousValue.Require<PriceSegment>(IndicatorValueType.Segment).Start,
                 previousValue.Require<PriceSegment>(IndicatorValueType.Segment).End])
            : null;
        PriceSegment? reference = update.Inputs.TryGetValue("reference", out IndicatorValue referenceValue) &&
            referenceValue.IsValid
            ? referenceValue.Require<PriceSegment>(IndicatorValueType.Segment)
            : null;
        MovementMetrics metrics = MovementAnalysis.Describe(
            movement, _speedUnit, previous, reference);

        var outputs = new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [MovementOutputKeys.Displacement] = Number(metrics.Displacement),
            [MovementOutputKeys.Magnitude] = Number(metrics.Magnitude),
            [MovementOutputKeys.Direction] = Number((decimal)metrics.Direction),
            [MovementOutputKeys.Duration] = Number(metrics.DurationNanoseconds),
            [MovementOutputKeys.BarCount] = Number(metrics.BarCount),
            [MovementOutputKeys.Speed] = Nullable(metrics.Speed, "Movement speed is undefined for zero duration."),
            [MovementOutputKeys.Acceleration] = Nullable(metrics.Acceleration, "Acceleration requires a valid previous movement."),
            [MovementOutputKeys.PathLength] = Number(metrics.PathLength),
            [MovementOutputKeys.Efficiency] = Nullable(metrics.Efficiency, "Efficiency is undefined for a zero-length path."),
            [MovementOutputKeys.Retracement] = Nullable(metrics.Retracement, "Retracement requires an opposite non-zero reference."),
            [MovementOutputKeys.Extension] = Nullable(metrics.Extension, "Extension requires a non-zero reference."),
            [MovementOutputKeys.Overlap] = Nullable(metrics.Overlap, "Overlap requires a reference movement."),
            [MovementOutputKeys.Similarity] = Nullable(metrics.Similarity, "Similarity requires a reference movement."),
            [MovementOutputKeys.Count] = Number(metrics.Count)
        };
        return new IndicatorResult(update.TimestampNanoseconds, outputs);
    }

    public void Reset()
    {
    }

    private static PriceMovement CreateMovement(PriceSegment segment, IndicatorValue pathValue)
    {
        if (!pathValue.IsValid || pathValue.Value is null)
        {
            return new PriceMovement(segment, [segment.Start, segment.End]);
        }

        TimeSeries series = pathValue.Require<TimeSeries>(IndicatorValueType.Series);
        if (series.ValueType != IndicatorValueType.Number)
        {
            throw new ArgumentException("A movement path must be a numeric series.", nameof(pathValue));
        }

        if (series.TimestampsNanoseconds.Count != series.Values.Count)
        {
            throw new ArgumentException("Path timestamps and values must have equal lengths.", nameof(pathValue));
        }

        PricePoint[] points = series.TimestampsNanoseconds
            .Zip(series.Values, (timestamp, value) => new PricePoint(
                timestamp,
                value is decimal price
                    ? price
                    : throw new ArgumentException("Movement path values must be decimal prices.")))
            .ToArray();
        return new PriceMovement(segment, points);
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Nullable(decimal? value, string error) => value.HasValue
        ? Number(value.Value)
        : IndicatorValue.Invalid(IndicatorValueType.Number, error);
}
