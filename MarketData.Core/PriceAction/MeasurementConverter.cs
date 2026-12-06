namespace MarketData.Core.PriceAction;

public sealed class MeasurementConverter
{
    public MeasurementConverter(decimal tickSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tickSize);
        TickSize = tickSize;
    }

    public decimal TickSize { get; }

    public decimal ConvertPrice(
        decimal value,
        MeasurementUnit from,
        MeasurementUnit to,
        decimal referencePrice = 0,
        decimal standardDeviation = 0,
        decimal meanRange = 0)
    {
        decimal points = ToPoints(value, from, referencePrice, standardDeviation, meanRange);
        return FromPoints(points, to, referencePrice, standardDeviation, meanRange);
    }

    public static decimal ConvertDuration(decimal value, MeasurementUnit from, MeasurementUnit to)
    {
        decimal seconds = from switch
        {
            MeasurementUnit.Seconds => value,
            MeasurementUnit.Minutes => value * 60,
            _ => throw new ArgumentException($"{from} is not a duration unit.", nameof(from))
        };

        return to switch
        {
            MeasurementUnit.Seconds => seconds,
            MeasurementUnit.Minutes => seconds / 60,
            _ => throw new ArgumentException($"{to} is not a duration unit.", nameof(to))
        };
    }

    private decimal ToPoints(
        decimal value,
        MeasurementUnit unit,
        decimal referencePrice,
        decimal standardDeviation,
        decimal meanRange) => unit switch
        {
            MeasurementUnit.Points => value,
            MeasurementUnit.Ticks => value * TickSize,
            MeasurementUnit.Percentage when referencePrice != 0 => value * referencePrice / 100,
            MeasurementUnit.StandardDeviation when standardDeviation > 0 => value * standardDeviation,
            MeasurementUnit.MeanRangeMultiple when meanRange > 0 => value * meanRange,
            MeasurementUnit.Percentage => throw new ArgumentOutOfRangeException(nameof(referencePrice)),
            MeasurementUnit.StandardDeviation => throw new ArgumentOutOfRangeException(nameof(standardDeviation)),
            MeasurementUnit.MeanRangeMultiple => throw new ArgumentOutOfRangeException(nameof(meanRange)),
            _ => throw new ArgumentException($"{unit} is not a price unit.", nameof(unit))
        };

    private decimal FromPoints(
        decimal points,
        MeasurementUnit unit,
        decimal referencePrice,
        decimal standardDeviation,
        decimal meanRange) => unit switch
        {
            MeasurementUnit.Points => points,
            MeasurementUnit.Ticks => points / TickSize,
            MeasurementUnit.Percentage when referencePrice != 0 => points / referencePrice * 100,
            MeasurementUnit.StandardDeviation when standardDeviation > 0 => points / standardDeviation,
            MeasurementUnit.MeanRangeMultiple when meanRange > 0 => points / meanRange,
            MeasurementUnit.Percentage => throw new ArgumentOutOfRangeException(nameof(referencePrice)),
            MeasurementUnit.StandardDeviation => throw new ArgumentOutOfRangeException(nameof(standardDeviation)),
            MeasurementUnit.MeanRangeMultiple => throw new ArgumentOutOfRangeException(nameof(meanRange)),
            _ => throw new ArgumentException($"{unit} is not a price unit.", nameof(unit))
        };
}
