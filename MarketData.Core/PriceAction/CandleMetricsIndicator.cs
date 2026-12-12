namespace MarketData.Core.PriceAction;

public static class CandleMetricKeys
{
    public const string Body = "candle.body";
    public const string SignedBody = "candle.signed_body";
    public const string Range = "candle.range";
    public const string UpperWick = "candle.upper_wick";
    public const string LowerWick = "candle.lower_wick";
    public const string Direction = "candle.direction";
    public const string BodyRatio = "candle.body_ratio";
    public const string UpperWickRatio = "candle.upper_wick_ratio";
    public const string LowerWickRatio = "candle.lower_wick_ratio";
    public const string ClosePosition = "candle.close_position";
    public const string OpenPosition = "candle.open_position";
    public const string Midpoint = "candle.midpoint";
    public const string BodyMidpoint = "candle.body_midpoint";
    public const string TrueRange = "candle.true_range";
    public const string BodyHigh = "candle.body_high";
    public const string BodyLow = "candle.body_low";

    public static IReadOnlyList<string> All { get; } =
    [
        Body,
        SignedBody,
        Range,
        UpperWick,
        LowerWick,
        Direction,
        BodyRatio,
        UpperWickRatio,
        LowerWickRatio,
        ClosePosition,
        OpenPosition,
        Midpoint,
        BodyMidpoint,
        TrueRange,
        BodyHigh,
        BodyLow
    ];
}

public sealed class CandleMetricsIndicator : IPriceActionIndicator
{
    private decimal? _previousClose;

    public IndicatorDescriptor Descriptor { get; } = new(
        "candle.metrics",
        "Candle metrics",
        "Atomic OHLC characteristics calculated once for downstream composition.",
        IndicatorCategory.Candle,
        new Version(1, 0),
        [],
        CandleMetricKeys.All
            .Select(key => new IndicatorPortDefinition(key, IndicatorValueType.Number))
            .ToArray(),
        [],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Candle metrics require a candle.");
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(update));
        }

        decimal signedBody = candle.Close - candle.Open;
        decimal body = Math.Abs(signedBody);
        decimal range = candle.High - candle.Low;
        decimal bodyHigh = Math.Max(candle.Open, candle.Close);
        decimal bodyLow = Math.Min(candle.Open, candle.Close);
        decimal trueRange = _previousClose.HasValue
            ? Math.Max(
                range,
                Math.Max(
                    Math.Abs(candle.High - _previousClose.Value),
                    Math.Abs(candle.Low - _previousClose.Value)))
            : range;

        var outputs = new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [CandleMetricKeys.Body] = Number(body),
            [CandleMetricKeys.SignedBody] = Number(signedBody),
            [CandleMetricKeys.Range] = Number(range),
            [CandleMetricKeys.UpperWick] = Number(candle.High - bodyHigh),
            [CandleMetricKeys.LowerWick] = Number(bodyLow - candle.Low),
            [CandleMetricKeys.Direction] = Number(Math.Sign(signedBody)),
            [CandleMetricKeys.BodyRatio] = Ratio(body, range),
            [CandleMetricKeys.UpperWickRatio] = Ratio(candle.High - bodyHigh, range),
            [CandleMetricKeys.LowerWickRatio] = Ratio(bodyLow - candle.Low, range),
            [CandleMetricKeys.ClosePosition] = Ratio(candle.Close - candle.Low, range),
            [CandleMetricKeys.OpenPosition] = Ratio(candle.Open - candle.Low, range),
            [CandleMetricKeys.Midpoint] = Number((candle.High + candle.Low) / 2),
            [CandleMetricKeys.BodyMidpoint] = Number((candle.Open + candle.Close) / 2),
            [CandleMetricKeys.TrueRange] = Number(trueRange),
            [CandleMetricKeys.BodyHigh] = Number(bodyHigh),
            [CandleMetricKeys.BodyLow] = Number(bodyLow)
        };

        _previousClose = candle.Close;
        return new IndicatorResult(update.TimestampNanoseconds, outputs);
    }

    public void Reset() => _previousClose = null;

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Ratio(decimal numerator, decimal denominator) =>
        denominator == 0
            ? IndicatorValue.Invalid(IndicatorValueType.Number, "A zero-range candle has no defined ratio.")
            : Number(numerator / denominator);
}

public sealed class SelectedCandleMetricsIndicator : IPriceActionIndicator
{
    private readonly CandleMetricsIndicator _inner = new();

    public IndicatorDescriptor Descriptor { get; } = new(
        "candle.metrics.selected",
        "Selected candle metrics",
        "Atomic OHLC characteristics calculated from an explicitly selected candle.",
        IndicatorCategory.Candle,
        new Version(1, 0),
        [new("candle", IndicatorValueType.Candle)],
        CandleMetricKeys.All
            .Select(key => new IndicatorPortDefinition(key, IndicatorValueType.Number))
            .ToArray(),
        [],
        1);

    public void Initialize(IndicatorInitializationContext context) =>
        _inner.Initialize(context);

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle candle = update.Inputs["candle"]
            .Require<PriceActionCandle>(IndicatorValueType.Candle);
        return _inner.Update(update with
        {
            Candle = candle,
            Inputs = new Dictionary<string, IndicatorValue>()
        });
    }

    public void Reset() => _inner.Reset();
}
