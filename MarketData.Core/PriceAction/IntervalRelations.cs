namespace MarketData.Core.PriceAction;

public enum IntervalNormalization : byte
{
    First,
    Second,
    Union
}

public readonly record struct PriceInterval
{
    public PriceInterval(decimal low, decimal high)
    {
        if (high < low)
        {
            throw new ArgumentException("An interval high cannot be below its low.");
        }

        Low = low;
        High = high;
    }

    public decimal Low { get; }

    public decimal High { get; }

    public decimal Width => High - Low;

    public static PriceInterval FromBody(PriceActionCandle candle) =>
        new(Math.Min(candle.Open, candle.Close), Math.Max(candle.Open, candle.Close));

    public static PriceInterval FromRange(PriceActionCandle candle) =>
        new(candle.Low, candle.High);
}

public static class IntervalRelations
{
    public static bool Includes(PriceInterval container, PriceInterval value) =>
        container.Low <= value.Low && container.High >= value.High;

    public static bool Engulfs(PriceInterval value, PriceInterval other, bool strict = false) =>
        Includes(value, other) &&
        (!strict || value.Low < other.Low || value.High > other.High);

    public static decimal Overlap(PriceInterval first, PriceInterval second) =>
        Math.Max(0, Math.Min(first.High, second.High) - Math.Max(first.Low, second.Low));

    public static PriceInterval? Intersection(PriceInterval first, PriceInterval second)
    {
        decimal low = Math.Max(first.Low, second.Low);
        decimal high = Math.Min(first.High, second.High);
        return high < low ? null : new PriceInterval(low, high);
    }

    public static decimal Distance(PriceInterval first, PriceInterval second)
    {
        if (first.High < second.Low)
        {
            return second.Low - first.High;
        }

        return second.High < first.Low ? first.Low - second.High : 0;
    }

    public static decimal? Similarity(
        PriceInterval first,
        PriceInterval second,
        IntervalNormalization normalization)
    {
        decimal divisor = normalization switch
        {
            IntervalNormalization.First => first.Width,
            IntervalNormalization.Second => second.Width,
            IntervalNormalization.Union =>
                Math.Max(first.High, second.High) - Math.Min(first.Low, second.Low),
            _ => throw new ArgumentOutOfRangeException(nameof(normalization))
        };

        return divisor == 0 ? null : Overlap(first, second) / divisor;
    }

    public static PriceDirection CrossingDirection(
        decimal previousValue,
        decimal currentValue,
        PriceInterval target)
    {
        if (previousValue < target.Low && currentValue >= target.Low)
        {
            return PriceDirection.Up;
        }

        if (previousValue > target.High && currentValue <= target.High)
        {
            return PriceDirection.Down;
        }

        return PriceDirection.Neutral;
    }

    public static decimal AmplitudeDifference(PriceInterval first, PriceInterval second) =>
        first.Width - second.Width;
}
