using System.Globalization;

namespace MarketData.Core.PriceAction;

public enum CandleSelectionMode : byte
{
    Current,
    BarsAgo,
    AtOrBeforeUtc,
    HighestHigh,
    LowestLow,
    HighestClose,
    LowestClose
}

public static class CandleBuilderOutputKeys
{
    public const string Candle = "candle.value";
    public const string Open = "candle.open";
    public const string High = "candle.high";
    public const string Low = "candle.low";
    public const string Close = "candle.close";
    public const string Volume = "candle.volume";
    public const string OpenPoint = "candle.open_point";
    public const string HighPoint = "candle.high_point";
    public const string LowPoint = "candle.low_point";
    public const string ClosePoint = "candle.close_point";

    public static IReadOnlyList<IndicatorPortDefinition> Ports { get; } =
    [
        new(Candle, IndicatorValueType.Candle),
        new(Open, IndicatorValueType.Number),
        new(High, IndicatorValueType.Number),
        new(Low, IndicatorValueType.Number),
        new(Close, IndicatorValueType.Number),
        new(Volume, IndicatorValueType.Number),
        new(OpenPoint, IndicatorValueType.Point),
        new(HighPoint, IndicatorValueType.Point),
        new(LowPoint, IndicatorValueType.Point),
        new(ClosePoint, IndicatorValueType.Point)
    ];

    internal static IndicatorResult Result(long timestamp, PriceActionCandle candle) => new(
        timestamp,
        new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [Candle] = new(IndicatorValueType.Candle, candle),
            [Open] = Number(candle.Open),
            [High] = Number(candle.High),
            [Low] = Number(candle.Low),
            [Close] = Number(candle.Close),
            [Volume] = Number(candle.Volume),
            [OpenPoint] = Point(candle, candle.Open),
            [HighPoint] = Point(candle, candle.High),
            [LowPoint] = Point(candle, candle.Low),
            [ClosePoint] = Point(candle, candle.Close)
        });

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Point(PriceActionCandle candle, decimal price) =>
        new(IndicatorValueType.Point, new PricePoint(candle.TimestampNanoseconds, price));
}

public sealed class CurrentCandleIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "source.candle.current",
        "Current candle OHLC",
        "Exposes the current candle, raw OHLCV numbers and drawable OHLC price points.",
        IndicatorCategory.Source,
        new Version(1, 0),
        [],
        CandleBuilderOutputKeys.Ports,
        [],
        1);

    public void Initialize(IndicatorInitializationContext context) => Reset();
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update) =>
        CandleBuilderOutputKeys.Result(update.TimestampNanoseconds, RequireCandle(update));
    public void Reset() { }

    internal static PriceActionCandle RequireCandle(IndicatorUpdateContext update) =>
        update.Candle is { IsValid: true } candle
            ? candle
            : throw new InvalidOperationException("A valid candle is required.");
}

public sealed class ConditionalCandleSequenceIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "source.candle.sequence",
        "Conditional candle sequence",
        "Interactive OHLC preview sequence. Phase 1 exposes the current candle while preserving historical preview references.",
        IndicatorCategory.Source,
        new Version(1, 0),
        [],
        CandleBuilderOutputKeys.Ports,
        [new("previousCandleCount", IndicatorParameterKind.Lookback, typeof(int),
            CandleSequencePreview.DefaultPreviousCandleCount)],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        int count = parameters.Get<int>("previousCandleCount");
        if (count is < 0 or > CandleSequencePreview.MaximumPreviousCandleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle current = CurrentCandleIndicator.RequireCandle(update);
        return CandleBuilderOutputKeys.Result(update.TimestampNanoseconds, current);
    }

    public void Reset()
    {
    }
}

public sealed class HistoricalCandleSelectorIndicator : IPriceActionIndicator
{
    private readonly List<PriceActionCandle> _history = [];
    private CandleSelectionMode _mode;
    private int _barsAgo;
    private int _lookback;
    private int _historyLimit;
    private long? _targetTimestamp;

    public IndicatorDescriptor Descriptor { get; } = new(
        "source.candle.select",
        "Select candle from history",
        "Selects a candle by bars ago, UTC date, or an OHLC extremum over the previous N candles.",
        IndicatorCategory.Source,
        new Version(1, 0),
        [],
        CandleBuilderOutputKeys.Ports,
        [
            new("mode", IndicatorParameterKind.Source, typeof(CandleSelectionMode), CandleSelectionMode.BarsAgo),
            new("barsAgo", IndicatorParameterKind.Offset, typeof(int), 1),
            new("lookback", IndicatorParameterKind.Lookback, typeof(int), 14),
            new("timestampUtc", IndicatorParameterKind.Source, typeof(string), string.Empty),
            new("historyLimit", IndicatorParameterKind.Lookback, typeof(int), 5000)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _mode = parameters.Get<CandleSelectionMode>("mode");
        _barsAgo = parameters.Get<int>("barsAgo");
        _lookback = parameters.Get<int>("lookback");
        _historyLimit = parameters.Get<int>("historyLimit");
        if (_barsAgo < 0 || _lookback <= 0 || _historyLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }
        string timestamp = parameters.Get<string>("timestampUtc");
        _targetTimestamp = string.IsNullOrWhiteSpace(timestamp)
            ? null
            : checked(DateTimeOffset.Parse(
                timestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
                .ToUnixTimeMilliseconds() * 1_000_000L);
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle current = CurrentCandleIndicator.RequireCandle(update);
        _history.Add(current);
        if (_history.Count > _historyLimit)
        {
            _history.RemoveRange(0, _history.Count - _historyLimit);
        }
        IReadOnlyList<PriceActionCandle> window = _history
            .Skip(Math.Max(0, _history.Count - _lookback))
            .ToArray();
        PriceActionCandle selected = _mode switch
        {
            CandleSelectionMode.Current => current,
            CandleSelectionMode.BarsAgo => _history[Math.Max(0, _history.Count - 1 - _barsAgo)],
            CandleSelectionMode.AtOrBeforeUtc => _targetTimestamp.HasValue
                ? _history.LastOrDefault(candle =>
                    candle.TimestampNanoseconds <= _targetTimestamp.Value, _history[0])
                : current,
            CandleSelectionMode.HighestHigh => window.MaxBy(candle => candle.High),
            CandleSelectionMode.LowestLow => window.MinBy(candle => candle.Low),
            CandleSelectionMode.HighestClose => window.MaxBy(candle => candle.Close),
            CandleSelectionMode.LowestClose => window.MinBy(candle => candle.Close),
            _ => current
        };
        return CandleBuilderOutputKeys.Result(update.TimestampNanoseconds, selected);
    }

    public void Reset() => _history.Clear();
}

public sealed class MatchingCandleSelectorIndicator : IPriceActionIndicator
{
    private readonly List<PriceActionCandle> _matches = [];
    private int _matchesAgo;
    private int _historyLimit;

    public IndicatorDescriptor Descriptor { get; } = new(
        "source.candle.matching",
        "Select candle by condition",
        "Keeps candles matching a connected boolean expression and exposes the selected occurrence.",
        IndicatorCategory.Source,
        new Version(1, 0),
        [new("condition", IndicatorValueType.Boolean)],
        CandleBuilderOutputKeys.Ports,
        [
            new("matchesAgo", IndicatorParameterKind.Offset, typeof(int), 0),
            new("historyLimit", IndicatorParameterKind.Lookback, typeof(int), 2000)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _matchesAgo = parameters.Get<int>("matchesAgo");
        _historyLimit = parameters.Get<int>("historyLimit");
        if (_matchesAgo < 0 || _historyLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle current = CurrentCandleIndicator.RequireCandle(update);
        if (update.Inputs["condition"].Require<bool>(IndicatorValueType.Boolean))
        {
            _matches.Add(current);
            if (_matches.Count > _historyLimit)
            {
                _matches.RemoveAt(0);
            }
        }
        PriceActionCandle selected = _matches.Count == 0
            ? current
            : _matches[Math.Max(0, _matches.Count - 1 - _matchesAgo)];
        return CandleBuilderOutputKeys.Result(update.TimestampNanoseconds, selected);
    }

    public void Reset() => _matches.Clear();
}
