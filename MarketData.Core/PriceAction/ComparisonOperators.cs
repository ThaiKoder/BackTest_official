namespace MarketData.Core.PriceAction;

public static class ComparisonOperators
{
    public static bool GreaterThan(decimal left, decimal right) => left > right;
    public static bool LessThan(decimal left, decimal right) => left < right;
    public static bool GreaterOrEqual(decimal left, decimal right) => left >= right;
    public static bool LessOrEqual(decimal left, decimal right) => left <= right;
    public static bool Equal(decimal left, decimal right) => left == right;
    public static bool NotEqual(decimal left, decimal right) => left != right;

    public static bool ApproximatelyEqual(decimal left, decimal right, decimal tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        return Math.Abs(left - right) <= tolerance;
    }

    public static bool Between(decimal value, decimal minimum, decimal maximum, bool inclusive = true)
    {
        if (minimum > maximum)
        {
            throw new ArgumentException("Minimum cannot exceed maximum.", nameof(minimum));
        }

        return inclusive
            ? value >= minimum && value <= maximum
            : value > minimum && value < maximum;
    }

    public static bool Outside(decimal value, decimal minimum, decimal maximum, bool inclusive = false) =>
        !Between(value, minimum, maximum, !inclusive);

    public static bool Increasing(IEnumerable<decimal> values, bool strict = true) =>
        Adjacent(values, strict ? (left, right) => right > left : (left, right) => right >= left);

    public static bool Decreasing(IEnumerable<decimal> values, bool strict = true) =>
        Adjacent(values, strict ? (left, right) => right < left : (left, right) => right <= left);

    public static bool Stable(IEnumerable<decimal> values, decimal tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        decimal[] materialized = RequireTwo(values);
        return materialized.Max() - materialized.Min() <= tolerance;
    }

    private static bool Adjacent(
        IEnumerable<decimal> values,
        Func<decimal, decimal, bool> predicate)
    {
        decimal[] materialized = RequireTwo(values);
        for (int index = 1; index < materialized.Length; index++)
        {
            if (!predicate(materialized[index - 1], materialized[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static decimal[] RequireTwo(IEnumerable<decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        decimal[] materialized = values.ToArray();
        return materialized.Length < 2
            ? throw new ArgumentException("At least two values are required.", nameof(values))
            : materialized;
    }
}
