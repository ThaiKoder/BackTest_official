namespace MarketData.Core.PriceAction;

public enum PriceGapKind : byte
{
    Opening,
    Range
}

public sealed record PriceGap(
    Guid Id,
    PriceGapKind Kind,
    PriceDirection Direction,
    PriceZone Zone,
    long CreatedAtNanoseconds,
    decimal InitialSize,
    decimal MaximumFillSize,
    decimal RemainingSize,
    long? FilledAtNanoseconds)
{
    public bool IsFilled => FilledAtNanoseconds.HasValue;

    public decimal FillRatio => InitialSize == 0
        ? 100
        : Math.Clamp(100 * MaximumFillSize / InitialSize, 0, 100);
}

public sealed record GapMetrics(
    PriceGap Gap,
    long AgeNanoseconds,
    long? FillDurationNanoseconds);

public sealed record GapDetectionResult(
    PriceGap? OpeningGap,
    PriceGap? RangeGap)
{
    public IReadOnlyList<PriceGap> Gaps =>
        new[] { OpeningGap, RangeGap }.OfType<PriceGap>().ToArray();
}

public static class PriceGapDetector
{
    public static GapDetectionResult Detect(
        PriceActionCandle previous,
        PriceActionCandle current,
        decimal minimumSize = 0)
    {
        Validate(previous, nameof(previous));
        Validate(current, nameof(current));
        ArgumentOutOfRangeException.ThrowIfNegative(minimumSize);
        if (current.TimestampNanoseconds <= previous.TimestampNanoseconds)
        {
            throw new ArgumentException("Gap candles must be strictly chronological.", nameof(current));
        }

        decimal openingDifference = current.Open - previous.Close;
        PriceGap? opening = Math.Abs(openingDifference) >= minimumSize && openingDifference != 0
            ? Create(
                PriceGapKind.Opening,
                openingDifference > 0 ? PriceDirection.Up : PriceDirection.Down,
                previous.Close,
                current.Open,
                current.TimestampNanoseconds)
            : null;

        PriceGap? range = current.Low > previous.High &&
            current.Low - previous.High >= minimumSize
                ? Create(
                    PriceGapKind.Range,
                    PriceDirection.Up,
                    previous.High,
                    current.Low,
                    current.TimestampNanoseconds)
                : current.High < previous.Low &&
                    previous.Low - current.High >= minimumSize
                    ? Create(
                        PriceGapKind.Range,
                        PriceDirection.Down,
                        current.High,
                        previous.Low,
                        current.TimestampNanoseconds)
                    : null;
        return new GapDetectionResult(opening, range);
    }

    private static PriceGap Create(
        PriceGapKind kind,
        PriceDirection direction,
        decimal first,
        decimal second,
        long timestamp)
    {
        decimal lower = Math.Min(first, second);
        decimal upper = Math.Max(first, second);
        Guid id = PriceObjectIdentity.Create(
            "gap", timestamp, $"{kind}:{direction}", lower, upper);
        var zone = new PriceZone(id, lower, upper, timestamp);
        decimal size = upper - lower;
        return new PriceGap(
            id, kind, direction, zone, timestamp, size, 0, size, null);
    }

    private static void Validate(PriceActionCandle candle, string parameterName)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", parameterName);
        }
    }
}

public sealed class PriceGapTracker
{
    private PriceGap _gap;
    private long? _lastTimestamp;

    public PriceGapTracker(PriceGap gap)
    {
        _gap = gap ?? throw new ArgumentNullException(nameof(gap));
        if (!_gap.Zone.IsValid || _gap.Direction == PriceDirection.Neutral ||
            _gap.Id != _gap.Zone.Id ||
            _gap.CreatedAtNanoseconds != _gap.Zone.CreatedAtNanoseconds ||
            _gap.InitialSize <= 0 ||
            _gap.InitialSize != _gap.Zone.Upper - _gap.Zone.Lower ||
            _gap.MaximumFillSize < 0 || _gap.MaximumFillSize > _gap.InitialSize ||
            _gap.RemainingSize != _gap.InitialSize - _gap.MaximumFillSize ||
            (_gap.FilledAtNanoseconds.HasValue != (_gap.RemainingSize == 0)) ||
            _gap.FilledAtNanoseconds < _gap.CreatedAtNanoseconds)
        {
            throw new ArgumentException("The initial gap is inconsistent.", nameof(gap));
        }
    }

    public PriceGap Current => _gap;

    public GapMetrics Update(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        if (candle.TimestampNanoseconds < _gap.CreatedAtNanoseconds ||
            (_lastTimestamp.HasValue && candle.TimestampNanoseconds <= _lastTimestamp.Value))
        {
            throw new ArgumentException("Gap tracking candles must be chronological.", nameof(candle));
        }

        _lastTimestamp = candle.TimestampNanoseconds;
        if (!_gap.IsFilled)
        {
            decimal observedFill = _gap.Direction switch
            {
                PriceDirection.Up => _gap.Zone.Upper -
                    Math.Clamp(candle.Low, _gap.Zone.Lower, _gap.Zone.Upper),
                PriceDirection.Down =>
                    Math.Clamp(candle.High, _gap.Zone.Lower, _gap.Zone.Upper) - _gap.Zone.Lower,
                _ => throw new InvalidOperationException("A gap direction cannot be neutral.")
            };
            decimal maximumFill = Math.Clamp(
                Math.Max(_gap.MaximumFillSize, observedFill), 0, _gap.InitialSize);
            decimal remaining = Math.Clamp(_gap.InitialSize - maximumFill, 0, _gap.InitialSize);
            long? filledAt = remaining == 0 ? candle.TimestampNanoseconds : null;
            _gap = _gap with
            {
                MaximumFillSize = maximumFill,
                RemainingSize = remaining,
                FilledAtNanoseconds = filledAt
            };
        }

        return Describe(candle.TimestampNanoseconds);
    }

    public GapMetrics Describe(long timestampNanoseconds)
    {
        if (timestampNanoseconds < _gap.CreatedAtNanoseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(timestampNanoseconds));
        }

        return new GapMetrics(
            _gap,
            timestampNanoseconds - _gap.CreatedAtNanoseconds,
            _gap.FilledAtNanoseconds.HasValue
                ? _gap.FilledAtNanoseconds.Value - _gap.CreatedAtNanoseconds
                : null);
    }
}

public sealed record GapEngineResult(
    IReadOnlyList<PriceGap> CreatedGaps,
    IReadOnlyList<GapMetrics> Gaps,
    GapMetrics? SelectedGap);

public sealed class PriceGapEngine
{
    private readonly decimal _minimumSize;
    private readonly Dictionary<Guid, PriceGapTracker> _trackers = [];
    private PriceActionCandle? _previous;

    public PriceGapEngine(decimal minimumSize = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumSize);
        _minimumSize = minimumSize;
    }

    public GapEngineResult Update(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        if (_previous.HasValue && candle.TimestampNanoseconds <= _previous.Value.TimestampNanoseconds)
        {
            throw new ArgumentException("Gap engine candles must be strictly chronological.", nameof(candle));
        }

        var metrics = new List<GapMetrics>(_trackers.Count + 2);
        foreach (PriceGapTracker tracker in _trackers.Values)
        {
            metrics.Add(tracker.Update(candle));
        }

        PriceGap[] created = _previous.HasValue
            ? PriceGapDetector.Detect(_previous.Value, candle, _minimumSize).Gaps.ToArray()
            : [];
        foreach (PriceGap gap in created)
        {
            var tracker = new PriceGapTracker(gap);
            _trackers.Add(gap.Id, tracker);
            metrics.Add(tracker.Update(candle));
        }

        _previous = candle;
        GapMetrics? selected = metrics
            .OrderBy(item => item.Gap.IsFilled)
            .ThenByDescending(item => item.Gap.CreatedAtNanoseconds)
            .ThenByDescending(item => item.Gap.Kind)
            .FirstOrDefault();
        return new GapEngineResult(created, metrics, selected);
    }

    public void Reset()
    {
        _trackers.Clear();
        _previous = null;
    }
}
