namespace MarketData.Core.PriceAction;

public enum PivotRelation : byte
{
    HigherHigh,
    HigherLow,
    LowerHigh,
    LowerLow,
    EqualHigh,
    EqualLow,
    Incompatible
}

public enum PivotStrengthMethod : byte
{
    Prominence,
    ProminencePerBar
}

public sealed record PivotCharacteristics(
    decimal Price,
    PriceDirection Type,
    long TimestampNanoseconds,
    long? ConfirmationTimestampNanoseconds,
    long AgeNanoseconds,
    decimal Prominence,
    decimal Strength,
    decimal? Distance,
    long? DurationNanoseconds,
    int Count,
    decimal? Similarity);

public static class PivotAnalysis
{
    public static PivotCharacteristics Describe(
        PricePivot pivot,
        long currentTimestampNanoseconds,
        decimal prominence,
        int durationBars,
        int count,
        PricePivot? previous = null,
        PivotStrengthMethod strengthMethod = PivotStrengthMethod.Prominence)
    {
        ArgumentNullException.ThrowIfNull(pivot);
        ArgumentOutOfRangeException.ThrowIfNegative(prominence);
        ArgumentOutOfRangeException.ThrowIfNegative(durationBars);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (currentTimestampNanoseconds < pivot.Point.TimestampNanoseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(currentTimestampNanoseconds));
        }

        decimal strength = strengthMethod switch
        {
            PivotStrengthMethod.Prominence => prominence,
            PivotStrengthMethod.ProminencePerBar when durationBars > 0 => prominence / durationBars,
            PivotStrengthMethod.ProminencePerBar => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(strengthMethod))
        };
        decimal? distance = previous is null
            ? null
            : Math.Abs(pivot.Point.Price - previous.Point.Price);
        long? duration = previous is null
            ? null
            : pivot.Point.TimestampNanoseconds - previous.Point.TimestampNanoseconds;
        decimal? similarity = previous is null ||
            Math.Max(Math.Abs(pivot.Point.Price), Math.Abs(previous.Point.Price)) == 0
            ? null
            : Math.Clamp(
                1 - (distance!.Value /
                    Math.Max(Math.Abs(pivot.Point.Price), Math.Abs(previous.Point.Price))),
                0,
                1);

        return new PivotCharacteristics(
            pivot.Point.Price,
            pivot.Direction,
            pivot.Point.TimestampNanoseconds,
            pivot.ConfirmationTimestampNanoseconds,
            currentTimestampNanoseconds - pivot.Point.TimestampNanoseconds,
            prominence,
            strength,
            distance,
            duration,
            count,
            similarity);
    }

    public static PivotRelation Compare(
        PricePivot previous,
        PricePivot current,
        decimal tolerance)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        if (previous.Direction != current.Direction ||
            current.Direction == PriceDirection.Neutral)
        {
            return PivotRelation.Incompatible;
        }

        decimal difference = current.Point.Price - previous.Point.Price;
        if (Math.Abs(difference) <= tolerance)
        {
            return current.Direction == PriceDirection.Up
                ? PivotRelation.EqualHigh
                : PivotRelation.EqualLow;
        }

        if (current.Direction == PriceDirection.Up)
        {
            return difference > 0 ? PivotRelation.HigherHigh : PivotRelation.LowerHigh;
        }

        return difference > 0 ? PivotRelation.HigherLow : PivotRelation.LowerLow;
    }

    public static IReadOnlyList<PricePivot> SelectLast(
        IEnumerable<PricePivot> pivots,
        int count,
        PriceDirection? direction = null,
        ConfirmationState? state = null)
    {
        ArgumentNullException.ThrowIfNull(pivots);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return pivots
            .Where(pivot => !direction.HasValue || pivot.Direction == direction)
            .Where(pivot => !state.HasValue || pivot.State == state)
            .OrderByDescending(pivot => pivot.Point.TimestampNanoseconds)
            .Take(count)
            .OrderBy(pivot => pivot.Point.TimestampNanoseconds)
            .ToArray();
    }

    public static bool IsAlternating(IEnumerable<PricePivot> pivots)
    {
        ArgumentNullException.ThrowIfNull(pivots);
        PricePivot[] ordered = pivots.OrderBy(pivot => pivot.Point.TimestampNanoseconds).ToArray();
        for (int index = 1; index < ordered.Length; index++)
        {
            if (ordered[index].Direction == PriceDirection.Neutral ||
                ordered[index].Direction == ordered[index - 1].Direction)
            {
                return false;
            }
        }

        return ordered.All(pivot => pivot.Direction != PriceDirection.Neutral);
    }

    public static IReadOnlyList<PricePivot> SelectByImportance(
        IEnumerable<PricePivot> pivots,
        Func<PricePivot, decimal> importance,
        int count)
    {
        ArgumentNullException.ThrowIfNull(pivots);
        ArgumentNullException.ThrowIfNull(importance);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return pivots
            .OrderByDescending(importance)
            .ThenByDescending(pivot => pivot.Point.TimestampNanoseconds)
            .Take(count)
            .ToArray();
    }

    public static bool AreSimilar(
        IEnumerable<PricePivot> pivots,
        decimal tolerance,
        PriceDirection direction)
    {
        ArgumentNullException.ThrowIfNull(pivots);
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        decimal[] prices = pivots
            .Where(pivot => pivot.Direction == direction)
            .Select(pivot => pivot.Point.Price)
            .ToArray();
        return prices.Length >= 2 && prices.Max() - prices.Min() <= tolerance;
    }
}
