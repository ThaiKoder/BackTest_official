namespace MarketData.Core.PriceAction;

public sealed record PriceMovement(
    PriceSegment Segment,
    IReadOnlyList<PricePoint> Path)
{
    public static PriceMovement FromCloses(IReadOnlyList<PriceActionCandle> candles)
    {
        ArgumentNullException.ThrowIfNull(candles);
        if (candles.Count < 2)
        {
            throw new ArgumentException("A movement requires at least two candles.", nameof(candles));
        }

        PricePoint[] path = candles
            .Select(candle => new PricePoint(candle.TimestampNanoseconds, candle.Close))
            .ToArray();
        return new PriceMovement(new PriceSegment(path[0], path[^1]), path);
    }
}

public sealed record MovementSimilarityOptions(
    decimal MagnitudeWeight = 0.5m,
    decimal DurationWeight = 0.5m,
    bool RequireSameDirection = true);

public sealed record MovementMetrics(
    decimal Displacement,
    decimal Magnitude,
    PriceDirection Direction,
    long DurationNanoseconds,
    int BarCount,
    decimal? Speed,
    decimal? Acceleration,
    decimal PathLength,
    decimal? Efficiency,
    decimal? Retracement,
    decimal? Extension,
    decimal? Overlap,
    decimal? Similarity,
    int Count);

public static class MovementAnalysis
{
    private const decimal NanosecondsPerSecond = 1_000_000_000m;

    public static decimal Displacement(PriceSegment movement) =>
        movement.End.Price - movement.Start.Price;

    public static decimal Magnitude(PriceSegment movement) => Math.Abs(Displacement(movement));

    public static PriceDirection Direction(PriceSegment movement) =>
        (PriceDirection)Math.Sign(Displacement(movement));

    public static long DurationNanoseconds(PriceSegment movement)
    {
        long duration = movement.End.TimestampNanoseconds - movement.Start.TimestampNanoseconds;
        return duration >= 0
            ? duration
            : throw new ArgumentException("Movement end cannot precede its start.", nameof(movement));
    }

    public static int BarCount(PriceMovement movement) => Math.Max(0, movement.Path.Count - 1);

    public static decimal? Speed(
        PriceSegment movement,
        MeasurementUnit timeUnit,
        int? barCount = null)
    {
        decimal durationNanoseconds = DurationNanoseconds(movement);
        return timeUnit switch
        {
            MeasurementUnit.Seconds when durationNanoseconds != 0 =>
                Displacement(movement) * NanosecondsPerSecond / durationNanoseconds,
            MeasurementUnit.Minutes when durationNanoseconds != 0 =>
                Displacement(movement) * 60 * NanosecondsPerSecond / durationNanoseconds,
            MeasurementUnit.Seconds or MeasurementUnit.Minutes => null,
            MeasurementUnit.Bars when barCount > 0 => Displacement(movement) / barCount.Value,
            MeasurementUnit.Bars when barCount == 0 => null,
            MeasurementUnit.Bars => throw new ArgumentException(
                "Bar speed requires an explicit bar count.", nameof(barCount)),
            _ => throw new ArgumentException($"{timeUnit} is not a movement time unit.", nameof(timeUnit))
        };
    }

    public static decimal? Acceleration(
        PriceSegment previous,
        PriceSegment current,
        MeasurementUnit timeUnit,
        int? previousBarCount = null,
        int? currentBarCount = null)
    {
        decimal? previousSpeed = Speed(previous, timeUnit, previousBarCount);
        decimal? currentSpeed = Speed(current, timeUnit, currentBarCount);
        decimal duration = DurationIn(current, timeUnit, currentBarCount);
        return !previousSpeed.HasValue || !currentSpeed.HasValue || duration == 0
            ? null
            : (currentSpeed.Value - previousSpeed.Value) / duration;
    }

    public static decimal PathLength(PriceMovement movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        if (movement.Path.Count < 2 ||
            movement.Path[0] != movement.Segment.Start ||
            movement.Path[^1] != movement.Segment.End)
        {
            throw new ArgumentException(
                "A movement path must contain at least its exact start and end points.",
                nameof(movement));
        }

        decimal length = 0;
        for (int index = 1; index < movement.Path.Count; index++)
        {
            if (movement.Path[index].TimestampNanoseconds <
                movement.Path[index - 1].TimestampNanoseconds)
            {
                throw new ArgumentException("Movement path timestamps must be ordered.", nameof(movement));
            }

            length += Math.Abs(movement.Path[index].Price - movement.Path[index - 1].Price);
        }

        return length;
    }

    public static decimal? Efficiency(PriceMovement movement)
    {
        decimal pathLength = PathLength(movement);
        return pathLength == 0 ? null : Magnitude(movement.Segment) / pathLength;
    }

    public static decimal? Retracement(
        PriceSegment correction,
        PriceSegment reference,
        bool requireOppositeDirection = true)
    {
        if (requireOppositeDirection &&
            Direction(correction) != PriceDirection.Neutral &&
            Direction(reference) != PriceDirection.Neutral &&
            Direction(correction) == Direction(reference))
        {
            return null;
        }

        return MathematicalOperators.Ratio(Magnitude(correction), Magnitude(reference));
    }

    public static decimal? Extension(PriceSegment movement, PriceSegment reference) =>
        MathematicalOperators.Ratio(Magnitude(movement), Magnitude(reference));

    public static decimal Overlap(PriceSegment first, PriceSegment second) =>
        IntervalRelations.Overlap(ToInterval(first), ToInterval(second));

    public static decimal Similarity(
        PriceSegment first,
        PriceSegment second,
        MovementSimilarityOptions? options = null)
    {
        options ??= new MovementSimilarityOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MagnitudeWeight);
        ArgumentOutOfRangeException.ThrowIfNegative(options.DurationWeight);
        decimal totalWeight = options.MagnitudeWeight + options.DurationWeight;
        if (totalWeight == 0)
        {
            throw new ArgumentException("At least one similarity weight must be positive.", nameof(options));
        }

        if (options.RequireSameDirection && Direction(first) != Direction(second))
        {
            return 0;
        }

        decimal magnitudeSimilarity = RelativeSimilarity(Magnitude(first), Magnitude(second));
        decimal durationSimilarity = RelativeSimilarity(
            DurationNanoseconds(first), DurationNanoseconds(second));
        return ((magnitudeSimilarity * options.MagnitudeWeight) +
            (durationSimilarity * options.DurationWeight)) / totalWeight;
    }

    public static int Count(IEnumerable<PriceSegment> movements)
    {
        ArgumentNullException.ThrowIfNull(movements);
        return movements.Count();
    }

    public static MovementMetrics Describe(
        PriceMovement movement,
        MeasurementUnit speedUnit = MeasurementUnit.Seconds,
        PriceMovement? previous = null,
        PriceSegment? reference = null,
        IReadOnlyCollection<PriceSegment>? collection = null,
        MovementSimilarityOptions? similarityOptions = null)
    {
        ArgumentNullException.ThrowIfNull(movement);
        int bars = BarCount(movement);
        decimal pathLength = PathLength(movement);
        return new MovementMetrics(
            Displacement(movement.Segment),
            Magnitude(movement.Segment),
            Direction(movement.Segment),
            DurationNanoseconds(movement.Segment),
            bars,
            Speed(movement.Segment, speedUnit, bars),
            previous is null
                ? null
                : Acceleration(previous.Segment, movement.Segment, speedUnit,
                    BarCount(previous), bars),
            pathLength,
            pathLength == 0 ? null : Magnitude(movement.Segment) / pathLength,
            reference.HasValue ? Retracement(movement.Segment, reference.Value) : null,
            reference.HasValue ? Extension(movement.Segment, reference.Value) : null,
            reference.HasValue ? Overlap(movement.Segment, reference.Value) : null,
            reference.HasValue
                ? Similarity(movement.Segment, reference.Value, similarityOptions)
                : null,
            collection?.Count ?? 1);
    }

    private static decimal DurationIn(
        PriceSegment movement,
        MeasurementUnit timeUnit,
        int? barCount) => timeUnit switch
    {
        MeasurementUnit.Seconds => DurationNanoseconds(movement) / NanosecondsPerSecond,
        MeasurementUnit.Minutes => DurationNanoseconds(movement) / (60 * NanosecondsPerSecond),
        MeasurementUnit.Bars when barCount >= 0 => barCount.Value,
        MeasurementUnit.Bars => throw new ArgumentException(
            "Bar speed requires an explicit bar count.", nameof(barCount)),
        _ => throw new ArgumentException($"{timeUnit} is not a movement time unit.", nameof(timeUnit))
    };

    private static PriceInterval ToInterval(PriceSegment movement) => new(
        Math.Min(movement.Start.Price, movement.End.Price),
        Math.Max(movement.Start.Price, movement.End.Price));

    private static decimal RelativeSimilarity(decimal first, decimal second)
    {
        decimal scale = Math.Max(Math.Abs(first), Math.Abs(second));
        return scale == 0 ? 1 : 1 - (Math.Abs(first - second) / scale);
    }
}
