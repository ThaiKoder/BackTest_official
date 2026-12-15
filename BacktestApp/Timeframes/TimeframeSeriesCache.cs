using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Timeframes;

/// <summary>Reads the closed bars of a dataset's base series (the finest available).</summary>
internal interface ITimeframeBaseSource
{
    /// <summary>Identity of the data (for example the full path of the dataset's base directory).</summary>
    string Source { get; }

    int BaseSeconds { get; }

    /// <summary>
    /// Base bars opening at or after <paramref name="fromNanoseconds"/> and closed at or
    /// before <paramref name="throughNanoseconds"/>, in time order. A base bar cut by
    /// <paramref name="throughNanoseconds"/> is not returned.
    /// </summary>
    IEnumerable<PriceActionCandle> Read(long fromNanoseconds, long throughNanoseconds);
}

/// <summary>
/// Shares the series built from one base source: every consumer asking for the same
/// <see cref="TimeframeSeriesKey"/> reads the same <see cref="TimeframeSeries"/>, which
/// is built once and then extended incrementally as the closed limit advances (and
/// cut back when it moves back, for the Replay). Only bars whose bucket is complete at
/// the limit enter the series. Entries are dropped when the source changes or when no
/// consumer uses their timeframe anymore.
/// </summary>
internal sealed class TimeframeSeriesCache
{
    private sealed class Entry(TimeframeSeriesKey key)
    {
        internal readonly TimeframeSeries Series = new(key.Seconds);
        internal readonly CandleAggregator Aggregator = new(TimeframeCatalog.Nanoseconds(key.Seconds));
        internal readonly long Origin = key.OriginNanoseconds;
        internal long NextBase = key.OriginNanoseconds;
        internal long ClosedThrough = long.MinValue;
    }

    private readonly Dictionary<TimeframeSeriesKey, Entry> _entries = [];

    internal int Count => _entries.Count;

    /// <summary>Number of base reads performed, to verify that shared series are not rebuilt.</summary>
    internal int BuildCount { get; private set; }

    /// <summary>
    /// The series of <paramref name="seconds"/> built from <paramref name="source"/> from
    /// <paramref name="originNanoseconds"/>, containing every bar closed at
    /// <paramref name="closedThroughNanoseconds"/>. Throws when the timeframe cannot be
    /// built from the base series (it is never replaced by another one).
    /// </summary>
    internal TimeframeSeries Get(ITimeframeBaseSource source, int seconds, long originNanoseconds, long closedThroughNanoseconds)
    {
        ArgumentNullException.ThrowIfNull(source);
        var availability = TimeframeCatalog.Availability(seconds, source.BaseSeconds);
        if (!availability.IsAvailable)
            throw new InvalidOperationException($"{TimeframeCatalog.Label(seconds)} indisponible : {availability.Reason}");
        var key = new TimeframeSeriesKey(source.Source, source.BaseSeconds, seconds, originNanoseconds);
        if (!_entries.TryGetValue(key, out var entry)) _entries[key] = entry = new Entry(key);
        Sync(entry, source, closedThroughNanoseconds);
        return entry.Series;
    }

    private void Sync(Entry entry, ITimeframeBaseSource source, long through)
    {
        if (through == entry.ClosedThrough) return;
        var series = entry.Series;
        if (through < entry.ClosedThrough)
        {
            // Step back: forget every bar closed after the limit and rebuild the bucket being formed.
            int keep = series.ClosedCountAt(through);
            series.Truncate(keep);
            entry.Aggregator.Reset();
            entry.NextBase = keep == 0 ? entry.Origin : series.CloseTimeOf(series.Bars[keep - 1]) + 1;
        }
        if (through < entry.NextBase)
        {
            entry.ClosedThrough = through;
            return;
        }
        BuildCount++;
        long baseDuration = TimeframeCatalog.Nanoseconds(source.BaseSeconds);
        foreach (var bar in source.Read(entry.NextBase, through))
        {
            if (entry.Aggregator.Add(bar) is { } closed) series.Append(closed);
            entry.NextBase = bar.TimestampNanoseconds + baseDuration;
        }
        if (entry.Aggregator.CloseThrough(through) is { } last) series.Append(last);
        entry.ClosedThrough = through;
    }

    /// <summary>Drops every series built from <paramref name="source"/> (dataset or file changed).</summary>
    internal void Invalidate(string source)
    {
        foreach (var key in _entries.Keys.Where(key => key.Source == source).ToArray()) _entries.Remove(key);
    }

    /// <summary>Drops the series whose timeframe is no longer used by any consumer.</summary>
    internal void Retain(IEnumerable<int> secondsInUse)
    {
        var used = secondsInUse.ToHashSet();
        foreach (var key in _entries.Keys.Where(key => !used.Contains(key.Seconds)).ToArray()) _entries.Remove(key);
    }

    internal void Clear() => _entries.Clear();
}
