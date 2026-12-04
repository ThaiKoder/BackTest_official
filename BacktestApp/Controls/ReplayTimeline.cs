using MarketData.Core;
using System;
using System.IO;

namespace BacktestApp.Controls;

/// <summary>
/// Reads the finest local OHLCV timeline used to build candles that are still
/// forming while historical replay advances with an independent step.
/// </summary>
internal sealed class ReplayTimeline : IDisposable
{
    private readonly CandleChartControl.FileIndex _files = new();
    private readonly CandleChartControl.CandleIndex _candles = new();
    private string _directory = string.Empty;
    private string _timeframeSlug = string.Empty;
    private int _sourceIntervalSeconds;
    private int _openFileIndex = -1;
    private bool _hasBounds;
    private long _firstTimestampNs;
    private long _lastTimestampNs;

    public bool IsConfigured => _sourceIntervalSeconds > 0 && _files.Count > 0;
    public int SourceIntervalSeconds => _sourceIntervalSeconds;

    public void Configure(
        string directory,
        string timeframeSlug,
        int sourceIntervalSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeframeSlug);
        if (sourceIntervalSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceIntervalSeconds));

        string fullDirectory = Path.GetFullPath(directory);
        string indexPath = Path.Combine(fullDirectory, "_index.bin");
        if (!File.Exists(indexPath))
            throw new FileNotFoundException("Replay index not found.", indexPath);

        _candles.Dispose();
        _openFileIndex = -1;
        _files.Load(indexPath);
        _directory = fullDirectory;
        _timeframeSlug = timeframeSlug;
        _sourceIntervalSeconds = sourceIntervalSeconds;
        CacheBounds();
    }

    public bool TryGetBounds(out long firstTimestampNs, out long lastTimestampNs)
    {
        firstTimestampNs = _firstTimestampNs;
        lastTimestampNs = _lastTimestampNs;
        return _hasBounds;
    }

    private void CacheBounds()
    {
        _hasBounds = false;
        _firstTimestampNs = 0;
        _lastTimestampNs = 0;
        if (!IsConfigured)
            return;

        CandleChartControl.CandleIndex.CandleItem? first = null;
        for (int fileIndex = 0; fileIndex < _files.Count && first is null; fileIndex++)
        {
            OpenFile(fileIndex);
            if (_candles.Count > 0)
                first = _candles.Read(0);
        }

        CandleChartControl.CandleIndex.CandleItem? last = null;
        for (int fileIndex = checked((int)_files.Count) - 1;
             fileIndex >= 0 && last is null;
             fileIndex--)
        {
            OpenFile(fileIndex);
            if (_candles.Count > 0)
                last = _candles.Read(_candles.Count - 1);
        }

        if (first is null || last is null)
            return;

        _firstTimestampNs = first.Ts;
        _lastTimestampNs = checked(
            last.Ts +
            (long)_sourceIntervalSeconds * MarketDataFormat.NanosecondsPerSecond -
            1);
        _hasBounds = true;
    }

    public bool TryAggregate(
        long startTimestampNs,
        long visibleThroughTimestampNs,
        out CandleChartControl.CandleIndex.CandleItem candle)
    {
        candle = new CandleChartControl.CandleIndex.CandleItem(
            -1, 0, 0, 0, 0, 0, 0, 0);
        if (!IsConfigured || visibleThroughTimestampNs < startTimestampNs)
            return false;

        int firstFileIndex = FindFileIndex(startTimestampNs);
        if (firstFileIndex < 0)
            return false;

        bool hasValue = false;
        long timestamp = 0;
        long open = 0;
        long high = long.MinValue;
        long low = long.MaxValue;
        long close = 0;
        ulong volume = 0;
        byte symbol = 0;

        for (int fileIndex = firstFileIndex; fileIndex < _files.Count; fileIndex++)
        {
            OpenFile(fileIndex);
            int candleIndex = _candles.FindFirstAtOrAfterTimestamp(startTimestampNs);
            if (candleIndex < 0)
                continue;

            for (long index = candleIndex; index < _candles.Count; index++)
            {
                CandleChartControl.CandleIndex.CandleItem item = _candles.Read(index);
                if (item.Ts > visibleThroughTimestampNs)
                {
                    return TryBuildAggregate(
                        hasValue,
                        timestamp,
                        open,
                        high,
                        low,
                        close,
                        volume,
                        symbol,
                        out candle);
                }

                if (!hasValue)
                {
                    timestamp = startTimestampNs;
                    open = item.O;
                    symbol = item.Sym;
                    hasValue = true;
                }

                high = Math.Max(high, item.H);
                low = Math.Min(low, item.L);
                close = item.C;
                volume += item.V;
            }
        }

        return TryBuildAggregate(
            hasValue,
            timestamp,
            open,
            high,
            low,
            close,
            volume,
            symbol,
            out candle);
    }

    public int ForEachAggregate(
        long startTimestampNs,
        long endTimestampNs,
        int aggregateSeconds,
        Action<CandleChartControl.CandleIndex.CandleItem> visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!IsConfigured ||
            aggregateSeconds <= 0 ||
            endTimestampNs < startTimestampNs)
        {
            return 0;
        }

        int firstFileIndex = FindFileIndex(startTimestampNs);
        if (firstFileIndex < 0)
            return 0;

        long intervalNanoseconds = checked(
            (long)aggregateSeconds * MarketDataFormat.NanosecondsPerSecond);
        long intervalRemainder = startTimestampNs % intervalNanoseconds;
        if (intervalRemainder < 0)
            intervalRemainder += intervalNanoseconds;
        long intervalStart = checked(startTimestampNs - intervalRemainder);
        long intervalEnd = Math.Min(
            endTimestampNs,
            checked(intervalStart + intervalNanoseconds - 1));
        bool hasValue = false;
        long open = 0;
        long high = long.MinValue;
        long low = long.MaxValue;
        long close = 0;
        ulong volume = 0;
        byte symbol = 0;
        int emitted = 0;

        void EmitCurrent()
        {
            if (!TryBuildAggregate(
                    hasValue,
                    intervalStart,
                    open,
                    high,
                    low,
                    close,
                    volume,
                    symbol,
                    out CandleChartControl.CandleIndex.CandleItem aggregate))
            {
                return;
            }

            visitor(aggregate);
            emitted++;
        }

        void ResetCurrent()
        {
            hasValue = false;
            open = 0;
            high = long.MinValue;
            low = long.MaxValue;
            close = 0;
            volume = 0;
            symbol = 0;
        }

        for (int fileIndex = firstFileIndex; fileIndex < _files.Count; fileIndex++)
        {
            OpenFile(fileIndex);
            int candleIndex = _candles.FindFirstAtOrAfterTimestamp(startTimestampNs);
            if (candleIndex < 0)
                continue;

            for (long index = candleIndex; index < _candles.Count; index++)
            {
                CandleChartControl.CandleIndex.CandleItem item = _candles.Read(index);
                if (item.Ts > endTimestampNs)
                {
                    EmitCurrent();
                    return emitted;
                }

                while (item.Ts > intervalEnd)
                {
                    EmitCurrent();
                    ResetCurrent();
                    intervalStart = checked(intervalEnd + 1);
                    intervalEnd = Math.Min(
                        endTimestampNs,
                        checked(intervalStart + intervalNanoseconds - 1));
                }

                if (!hasValue)
                {
                    open = item.O;
                    symbol = item.Sym;
                    hasValue = true;
                }

                high = Math.Max(high, item.H);
                low = Math.Min(low, item.L);
                close = item.C;
                volume += item.V;
            }
        }

        EmitCurrent();
        return emitted;
    }

    private static bool TryBuildAggregate(
        bool hasValue,
        long timestamp,
        long open,
        long high,
        long low,
        long close,
        ulong volume,
        byte symbol,
        out CandleChartControl.CandleIndex.CandleItem candle)
    {
        if (!hasValue)
        {
            candle = new CandleChartControl.CandleIndex.CandleItem(
                -1, 0, 0, 0, 0, 0, 0, 0);
            return false;
        }

        candle = new CandleChartControl.CandleIndex.CandleItem(
            -1,
            timestamp,
            open,
            high,
            low,
            close,
            (uint)Math.Min(volume, uint.MaxValue),
            symbol);
        return true;
    }

    private int FindFileIndex(long timestampNs)
    {
        DateTimeOffset timestamp;
        try
        {
            timestamp = DateTimeOffset.FromUnixTimeSeconds(
                timestampNs / MarketDataFormat.NanosecondsPerSecond);
        }
        catch (ArgumentOutOfRangeException)
        {
            return -1;
        }

        uint ymd = checked((uint)(
            timestamp.Year * 10_000 + timestamp.Month * 100 + timestamp.Day));
        int low = 0;
        int high = checked((int)_files.Count);
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            var (startYmd, _) = _files.Read(middle);
            if (startYmd <= ymd)
                low = middle + 1;
            else
                high = middle;
        }

        int candidate = Math.Max(0, low - 1);
        var (start, end) = _files.Read(candidate);
        return ymd >= start && ymd <= end ? candidate : -1;
    }

    private void OpenFile(int fileIndex)
    {
        if (_openFileIndex == fileIndex)
            return;

        var (startYmd, endYmd) = _files.Read(fileIndex);
        string path = Path.Combine(
            _directory,
            $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-{_timeframeSlug}.bin");
        _candles.Load(path);
        _openFileIndex = fileIndex;
    }

    public void Dispose()
    {
        _candles.Dispose();
        _files.Dispose();
        _openFileIndex = -1;
        _sourceIntervalSeconds = 0;
        _hasBounds = false;
        _firstTimestampNs = 0;
        _lastTimestampNs = 0;
    }
}
