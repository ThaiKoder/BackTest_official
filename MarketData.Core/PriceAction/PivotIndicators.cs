namespace MarketData.Core.PriceAction;

public static class PivotOutputKeys
{
    public const string Confirmed = "pivot.confirmed";
    public const string Provisional = "pivot.provisional";
}

public sealed class LocalPivotIndicator : IPriceActionIndicator
{
    private LocalPivotDetector? _detector;

    public IndicatorDescriptor Descriptor { get; } = new(
        "pivot.local",
        "Local pivots",
        "Local high and low pivots confirmed only after the configured right bars.",
        IndicatorCategory.Extrema,
        new Version(1, 0),
        [],
        [
            new(PivotOutputKeys.Confirmed, IndicatorValueType.Pivot),
            new(PivotOutputKeys.Provisional, IndicatorValueType.Pivot)
        ],
        [
            new("leftBars", IndicatorParameterKind.Lookback, typeof(int), 2),
            new("rightBars", IndicatorParameterKind.ConfirmationMode, typeof(int), 2),
            new("plateauPolicy", IndicatorParameterKind.Custom, typeof(PricePlateauPolicy), PricePlateauPolicy.Reject),
            new("minimumAmplitude", IndicatorParameterKind.MinimumDistance, typeof(decimal), 0m),
            new("minimumDistanceBars", IndicatorParameterKind.MinimumDistance, typeof(int), 1)
        ],
        3);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _detector = new LocalPivotDetector(new LocalPivotOptions(
            Get(context.Parameters, "leftBars", 2),
            Get(context.Parameters, "rightBars", 2),
            Get(context.Parameters, "plateauPolicy", PricePlateauPolicy.Reject),
            Get(context.Parameters, "minimumAmplitude", 0m),
            Get(context.Parameters, "minimumDistanceBars", 1)));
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
        LocalPivotDetector detector = _detector
            ?? throw new InvalidOperationException("The indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Local pivots require a candle.");
        return Result(update.TimestampNanoseconds, detector.Update(update.SequenceNumber, candle));
    }

    public void Reset() => _detector?.Reset();

    private static IndicatorResult Result(long timestamp, PivotDetectionResult detection) => new(
        timestamp,
        new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [PivotOutputKeys.Confirmed] = Pivot(detection.Confirmed, "No pivot was confirmed on this bar."),
            [PivotOutputKeys.Provisional] = Pivot(detection.Provisional, "Local pivots expose confirmed values only.")
        });

    private static IndicatorValue Pivot(PricePivot? pivot, string error) => pivot is null
        ? IndicatorValue.Invalid(IndicatorValueType.Pivot, error)
        : new IndicatorValue(IndicatorValueType.Pivot, pivot);

    private static T Get<T>(IReadOnlyDictionary<string, object?> values, string key, T fallback) =>
        values.TryGetValue(key, out object? value) && value is T typed ? typed : fallback;
}

public sealed class ReversalPivotIndicator : IPriceActionIndicator
{
    private ReversalPivotDetector? _detector;
    private CandlePriceSource _source;

    public IndicatorDescriptor Descriptor { get; } = new(
        "pivot.reversal",
        "Reversal pivots",
        "ZigZag or Directional Change pivots from one unambiguous price source per bar.",
        IndicatorCategory.Extrema,
        new Version(1, 0),
        [],
        [
            new(PivotOutputKeys.Confirmed, IndicatorValueType.Pivot),
            new(PivotOutputKeys.Provisional, IndicatorValueType.Pivot)
        ],
        [
            new("method", IndicatorParameterKind.Custom, typeof(ReversalDetectionMethod), ReversalDetectionMethod.ZigZag),
            new("source", IndicatorParameterKind.Source, typeof(CandlePriceSource), CandlePriceSource.Close),
            new("reversalAmount", IndicatorParameterKind.Threshold, typeof(decimal), 4m),
            new("unit", IndicatorParameterKind.Unit, typeof(MeasurementUnit), MeasurementUnit.Ticks),
            new("minimumDepthBars", IndicatorParameterKind.MinimumDuration, typeof(int), 1),
            new("minimumDistanceBars", IndicatorParameterKind.MinimumDistance, typeof(int), 1)
        ],
        2);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _source = Get(context.Parameters, "source", CandlePriceSource.Close);
        _detector = new ReversalPivotDetector(
            new ReversalPivotOptions(
                Get(context.Parameters, "method", ReversalDetectionMethod.ZigZag),
                Get(context.Parameters, "reversalAmount", 4m),
                Get(context.Parameters, "unit", MeasurementUnit.Ticks),
                Get(context.Parameters, "minimumDepthBars", 1),
                Get(context.Parameters, "minimumDistanceBars", 1)),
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
        ReversalPivotDetector detector = _detector
            ?? throw new InvalidOperationException("The indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Reversal pivots require a candle.");
        decimal price = _source switch
        {
            CandlePriceSource.Open => candle.Open,
            CandlePriceSource.High => candle.High,
            CandlePriceSource.Low => candle.Low,
            CandlePriceSource.Close => candle.Close,
            _ => throw new InvalidOperationException($"Unsupported source '{_source}'.")
        };
        PivotDetectionResult detection = detector.Update(
            update.SequenceNumber,
            new PricePoint(candle.TimestampNanoseconds, price));
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                [PivotOutputKeys.Confirmed] = Pivot(
                    detection.Confirmed, "No reversal pivot was confirmed on this bar."),
                [PivotOutputKeys.Provisional] = Pivot(
                    detection.Provisional, "No provisional reversal pivot is available.")
            });
    }

    public void Reset() => _detector?.Reset();

    private static IndicatorValue Pivot(PricePivot? pivot, string error) => pivot is null
        ? IndicatorValue.Invalid(IndicatorValueType.Pivot, error)
        : new IndicatorValue(IndicatorValueType.Pivot, pivot);

    private static T Get<T>(IReadOnlyDictionary<string, object?> values, string key, T fallback) =>
        values.TryGetValue(key, out object? value) && value is T typed ? typed : fallback;
}
