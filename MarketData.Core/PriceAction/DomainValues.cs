namespace MarketData.Core.PriceAction;

public enum IndicatorValueType : byte
{
    Number,
    Boolean,
    Candle,
    Series,
    Point,
    Pivot,
    Segment,
    Level,
    Zone,
    Line,
    Curve,
    InteractionTarget,
    Gap,
    Event,
    Sequence,
    SequenceState,
    CompositeContext,
    Pattern
}

public enum PriceDirection : sbyte
{
    Down = -1,
    Neutral = 0,
    Up = 1
}

public enum ConfirmationState : byte
{
    Provisional,
    Confirmed,
    Invalidated
}

public readonly record struct PriceActionCandle(
    long TimestampNanoseconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    bool IsClosed = true)
{
    public bool IsValid =>
        High >= Low &&
        High >= Open &&
        High >= Close &&
        Low <= Open &&
        Low <= Close;
}

public readonly record struct PricePoint(long TimestampNanoseconds, decimal Price);

public sealed record TimeSeries(
    IndicatorValueType ValueType,
    IReadOnlyList<long> TimestampsNanoseconds,
    IReadOnlyList<object?> Values);

public sealed record PricePivot(
    Guid Id,
    PricePoint Point,
    PriceDirection Direction,
    ConfirmationState State,
    long? ConfirmationTimestampNanoseconds = null);

public readonly record struct PriceSegment(PricePoint Start, PricePoint End);

public sealed record PriceLevel(Guid Id, decimal Price, long CreatedAtNanoseconds);

public sealed record PriceZone(
    Guid Id,
    decimal Lower,
    decimal Upper,
    long CreatedAtNanoseconds,
    long? EndTimestampNanoseconds = null)
{
    public bool IsValid => Upper >= Lower &&
        (!EndTimestampNanoseconds.HasValue ||
         EndTimestampNanoseconds.Value >= CreatedAtNanoseconds);
}

public readonly record struct PriceLine(
    decimal Slope,
    decimal Intercept,
    decimal OriginX = 0,
    decimal XScale = 1)
{
    public decimal Evaluate(decimal x)
    {
        if (XScale == 0)
        {
            throw new InvalidOperationException("A line X scale cannot be zero.");
        }

        return (Slope * ((x - OriginX) / XScale)) + Intercept;
    }
}

public sealed record PriceCurve(
    IReadOnlyList<decimal> Coefficients,
    decimal DomainStart,
    decimal DomainEnd);

public sealed record PriceActionEvent(
    Guid Id,
    string Kind,
    long FormationTimestampNanoseconds,
    long DetectionTimestampNanoseconds,
    ConfirmationState State,
    long? ConfirmationTimestampNanoseconds = null,
    IReadOnlyDictionary<string, object?>? Data = null,
    long? InvalidationTimestampNanoseconds = null);

public sealed record EventSequence(
    Guid Id,
    IReadOnlyList<PriceActionEvent> Events,
    ConfirmationState State);

public sealed record PricePattern(
    Guid Id,
    string DefinitionId,
    EventSequence Sequence,
    ConfirmationState State);

public readonly record struct IndicatorValue(
    IndicatorValueType Type,
    object? Value,
    bool IsValid = true,
    string? Error = null)
{
    public static IndicatorValue Invalid(IndicatorValueType type, string error) =>
        new(type, null, false, error);

    public T Require<T>(IndicatorValueType expectedType)
    {
        if (!IsValid)
        {
            throw new InvalidOperationException(Error ?? "The indicator value is invalid.");
        }

        if (Type != expectedType || Value is not T typedValue)
        {
            throw new InvalidOperationException(
                $"Expected {expectedType} containing {typeof(T).Name}, received {Type}.");
        }

        return typedValue;
    }
}
