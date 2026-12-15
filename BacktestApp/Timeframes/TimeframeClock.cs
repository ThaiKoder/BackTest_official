using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BacktestApp.Timeframes;

internal enum TimeframeEventKind
{
    /// <summary>A bar of the timeframe is complete and readable from now on.</summary>
    Close,
    /// <summary>A bar of the timeframe has just opened: only its open price exists.</summary>
    Open
}

/// <summary>
/// One event of the common clock. <see cref="Bar"/> is the closed bar for a close,
/// and the bar reduced to its open price (not closed) for an opening.
/// <see cref="InstantNanoseconds"/> is the simulated instant at which the event is
/// known; it is never earlier than the bar's own close (or open).
/// </summary>
internal readonly record struct TimeframeEvent(TimeframeEventKind Kind, int Seconds, PriceActionCandle Bar,
    long InstantNanoseconds);

/// <summary>
/// Common simulation clock of every timeframe. It advances on the base series only
/// (the finest data of the dataset, never the timeframe displayed by the chart): each
/// base bar gives two instants, its opening then its close. At each instant it
/// reports, in a deterministic order (closes before openings, smaller timeframes
/// first), which bars of each timeframe close or open, and keeps one
/// <see cref="TimeframeSeries"/> per timeframe with the closed bars only. A bucket
/// whose last base bar is missing closes at the first later instant, never before
/// its end. The bar being formed exposes only what has been observed so far.
/// </summary>
internal sealed class TimeframeClock
{
    private sealed class Track(int seconds)
    {
        internal readonly int Seconds = seconds;
        internal readonly TimeframeSeries Series = new(seconds);
        internal readonly CandleAggregator Aggregator = new(TimeframeCatalog.Nanoseconds(seconds));
    }

    private readonly Track[] _tracks;
    private readonly Dictionary<int, Track> _bySeconds;
    private readonly List<PriceActionCandle> _base = [];
    private PriceActionCandle? _opening;

    internal TimeframeClock(int baseSeconds, IEnumerable<int> timeframes)
    {
        ArgumentNullException.ThrowIfNull(timeframes);
        if (baseSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(baseSeconds));
        BaseSeconds = baseSeconds;
        BaseDurationNanoseconds = TimeframeCatalog.Nanoseconds(baseSeconds);
        _tracks = timeframes.Append(baseSeconds).Distinct().Order().Select(seconds =>
        {
            var availability = TimeframeCatalog.Availability(seconds, baseSeconds);
            if (!availability.IsAvailable)
                throw new InvalidOperationException($"{TimeframeCatalog.Label(seconds)} indisponible : {availability.Reason}");
            return new Track(seconds);
        }).ToArray();
        _bySeconds = _tracks.ToDictionary(track => track.Seconds);
    }

    internal int BaseSeconds { get; }
    internal long BaseDurationNanoseconds { get; }

    /// <summary>Timeframes driven by the clock, smallest first (the base interval included).</summary>
    internal IEnumerable<int> Timeframes => _tracks.Select(track => track.Seconds);

    internal IReadOnlyList<PriceActionCandle> BaseBars => _base;

    /// <summary>Instant of the last event produced.</summary>
    internal long Now { get; private set; } = long.MinValue;

    internal bool Contains(int seconds) => _bySeconds.ContainsKey(seconds);

    internal TimeframeSeries Series(int seconds) =>
        _bySeconds.TryGetValue(seconds, out var track) ? track.Series
            : throw new KeyNotFoundException($"{TimeframeCatalog.Label(seconds)} n'est pas suivi par l'horloge.");

    /// <summary>
    /// Bar of <paramref name="seconds"/> being formed at <see cref="Now"/>, with only the
    /// prices observed so far (never its final high, low or close); null between buckets.
    /// </summary>
    internal PriceActionCandle? Forming(int seconds)
    {
        var track = _bySeconds[seconds];
        var formed = track.Aggregator.Forming;
        if (_opening is not { } open) return formed;
        if (formed is not { } bar)
            return new(CandleAggregator.BucketStart(open.TimestampNanoseconds, track.Aggregator.IntervalNanoseconds),
                open.Open, open.Open, open.Open, open.Open, 0, IsClosed: false);
        return bar with { High = Math.Max(bar.High, open.Open), Low = Math.Min(bar.Low, open.Open), Close = open.Open };
    }

    /// <summary>Opening instant of the next base bar: late closes (gaps), then openings.</summary>
    internal IReadOnlyList<TimeframeEvent> Open(PriceActionCandle baseBar)
    {
        if (_opening != null) throw new InvalidOperationException("La bougie de base précédente n'est pas clôturée.");
        if (!baseBar.IsClosed) throw new InvalidDataException("L'horloge n'avance que sur des bougies de base clôturées.");
        if (_base.Count != 0 && baseBar.TimestampNanoseconds <= _base[^1].TimestampNanoseconds)
            throw new InvalidDataException("Bougies de base reçues dans le désordre.");
        long now = baseBar.TimestampNanoseconds;
        var events = new List<TimeframeEvent>();
        foreach (var track in _tracks)
            if (track.Aggregator.CloseThrough(now - 1) is { } closed)
                events.Add(Closed(track, closed, now));
        foreach (var track in _tracks)
        {
            if (track.Aggregator.Forming != null) continue;
            long start = CandleAggregator.BucketStart(now, track.Aggregator.IntervalNanoseconds);
            events.Add(new(TimeframeEventKind.Open, track.Seconds,
                new(start, baseBar.Open, baseBar.Open, baseBar.Open, baseBar.Open, 0, IsClosed: false), now));
        }
        _opening = baseBar;
        Now = now;
        return events;
    }

    /// <summary>Close instant of the base bar given to <see cref="Open"/>: the buckets ending there close.</summary>
    internal IReadOnlyList<TimeframeEvent> Close()
    {
        var bar = _opening ?? throw new InvalidOperationException("Aucune bougie de base ouverte.");
        _opening = null;
        _base.Add(bar);
        long now = checked(bar.TimestampNanoseconds + BaseDurationNanoseconds - 1);
        var events = new List<TimeframeEvent>();
        foreach (var track in _tracks)
        {
            if (track.Aggregator.Add(bar) is { } late) events.Add(Closed(track, late, now));
            if (track.Aggregator.CloseThrough(now) is { } closed) events.Add(Closed(track, closed, now));
        }
        Now = now;
        return events;
    }

    private static TimeframeEvent Closed(Track track, PriceActionCandle bar, long now)
    {
        track.Series.Append(bar);
        return new(TimeframeEventKind.Close, track.Seconds, bar, now);
    }

    /// <summary>
    /// Returns to the state reached after <paramref name="baseCount"/> base bars: later
    /// bars of every timeframe are forgotten and the buckets being formed are rebuilt
    /// from the base bars kept, so that a new progression produces the same events once.
    /// </summary>
    internal void Rewind(int baseCount)
    {
        if (baseCount < 0 || baseCount > _base.Count) throw new ArgumentOutOfRangeException(nameof(baseCount));
        _opening = null;
        _base.RemoveRange(baseCount, _base.Count - baseCount);
        long through = baseCount == 0 ? long.MinValue : checked(_base[^1].TimestampNanoseconds + BaseDurationNanoseconds - 1);
        foreach (var track in _tracks)
        {
            var series = track.Series;
            series.Truncate(baseCount == 0 ? 0 : series.ClosedCountAt(through));
            track.Aggregator.Reset();
            long from = series.Count == 0 ? long.MinValue : series.CloseTimeOf(series.Bars[^1]) + 1;
            for (int i = FirstAtOrAfter(from); i < _base.Count; i++)
                if (track.Aggregator.Add(_base[i]) != null)
                    throw new InvalidOperationException("État de l'horloge incohérent après le recul.");
        }
        Now = through;
    }

    private int FirstAtOrAfter(long time)
    {
        int low = 0, high = _base.Count;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_base[middle].TimestampNanoseconds < time) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
