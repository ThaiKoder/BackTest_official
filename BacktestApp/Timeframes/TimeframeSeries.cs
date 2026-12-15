using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;

namespace BacktestApp.Timeframes;

/// <summary>
/// Identity of a series: everything its construction depends on. Two consumers
/// share a series only when every characteristic is equal; the same timeframe
/// label built from another dataset, another base interval or another range
/// origin is another series. <see cref="Alignment"/> names the bucket rule
/// (<c>UTC</c>: buckets aligned on the Unix epoch, the rule of the converter and
/// of the Replay aggregation).
/// </summary>
internal sealed record TimeframeSeriesKey(string Source, int BaseSeconds, int Seconds, long OriginNanoseconds,
    string Alignment = TimeframeSeriesKey.UtcAlignment)
{
    internal const string UtcAlignment = "UTC";
}

/// <summary>
/// Incremental aggregation of closed base bars into buckets of a larger interval,
/// aligned on the Unix epoch in UTC (same rule as <c>BinaryTimeframeConverter</c>
/// and <c>ReplayTimeline</c>): Open = first, High = max, Low = min, Close = last,
/// Volume = sum. The bucket being built is <see cref="Forming"/>: it only contains
/// what was observed so far and is never returned as closed before its end.
/// </summary>
internal sealed class CandleAggregator
{
    private readonly long _interval;
    private bool _has;
    private long _start;
    private decimal _open, _high, _low, _close, _volume;

    internal CandleAggregator(long intervalNanoseconds)
    {
        if (intervalNanoseconds <= 0) throw new ArgumentOutOfRangeException(nameof(intervalNanoseconds));
        _interval = intervalNanoseconds;
    }

    internal long IntervalNanoseconds => _interval;

    /// <summary>The bucket being built, flagged as not closed; null when empty.</summary>
    internal PriceActionCandle? Forming => _has ? new(_start, _open, _high, _low, _close, _volume, IsClosed: false) : null;

    /// <summary>Last nanosecond of the forming bucket.</summary>
    internal long? FormingEnd => _has ? _start + _interval - 1 : null;

    internal static long BucketStart(long timestamp, long interval)
    {
        long remainder = timestamp % interval;
        if (remainder < 0) remainder += interval;
        return timestamp - remainder;
    }

    /// <summary>
    /// Adds a closed base bar. When it belongs to a later bucket, the forming bucket
    /// is complete: it is returned as closed and the bar starts the next one.
    /// </summary>
    internal PriceActionCandle? Add(PriceActionCandle bar)
    {
        if (!bar.IsClosed) throw new InvalidDataException("Seules des bougies de base clôturées sont agrégées.");
        long start = BucketStart(bar.TimestampNanoseconds, _interval);
        PriceActionCandle? closed = null;
        if (_has)
        {
            if (start < _start) throw new InvalidDataException("Bougies de base reçues dans le désordre.");
            if (start == _start)
            {
                _high = Math.Max(_high, bar.High);
                _low = Math.Min(_low, bar.Low);
                _close = bar.Close;
                _volume += bar.Volume;
                return null;
            }
            closed = Close();
        }
        _has = true;
        _start = start;
        _open = bar.Open;
        _high = bar.High;
        _low = bar.Low;
        _close = bar.Close;
        _volume = bar.Volume;
        return closed;
    }

    /// <summary>Closes the forming bucket when its end is at or before <paramref name="now"/>.</summary>
    internal PriceActionCandle? CloseThrough(long now) => _has && _start + _interval - 1 <= now ? Close() : null;

    internal void Reset() => _has = false;

    private PriceActionCandle Close()
    {
        _has = false;
        return new(_start, _open, _high, _low, _close, _volume);
    }
}

/// <summary>
/// Closed bars of one timeframe, in time order. A bar is readable from its close
/// (<c>open + duration − 1 ns</c>); <see cref="ClosedCountAt"/> never exposes a bar
/// that is not closed yet at a simulated instant, even when later bars are
/// already in memory. Data shared by every consumer of the series; consumer
/// states (indicator results, strategy attempts) live elsewhere.
/// </summary>
internal sealed class TimeframeSeries
{
    private readonly List<PriceActionCandle> _bars = [];

    internal TimeframeSeries(int seconds)
    {
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        Seconds = seconds;
        DurationNanoseconds = TimeframeCatalog.Nanoseconds(seconds);
    }

    internal int Seconds { get; }
    internal long DurationNanoseconds { get; }
    internal string Label => TimeframeCatalog.Label(Seconds);
    internal IReadOnlyList<PriceActionCandle> Bars => _bars;
    internal int Count => _bars.Count;

    /// <summary>Incremented by every change, so that consumers can detect a rebuild cheaply.</summary>
    internal int Version { get; private set; }

    internal long CloseTimeOf(PriceActionCandle bar) => checked(bar.TimestampNanoseconds + DurationNanoseconds - 1);

    internal void Append(PriceActionCandle bar)
    {
        if (!bar.IsClosed) throw new InvalidDataException("Une série ne contient que des bougies clôturées.");
        if (_bars.Count != 0 && bar.TimestampNanoseconds <= _bars[^1].TimestampNanoseconds)
            throw new InvalidDataException("Bougies reçues dans le désordre.");
        _bars.Add(bar);
        Version++;
    }

    /// <summary>Keeps the first <paramref name="count"/> bars.</summary>
    internal void Truncate(int count)
    {
        if (count < 0 || count > _bars.Count) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == _bars.Count) return;
        _bars.RemoveRange(count, _bars.Count - count);
        Version++;
    }

    /// <summary>Number of bars closed at <paramref name="now"/> (their close is at or before it).</summary>
    internal int ClosedCountAt(long now)
    {
        int low = 0, high = _bars.Count;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (CloseTimeOf(_bars[middle]) <= now) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
