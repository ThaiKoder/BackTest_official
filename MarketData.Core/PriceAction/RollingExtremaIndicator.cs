namespace MarketData.Core.PriceAction;

public enum CandlePriceSource : byte
{
    Open,
    High,
    Low,
    Close
}

public static class ExtremaOutputKeys
{
    public const string Highest = "extrema.highest";
    public const string Lowest = "extrema.lowest";
    public const string HighestIndex = "extrema.highest_index";
    public const string LowestIndex = "extrema.lowest_index";
}

public sealed class RollingExtremaIndicator : IPriceActionIndicator
{
    private readonly List<Observation> _observations = new();
    private int _lookback;
    private int _offset;
    private bool _includeCurrent;
    private CandlePriceSource _source;

    public IndicatorDescriptor Descriptor { get; } = new(
        "extrema.rolling",
        "Rolling extrema",
        "Highest and lowest values and their absolute bar indexes over a window.",
        IndicatorCategory.Extrema,
        new Version(1, 0),
        [],
        [
            new(ExtremaOutputKeys.Highest, IndicatorValueType.Number),
            new(ExtremaOutputKeys.Lowest, IndicatorValueType.Number),
            new(ExtremaOutputKeys.HighestIndex, IndicatorValueType.Number),
            new(ExtremaOutputKeys.LowestIndex, IndicatorValueType.Number)
        ],
        [
            new("source", IndicatorParameterKind.Source, typeof(CandlePriceSource), CandlePriceSource.Close),
            new("lookback", IndicatorParameterKind.Lookback, typeof(int), 20),
            new("offset", IndicatorParameterKind.Offset, typeof(int), 0),
            new("includeCurrent", IndicatorParameterKind.Custom, typeof(bool), true)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _source = Get(context.Parameters, "source", CandlePriceSource.Close);
        _lookback = Get(context.Parameters, "lookback", 20);
        _offset = Get(context.Parameters, "offset", 0);
        _includeCurrent = Get(context.Parameters, "includeCurrent", true);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_lookback);
        ArgumentOutOfRangeException.ThrowIfNegative(_offset);
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Reset();
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Rolling extrema require a candle.");
        decimal value = _source switch
        {
            CandlePriceSource.Open => candle.Open,
            CandlePriceSource.High => candle.High,
            CandlePriceSource.Low => candle.Low,
            CandlePriceSource.Close => candle.Close,
            _ => throw new InvalidOperationException($"Unsupported source '{_source}'.")
        };
        _observations.Add(new Observation(update.SequenceNumber, value));
        int retainedCount = _lookback + _offset + (_includeCurrent ? 0 : 1);
        if (_observations.Count > retainedCount)
        {
            _observations.RemoveAt(0);
        }

        int end = _observations.Count - 1 - _offset - (_includeCurrent ? 0 : 1);
        int start = end - _lookback + 1;
        if (start < 0 || end < 0)
        {
            return Invalid(update.TimestampNanoseconds);
        }

        Observation highest = _observations[start];
        Observation lowest = _observations[start];
        for (int index = start + 1; index <= end; index++)
        {
            Observation current = _observations[index];
            if (current.Value > highest.Value)
            {
                highest = current;
            }

            if (current.Value < lowest.Value)
            {
                lowest = current;
            }
        }

        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                [ExtremaOutputKeys.Highest] = Number(highest.Value),
                [ExtremaOutputKeys.Lowest] = Number(lowest.Value),
                [ExtremaOutputKeys.HighestIndex] = Number(highest.SequenceNumber),
                [ExtremaOutputKeys.LowestIndex] = Number(lowest.SequenceNumber)
            });
    }

    public void Reset() => _observations.Clear();

    private static IndicatorResult Invalid(long timestamp) => new(
        timestamp,
        new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [ExtremaOutputKeys.Highest] = IndicatorValue.Invalid(
                IndicatorValueType.Number, "Insufficient history for the extrema window."),
            [ExtremaOutputKeys.Lowest] = IndicatorValue.Invalid(
                IndicatorValueType.Number, "Insufficient history for the extrema window."),
            [ExtremaOutputKeys.HighestIndex] = IndicatorValue.Invalid(
                IndicatorValueType.Number, "Insufficient history for the extrema window."),
            [ExtremaOutputKeys.LowestIndex] = IndicatorValue.Invalid(
                IndicatorValueType.Number, "Insufficient history for the extrema window.")
        });

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static T Get<T>(
        IReadOnlyDictionary<string, object?> parameters,
        string key,
        T defaultValue) =>
        parameters.TryGetValue(key, out object? value) && value is T typedValue
            ? typedValue
            : defaultValue;

    private readonly record struct Observation(long SequenceNumber, decimal Value);
}
