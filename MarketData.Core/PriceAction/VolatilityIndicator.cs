namespace MarketData.Core.PriceAction;

public enum VolatilityReferenceSource : byte
{
    Range,
    TrueRange
}

public enum VolatilityReferenceMethod : byte
{
    Mean,
    Median
}

public enum VolatilitySmoothingMethod : byte
{
    None,
    SimpleMovingAverage,
    ExponentialMovingAverage
}

public sealed record VolatilityOptions(
    int Lookback = 20,
    VolatilityReferenceSource ReferenceSource = VolatilityReferenceSource.Range,
    VolatilityReferenceMethod ReferenceMethod = VolatilityReferenceMethod.Mean,
    MeasurementUnit Unit = MeasurementUnit.Points,
    VolatilitySmoothingMethod Smoothing = VolatilitySmoothingMethod.None,
    int SmoothingPeriod = 3,
    bool IncludeCurrentInReference = false);

public sealed record VolatilityMetrics(
    decimal? MeanRange,
    decimal? MedianRange,
    decimal? MeanTrueRange,
    decimal? ReturnStandardDeviation,
    decimal? RangePercentile,
    decimal? RangeZScore,
    decimal? RelativeRange,
    decimal? RangeChange,
    decimal? Dispersion,
    decimal? MinimumRange,
    decimal? MaximumRange);

public static class VolatilityOutputKeys
{
    public const string MeanRange = "volatility.mean_range";
    public const string MedianRange = "volatility.median_range";
    public const string MeanTrueRange = "volatility.mean_true_range";
    public const string ReturnStandardDeviation = "volatility.return_std";
    public const string RangePercentile = "volatility.range_percentile";
    public const string RangeZScore = "volatility.range_zscore";
    public const string RelativeRange = "volatility.relative_range";
    public const string RangeChange = "volatility.range_change";
    public const string Dispersion = "volatility.dispersion";
    public const string MinimumRange = "volatility.minimum_range";
    public const string MaximumRange = "volatility.maximum_range";

    public static IReadOnlyList<string> All { get; } =
    [
        MeanRange,
        MedianRange,
        MeanTrueRange,
        ReturnStandardDeviation,
        RangePercentile,
        RangeZScore,
        RelativeRange,
        RangeChange,
        Dispersion,
        MinimumRange,
        MaximumRange
    ];
}

public sealed class VolatilityCalculator
{
    private readonly VolatilityOptions _options;
    private readonly MeasurementConverter _converter;
    private readonly Queue<Observation> _history = new();
    private decimal? _previousClose;

    public VolatilityCalculator(VolatilityOptions options, decimal tickSize)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Lookback);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SmoothingPeriod);
        if (options.Unit is not (MeasurementUnit.Points or MeasurementUnit.Ticks or MeasurementUnit.Percentage))
        {
            throw new ArgumentException(
                "Volatility ranges support points, ticks or percentage.", nameof(options));
        }

        _options = options;
        _converter = new MeasurementConverter(tickSize);
    }

    public VolatilityMetrics Update(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        decimal rawRange = candle.High - candle.Low;
        decimal rawTrueRange = _previousClose.HasValue
            ? Math.Max(
                rawRange,
                Math.Max(
                    Math.Abs(candle.High - _previousClose.Value),
                    Math.Abs(candle.Low - _previousClose.Value)))
            : rawRange;
        decimal range = ConvertRange(rawRange, candle.Close);
        decimal trueRange = ConvertRange(rawTrueRange, candle.Close);
        decimal? priceReturn = _previousClose.HasValue && _previousClose.Value != 0
            ? (candle.Close - _previousClose.Value) / _previousClose.Value
            : null;
        var current = new Observation(range, trueRange, priceReturn);

        Observation[] reference = _options.IncludeCurrentInReference
            ? _history.Append(current).TakeLast(_options.Lookback).ToArray()
            : _history.TakeLast(_options.Lookback).ToArray();
        Observation? previous = _history.Count == 0 ? null : _history.Last();
        VolatilityMetrics metrics = Calculate(current, reference, previous);

        _history.Enqueue(current);
        while (_history.Count > _options.Lookback)
        {
            _history.Dequeue();
        }

        _previousClose = candle.Close;
        return metrics;
    }

    public void Reset()
    {
        _history.Clear();
        _previousClose = null;
    }

    private VolatilityMetrics Calculate(
        Observation current,
        IReadOnlyList<Observation> reference,
        Observation? previous)
    {
        if (reference.Count == 0)
        {
            return new VolatilityMetrics(
                null, null, null, null, null, null, null,
                previous.HasValue
                    ? RelativeChange(Selected(current), Selected(previous.Value))
                    : null,
                null, null, null);
        }

        decimal[] ranges = reference.Select(item => item.Range).ToArray();
        decimal[] trueRanges = reference.Select(item => item.TrueRange).ToArray();
        decimal[] selected = reference.Select(Selected).ToArray();
        decimal[] smoothed = Smooth(selected);
        decimal referenceValue = _options.ReferenceMethod switch
        {
            VolatilityReferenceMethod.Mean => MathematicalOperators.Mean(smoothed),
            VolatilityReferenceMethod.Median => MathematicalOperators.Median(smoothed),
            _ => throw new InvalidOperationException(
                $"Unsupported reference method '{_options.ReferenceMethod}'.")
        };
        decimal[] returns = reference
            .Where(item => item.Return.HasValue)
            .Select(item => item.Return!.Value)
            .ToArray();
        decimal currentSelected = Selected(current);

        return new VolatilityMetrics(
            MathematicalOperators.Mean(ranges),
            MathematicalOperators.Median(ranges),
            MathematicalOperators.Mean(trueRanges),
            returns.Length == 0 ? null : MathematicalOperators.StandardDeviation(returns),
            100m * selected.Count(value => value <= currentSelected) / selected.Length,
            MathematicalOperators.ZScore(currentSelected, selected),
            MathematicalOperators.Ratio(currentSelected, referenceValue),
            previous.HasValue
                ? RelativeChange(currentSelected, Selected(previous.Value))
                : null,
            MathematicalOperators.Variance(selected),
            MathematicalOperators.Minimum(selected),
            MathematicalOperators.Maximum(selected));
    }

    private decimal[] Smooth(IReadOnlyList<decimal> values)
    {
        if (_options.Smoothing == VolatilitySmoothingMethod.None || values.Count == 1)
        {
            return values.ToArray();
        }

        var result = new decimal[values.Count];
        if (_options.Smoothing == VolatilitySmoothingMethod.SimpleMovingAverage)
        {
            for (int index = 0; index < values.Count; index++)
            {
                int start = Math.Max(0, index - _options.SmoothingPeriod + 1);
                result[index] = values.Skip(start).Take(index - start + 1).Average();
            }

            return result;
        }

        decimal alpha = 2m / (_options.SmoothingPeriod + 1);
        result[0] = values[0];
        for (int index = 1; index < values.Count; index++)
        {
            result[index] = (alpha * values[index]) + ((1 - alpha) * result[index - 1]);
        }

        return result;
    }

    private decimal ConvertRange(decimal value, decimal referencePrice) => _options.Unit switch
    {
        MeasurementUnit.Points => value,
        MeasurementUnit.Ticks => _converter.ConvertPrice(
            value, MeasurementUnit.Points, MeasurementUnit.Ticks),
        MeasurementUnit.Percentage when referencePrice != 0 => _converter.ConvertPrice(
            value,
            MeasurementUnit.Points,
            MeasurementUnit.Percentage,
            referencePrice),
        MeasurementUnit.Percentage => throw new ArgumentOutOfRangeException(
            nameof(referencePrice), "Percentage range requires a non-zero close."),
        _ => throw new InvalidOperationException($"Unsupported unit '{_options.Unit}'.")
    };

    private decimal Selected(Observation observation) =>
        _options.ReferenceSource == VolatilityReferenceSource.Range
            ? observation.Range
            : observation.TrueRange;

    private static decimal? RelativeChange(decimal current, decimal previous) =>
        previous == 0 ? null : (current - previous) / previous;

    private readonly record struct Observation(
        decimal Range,
        decimal TrueRange,
        decimal? Return);
}

public sealed class VolatilityIndicator : IPriceActionIndicator
{
    private VolatilityCalculator? _calculator;

    public IndicatorDescriptor Descriptor { get; } = new(
        "volatility.metrics",
        "Volatility metrics",
        "Range, true range, return dispersion and relative volatility metrics.",
        IndicatorCategory.Volatility,
        new Version(1, 0),
        [],
        VolatilityOutputKeys.All
            .Select(key => new IndicatorPortDefinition(key, IndicatorValueType.Number))
            .ToArray(),
        [
            new("lookback", IndicatorParameterKind.Lookback, typeof(int), 20),
            new("referenceSource", IndicatorParameterKind.Source, typeof(VolatilityReferenceSource), VolatilityReferenceSource.Range),
            new("referenceMethod", IndicatorParameterKind.Custom, typeof(VolatilityReferenceMethod), VolatilityReferenceMethod.Mean),
            new("unit", IndicatorParameterKind.Unit, typeof(MeasurementUnit), MeasurementUnit.Points),
            new("smoothing", IndicatorParameterKind.Custom, typeof(VolatilitySmoothingMethod), VolatilitySmoothingMethod.None),
            new("smoothingPeriod", IndicatorParameterKind.Lookback, typeof(int), 3),
            new("includeCurrent", IndicatorParameterKind.Custom, typeof(bool), false)
        ],
        2);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _calculator = new VolatilityCalculator(
            new VolatilityOptions(
                Get(context.Parameters, "lookback", 20),
                Get(context.Parameters, "referenceSource", VolatilityReferenceSource.Range),
                Get(context.Parameters, "referenceMethod", VolatilityReferenceMethod.Mean),
                Get(context.Parameters, "unit", MeasurementUnit.Points),
                Get(context.Parameters, "smoothing", VolatilitySmoothingMethod.None),
                Get(context.Parameters, "smoothingPeriod", 3),
                Get(context.Parameters, "includeCurrent", false)),
            context.TickSize);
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
        VolatilityCalculator calculator = _calculator
            ?? throw new InvalidOperationException("The indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Volatility metrics require a candle.");
        VolatilityMetrics metrics = calculator.Update(candle);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                [VolatilityOutputKeys.MeanRange] = Value(metrics.MeanRange, "Mean range requires history."),
                [VolatilityOutputKeys.MedianRange] = Value(metrics.MedianRange, "Median range requires history."),
                [VolatilityOutputKeys.MeanTrueRange] = Value(metrics.MeanTrueRange, "Mean true range requires history."),
                [VolatilityOutputKeys.ReturnStandardDeviation] = Value(metrics.ReturnStandardDeviation, "Return deviation requires prior returns."),
                [VolatilityOutputKeys.RangePercentile] = Value(metrics.RangePercentile, "Range percentile requires history."),
                [VolatilityOutputKeys.RangeZScore] = Value(metrics.RangeZScore, "Range z-score requires non-zero dispersion."),
                [VolatilityOutputKeys.RelativeRange] = Value(metrics.RelativeRange, "Relative range requires a non-zero reference."),
                [VolatilityOutputKeys.RangeChange] = Value(metrics.RangeChange, "Range change requires a non-zero previous range."),
                [VolatilityOutputKeys.Dispersion] = Value(metrics.Dispersion, "Dispersion requires history."),
                [VolatilityOutputKeys.MinimumRange] = Value(metrics.MinimumRange, "Minimum range requires history."),
                [VolatilityOutputKeys.MaximumRange] = Value(metrics.MaximumRange, "Maximum range requires history.")
            });
    }

    public void Reset() => _calculator?.Reset();

    private static IndicatorValue Value(decimal? value, string error) => value.HasValue
        ? new IndicatorValue(IndicatorValueType.Number, value.Value)
        : IndicatorValue.Invalid(IndicatorValueType.Number, error);

    private static T Get<T>(IReadOnlyDictionary<string, object?> values, string key, T fallback) =>
        values.TryGetValue(key, out object? value) && value is T typed ? typed : fallback;
}
