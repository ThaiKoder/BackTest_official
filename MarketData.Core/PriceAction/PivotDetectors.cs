using System.Buffers.Binary;

namespace MarketData.Core.PriceAction;

public enum PricePlateauPolicy : byte
{
    Reject,
    First,
    Last
}

public sealed record LocalPivotOptions(
    int LeftBars,
    int RightBars,
    PricePlateauPolicy PlateauPolicy = PricePlateauPolicy.Reject,
    decimal MinimumAmplitude = 0,
    int MinimumDistanceBars = 1);

public sealed record PivotDetectionResult(
    PricePivot? Confirmed,
    PricePivot? Provisional);

public sealed class LocalPivotDetector
{
    private readonly LocalPivotOptions _options;
    private readonly List<IndexedCandle> _candles = new();
    private long? _lastPivotIndex;

    public int BufferedCandleCount => _candles.Count;

    public LocalPivotDetector(LocalPivotOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.LeftBars);
        ArgumentOutOfRangeException.ThrowIfNegative(options.RightBars);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MinimumAmplitude);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MinimumDistanceBars);
        _options = options;
    }

    public PivotDetectionResult Update(long sequenceNumber, PriceActionCandle candle)
    {
        if (!candle.IsClosed)
        {
            return new PivotDetectionResult(null, null);
        }

        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        _candles.Add(new IndexedCandle(sequenceNumber, candle));
        int candidateIndex = _candles.Count - 1 - _options.RightBars;
        if (candidateIndex < _options.LeftBars)
        {
            return Complete(new PivotDetectionResult(null, null));
        }

        IndexedCandle candidate = _candles[candidateIndex];
        if (_lastPivotIndex.HasValue &&
            candidate.SequenceNumber - _lastPivotIndex.Value < _options.MinimumDistanceBars)
        {
            return Complete(new PivotDetectionResult(null, null));
        }

        int windowStart = candidateIndex - _options.LeftBars;
        int windowEnd = candidateIndex + _options.RightBars;
        bool high = IsHigh(candidateIndex, windowStart, windowEnd);
        bool low = IsLow(candidateIndex, windowStart, windowEnd);
        if (high == low)
        {
            return Complete(new PivotDetectionResult(null, null));
        }

        decimal amplitude = high
            ? candidate.Candle.High - Enumerable.Range(windowStart, windowEnd - windowStart + 1)
                .Select(index => _candles[index].Candle.Low).Min()
            : Enumerable.Range(windowStart, windowEnd - windowStart + 1)
                .Select(index => _candles[index].Candle.High).Max() - candidate.Candle.Low;
        if (amplitude < _options.MinimumAmplitude)
        {
            return Complete(new PivotDetectionResult(null, null));
        }

        PriceDirection direction = high ? PriceDirection.Up : PriceDirection.Down;
        decimal price = high ? candidate.Candle.High : candidate.Candle.Low;
        var pivot = new PricePivot(
            PivotIdentity.Create(candidate.Candle.TimestampNanoseconds, direction, 1),
            new PricePoint(candidate.Candle.TimestampNanoseconds, price),
            direction,
            ConfirmationState.Confirmed,
            candle.TimestampNanoseconds);
        _lastPivotIndex = candidate.SequenceNumber;
        return Complete(new PivotDetectionResult(pivot, null));
    }

    public void Reset()
    {
        _candles.Clear();
        _lastPivotIndex = null;
    }

    private bool IsHigh(int candidateIndex, int start, int end) =>
        IsExtremum(candidateIndex, start, end, high: true);

    private bool IsLow(int candidateIndex, int start, int end) =>
        IsExtremum(candidateIndex, start, end, high: false);

    private PivotDetectionResult Complete(PivotDetectionResult result)
    {
        int capacity = _options.LeftBars + _options.RightBars + 1;
        if (_candles.Count > capacity)
        {
            _candles.RemoveRange(0, _candles.Count - capacity);
        }
        return result;
    }

    private bool IsExtremum(int candidateIndex, int start, int end, bool high)
    {
        decimal candidate = high
            ? _candles[candidateIndex].Candle.High
            : _candles[candidateIndex].Candle.Low;
        for (int index = start; index <= end; index++)
        {
            if (index == candidateIndex)
            {
                continue;
            }

            decimal other = high ? _candles[index].Candle.High : _candles[index].Candle.Low;
            if ((high && other > candidate) || (!high && other < candidate))
            {
                return false;
            }

            if (other != candidate)
            {
                continue;
            }

            if (_options.PlateauPolicy == PricePlateauPolicy.Reject ||
                (_options.PlateauPolicy == PricePlateauPolicy.First && index < candidateIndex) ||
                (_options.PlateauPolicy == PricePlateauPolicy.Last && index > candidateIndex))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct IndexedCandle(long SequenceNumber, PriceActionCandle Candle);
}

public enum ReversalDetectionMethod : byte
{
    ZigZag,
    DirectionalChange
}

public sealed record ReversalPivotOptions(
    ReversalDetectionMethod Method,
    decimal ReversalAmount,
    MeasurementUnit Unit,
    int MinimumDepthBars = 1,
    int MinimumDistanceBars = 1);

public sealed class ReversalPivotDetector
{
    private readonly ReversalPivotOptions _options;
    private decimal _tickSize;
    private PriceDirection _legDirection;
    private IndexedPoint? _extreme;
    private IndexedPoint? _candidateHigh;
    private IndexedPoint? _candidateLow;
    private long? _lastConfirmedIndex;

    public ReversalPivotDetector(ReversalPivotOptions options, decimal tickSize)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ReversalAmount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MinimumDepthBars);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MinimumDistanceBars);
        if (options.Unit is not (MeasurementUnit.Ticks or MeasurementUnit.Points or MeasurementUnit.Percentage))
        {
            throw new ArgumentException("Reversal pivots support ticks, points or percentage.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tickSize);
        _options = options;
        _tickSize = tickSize;
    }

    public PivotDetectionResult Update(long sequenceNumber, PricePoint point)
    {
        var current = new IndexedPoint(sequenceNumber, point);
        if (_extreme is null)
        {
            _extreme = current;
            _candidateHigh = current;
            _candidateLow = current;
            return new PivotDetectionResult(null, Provisional(current, PriceDirection.Neutral));
        }

        IndexedPoint extreme = _extreme.Value;
        if (_legDirection == PriceDirection.Neutral)
        {
            if (point.Price >= _candidateHigh!.Value.Point.Price)
            {
                _candidateHigh = current;
            }

            if (point.Price <= _candidateLow!.Value.Point.Price)
            {
                _candidateLow = current;
            }

            bool risesFromLow = point.Price - _candidateLow.Value.Point.Price >=
                Threshold(_candidateLow.Value.Point.Price) &&
                sequenceNumber - _candidateLow.Value.SequenceNumber >= _options.MinimumDepthBars;
            bool fallsFromHigh = _candidateHigh.Value.Point.Price - point.Price >=
                Threshold(_candidateHigh.Value.Point.Price) &&
                sequenceNumber - _candidateHigh.Value.SequenceNumber >= _options.MinimumDepthBars;
            if (!risesFromLow && !fallsFromHigh)
            {
                return new PivotDetectionResult(null, Provisional(current, PriceDirection.Neutral));
            }

            bool confirmLow = risesFromLow &&
                (!fallsFromHigh ||
                    _candidateLow.Value.SequenceNumber > _candidateHigh.Value.SequenceNumber);
            IndexedPoint confirmedExtreme = confirmLow
                ? _candidateLow.Value
                : _candidateHigh.Value;
            PriceDirection confirmedDirection = confirmLow
                ? PriceDirection.Down
                : PriceDirection.Up;
            PricePivot confirmed = Confirm(
                confirmedExtreme, confirmedDirection, point.TimestampNanoseconds);
            _legDirection = confirmLow ? PriceDirection.Up : PriceDirection.Down;
            _extreme = current;
            _candidateHigh = null;
            _candidateLow = null;
            _lastConfirmedIndex = confirmedExtreme.SequenceNumber;
            return new PivotDetectionResult(confirmed, Provisional(current, _legDirection));
        }

        bool extends = _legDirection == PriceDirection.Up
            ? point.Price >= extreme.Point.Price
            : point.Price <= extreme.Point.Price;
        if (extends)
        {
            _extreme = current;
            return new PivotDetectionResult(null, Provisional(current, _legDirection));
        }

        decimal reversal = Math.Abs(point.Price - extreme.Point.Price);
        bool depthReached = sequenceNumber - extreme.SequenceNumber >= _options.MinimumDepthBars;
        bool distanceReached = !_lastConfirmedIndex.HasValue ||
            extreme.SequenceNumber - _lastConfirmedIndex.Value >= _options.MinimumDistanceBars;
        if (reversal < Threshold(extreme.Point.Price) || !depthReached || !distanceReached)
        {
            return new PivotDetectionResult(null, Provisional(extreme, _legDirection));
        }

        PriceDirection pivotDirection = _legDirection;
        PricePivot pivot = Confirm(extreme, pivotDirection, point.TimestampNanoseconds);
        _lastConfirmedIndex = extreme.SequenceNumber;
        _legDirection = _legDirection == PriceDirection.Up ? PriceDirection.Down : PriceDirection.Up;
        _extreme = current;
        return new PivotDetectionResult(pivot, Provisional(current, _legDirection));
    }

    public void Reset()
    {
        _legDirection = PriceDirection.Neutral;
        _extreme = null;
        _candidateHigh = null;
        _candidateLow = null;
        _lastConfirmedIndex = null;
    }

    private decimal Threshold(decimal referencePrice) => _options.Unit switch
    {
        MeasurementUnit.Ticks => _options.ReversalAmount * _tickSize,
        MeasurementUnit.Points => _options.ReversalAmount,
        MeasurementUnit.Percentage => Math.Abs(referencePrice) * _options.ReversalAmount / 100,
        _ => throw new InvalidOperationException($"Unsupported unit '{_options.Unit}'.")
    };

    private PricePivot Confirm(
        IndexedPoint extreme,
        PriceDirection direction,
        long confirmationTimestamp) => new(
            PivotIdentity.Create(
                extreme.Point.TimestampNanoseconds,
                direction,
                (byte)(10 + _options.Method)),
            extreme.Point,
            direction,
            ConfirmationState.Confirmed,
            confirmationTimestamp);

    private PricePivot Provisional(IndexedPoint extreme, PriceDirection direction) => new(
        PivotIdentity.Create(
            extreme.Point.TimestampNanoseconds,
            direction,
            (byte)(20 + _options.Method)),
        extreme.Point,
        direction,
        ConfirmationState.Provisional);

    private readonly record struct IndexedPoint(long SequenceNumber, PricePoint Point);
}

internal static class PivotIdentity
{
    internal static Guid Create(long timestampNanoseconds, PriceDirection direction, byte method)
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(bytes, timestampNanoseconds);
        bytes[8] = unchecked((byte)direction);
        bytes[9] = method;
        return new Guid(bytes);
    }
}
