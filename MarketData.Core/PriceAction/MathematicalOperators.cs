namespace MarketData.Core.PriceAction;

public static class MathematicalOperators
{
    public static decimal Add(decimal left, decimal right) => left + right;
    public static decimal Subtract(decimal left, decimal right) => left - right;
    public static decimal Multiply(decimal left, decimal right) => left * right;
    public static decimal? Divide(decimal dividend, decimal divisor) => divisor == 0 ? null : dividend / divisor;
    public static decimal Absolute(decimal value) => Math.Abs(value);
    public static decimal? Ratio(decimal value, decimal reference) => Divide(value, reference);
    public static decimal? Percentage(decimal value, decimal reference) => Divide(value * 100, reference);
    public static decimal Difference(decimal left, decimal right) => left - right;
    public static decimal Minimum(IEnumerable<decimal> values) => RequireValues(values).Min();
    public static decimal Maximum(IEnumerable<decimal> values) => RequireValues(values).Max();
    public static decimal Mean(IEnumerable<decimal> values) => RequireValues(values).Average();
    public static decimal Sum(IEnumerable<decimal> values) => values?.Sum() ?? throw new ArgumentNullException(nameof(values));

    public static decimal Median(IEnumerable<decimal> values)
    {
        decimal[] ordered = RequireValues(values).Order().ToArray();
        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 0
            ? (ordered[middle - 1] + ordered[middle]) / 2
            : ordered[middle];
    }

    public static decimal Variance(IEnumerable<decimal> values, bool sample = false)
    {
        decimal[] materialized = RequireValues(values);
        if (sample && materialized.Length < 2)
        {
            throw new ArgumentException("Sample variance requires at least two values.", nameof(values));
        }

        decimal mean = materialized.Average();
        decimal sum = materialized.Sum(value => (value - mean) * (value - mean));
        return sum / (sample ? materialized.Length - 1 : materialized.Length);
    }

    public static decimal StandardDeviation(IEnumerable<decimal> values, bool sample = false) =>
        (decimal)Math.Sqrt((double)Variance(values, sample));

    public static decimal Percentile(IEnumerable<decimal> values, decimal percentile)
    {
        if (percentile is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(percentile));
        }

        decimal[] ordered = RequireValues(values).Order().ToArray();
        decimal rank = percentile / 100 * (ordered.Length - 1);
        int lower = decimal.ToInt32(decimal.Floor(rank));
        int upper = decimal.ToInt32(decimal.Ceiling(rank));
        if (lower == upper)
        {
            return ordered[lower];
        }

        decimal weight = rank - lower;
        return ordered[lower] + ((ordered[upper] - ordered[lower]) * weight);
    }

    public static decimal? ZScore(decimal value, IEnumerable<decimal> reference)
    {
        decimal[] materialized = RequireValues(reference);
        decimal deviation = StandardDeviation(materialized);
        return deviation == 0 ? null : (value - materialized.Average()) / deviation;
    }

    public static IReadOnlyList<decimal> Normalize(IEnumerable<decimal> values)
    {
        decimal[] materialized = RequireValues(values);
        decimal minimum = materialized.Min();
        decimal range = materialized.Max() - minimum;
        return range == 0
            ? Enumerable.Repeat(0m, materialized.Length).ToArray()
            : materialized.Select(value => (value - minimum) / range).ToArray();
    }

    public static decimal Round(decimal value, int decimals = 0) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    public static decimal Clamp(decimal value, decimal minimum, decimal maximum)
    {
        if (minimum > maximum)
        {
            throw new ArgumentException("Minimum cannot exceed maximum.", nameof(minimum));
        }

        return Math.Clamp(value, minimum, maximum);
    }

    private static decimal[] RequireValues(IEnumerable<decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        decimal[] materialized = values.ToArray();
        return materialized.Length == 0
            ? throw new ArgumentException("At least one value is required.", nameof(values))
            : materialized;
    }
}
