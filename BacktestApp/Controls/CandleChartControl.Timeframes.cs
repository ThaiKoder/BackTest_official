using BacktestApp.Indicators;
using BacktestApp.Timeframes;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

// Indicators with a fixed timeframe are computed on series built from the dataset's base
// data (shared by TimeframeSeriesCache), independently of the timeframe displayed and of
// the display window. Their range is the date range of the loaded file (which does not
// depend on the displayed timeframe) up to the Replay cursor, so an occurrence appears
// only once its bar has closed under the cursor.
public sealed partial class CandleChartControl
{
    private sealed class FixedTimeframe(int seconds)
    {
        internal readonly int Seconds = seconds;
        internal readonly HashSet<Guid> Definitions = [];
        internal PatternRectangleSession? Session;
        internal TimeframeSeries? Series;
        internal string? Error;
    }

    private readonly TimeframeSeriesCache _timeframeSeries = new();
    private readonly Dictionary<int, FixedTimeframe> _fixedTimeframes = [];
    private readonly Dictionary<IGraphIndicator, int> _indicatorTimeframes = new(ReferenceEqualityComparer.Instance);
    private ReplayTimelineBaseSource? _baseSource;
    // Identity of the last base data: reopening the same dataset (after a change of the
    // displayed timeframe, which releases every file) keeps the series already built.
    private string? _baseSourceKey;

    /// <summary>Interval of the dataset's base series, or null before a dataset is configured.</summary>
    internal int? BaseIntervalSeconds => _baseSource?.BaseSeconds;

    /// <summary>Timeframe currently displayed, in seconds.</summary>
    internal int ChartTimeframeSeconds => GetActiveCandleDurationSeconds();

    internal TimeframeSeriesCache Test_TimeframeSeries => _timeframeSeries;

    private void ConfigureBaseSource(string directory, string slug, int seconds)
    {
        string source = Path.GetFullPath(directory) + "|" + slug;
        if (_baseSource?.Source == source) return;
        _baseSource?.Dispose();
        _baseSource = null;
        if (_baseSourceKey != source)
        {
            _timeframeSeries.Clear();
            foreach (var item in _fixedTimeframes.Values) { item.Session = null; item.Series = null; }
        }
        _baseSourceKey = source;
        try { _baseSource = new ReplayTimelineBaseSource(directory, slug, seconds); }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            DebugMessage.Write($"Base series unavailable: {ex.Message}");
        }
        SyncFixedTimeframes();
        InvalidateVisual();
    }

    private void ReleaseBaseSource()
    {
        _baseSource?.Dispose();
        _baseSource = null;
    }

    /// <summary>Business range of the fixed series: the loaded file's dates, cut at the Replay cursor.</summary>
    private (long Origin, long Through)? FixedRange()
    {
        if (_baseSource == null || _uiFileIndex == null || _loadedRectangleFile < 0 ||
            _loadedRectangleFile >= _uiFileIndex.Count || !_baseSource.TryGetBounds(out _, out long last))
            return null;
        var (startYmd, endYmd) = _uiFileIndex.Read(_loadedRectangleFile);
        static long Day(uint ymd) => new DateTimeOffset((int)(ymd / 10_000), (int)(ymd / 100 % 100), (int)(ymd % 100), 0, 0, 0,
            TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        long origin = Day(startYmd);
        long through = Math.Min(Day(endYmd) + 86_400L * MarketDataFormat.NanosecondsPerSecond - 1, last);
        if (_replayState.VisibleThroughTimestampNs is long cutoff) through = Math.Min(through, cutoff);
        return through < origin ? null : (origin, through);
    }

    /// <summary>
    /// Closed bars of <paramref name="seconds"/> available under the Replay cursor, shared
    /// with every other consumer of that timeframe. Throws when the timeframe cannot be built.
    /// </summary>
    internal TimeframeSeries? FixedSeries(int seconds)
    {
        if (FixedRange() is not var (origin, through) || _baseSource == null) return null;
        return _timeframeSeries.Get(_baseSource, seconds, origin, through);
    }

    internal PatternRectangleRuntime ApplyRectangles(PatternDocument document, int? timeframeSeconds)
    {
        if (timeframeSeconds is not int seconds) return ApplyRectangles(document);
        var id = document.Sequence.Id;
        _rectangleDocuments[id] = document;
        if (!_fixedTimeframes.TryGetValue(seconds, out var fixedTimeframe))
            _fixedTimeframes[seconds] = fixedTimeframe = new FixedTimeframe(seconds);
        fixedTimeframe.Definitions.Add(id);
        var runtime = fixedTimeframe.Session?.Configure(document);
        SyncFixed(fixedTimeframe);
        runtime ??= fixedTimeframe.Session?.Patterns.GetValueOrDefault(id);
        ReleaseUnusedStyles();
        InvalidateVisual();
        // Without data yet, an unattached runtime validates the document like the chart path does.
        return runtime ?? new PatternRectangleSession(TimeframeCatalog.Nanoseconds(seconds)).Configure(document);
    }

    /// <summary>Stops computing a definition in one timeframe (other timeframes keep it).</summary>
    internal void ReleaseRectangles(Guid id, int? timeframeSeconds)
    {
        if (timeframeSeconds is int seconds)
        {
            if (_fixedTimeframes.TryGetValue(seconds, out var item))
            {
                item.Definitions.Remove(id);
                item.Session?.Patterns.Remove(id);
                if (item.Definitions.Count == 0) _fixedTimeframes.Remove(seconds);
            }
            RetainSeries();
        }
        else
        {
            _chartRectangleIds.Remove(id);
            _rectangleSession?.Patterns.Remove(id);
            if (_chartRectangleIds.Count == 0) _rectangleSession = null;
        }
        if (!_chartRectangleIds.Contains(id) && !IsUsedByFixedTimeframe(id)) _rectangleDocuments.Remove(id);
        ReleaseUnusedStyles();
        InvalidateVisual();
    }

    private void RemoveFixedRectangles(Guid id)
    {
        foreach (var seconds in _fixedTimeframes.Where(pair => pair.Value.Definitions.Contains(id)).Select(pair => pair.Key).ToArray())
            ReleaseRectangles(id, seconds);
    }

    private bool IsUsedByFixedTimeframe(Guid id) => _fixedTimeframes.Values.Any(item => item.Definitions.Contains(id));

    private void SyncFixedTimeframes()
    {
        foreach (var item in _fixedTimeframes.Values) SyncFixed(item);
        RetainSeries();
    }

    /// <summary>Forgets the series no consumer uses; the base series of the strategy engine is always kept.</summary>
    private void RetainSeries() => _timeframeSeries.Retain(_fixedTimeframes.Keys.Concat(_indicatorTimeframes.Values)
        .Append(_baseSource?.BaseSeconds ?? 0));

    /// <summary>
    /// Closed bars of the dataset's base series over the loaded contract file, up to the
    /// last one closed under the Replay cursor (the whole file without replay): the input
    /// of the strategy engine, whatever timeframe the chart displays. The list is shared
    /// and extended or truncated as the cursor moves; copy it before using it on another
    /// thread. Null when the base data cannot be read.
    /// </summary>
    internal IReadOnlyList<PriceActionCandle>? CaptureClosedBaseHistory()
    {
        if (_baseSource?.BaseSeconds is not int seconds) return null;
        try { return FixedSeries(seconds)?.Bars; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException)
        {
            DebugMessage.Write($"Base series unavailable for the strategy: {ex.Message}");
            return null;
        }
    }

    private void SyncFixed(FixedTimeframe item)
    {
        TimeframeSeries? series;
        try
        {
            series = FixedSeries(item.Seconds);
            item.Error = null;
        }
        catch (InvalidOperationException ex)
        {
            item.Error = ex.Message;
            item.Session = null;
            item.Series = null;
            return;
        }
        // No range yet (files being reopened): the series and detections already built are kept.
        if (series == null) return;
        if (!ReferenceEquals(series, item.Series) || item.Session == null)
        {
            // Another file or dataset: the detections of the previous series are not mixed in.
            item.Series = series;
            item.Session = new PatternRectangleSession(series.DurationNanoseconds);
            foreach (var id in item.Definitions)
                if (_rectangleDocuments.TryGetValue(id, out var document)) item.Session.Configure(document);
        }
        try { item.Session.Sync(0, series.Count, i => series.Bars[i], false); }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException)
        {
            item.Error = ex.Message;
            item.Session = null;
        }
    }

    /// <summary>Name of a definition known to the chart, or null.</summary>
    internal string? RectangleName(Guid id) => _rectangleDocuments.TryGetValue(id, out var document)
        ? string.IsNullOrWhiteSpace(document.Name) ? "Sans nom" : document.Name : null;

    /// <summary>Session computing <paramref name="seconds"/>, its error when it cannot be built.</summary>
    internal (PatternRectangleSession? Session, string? Error) FixedSession(int seconds) =>
        _fixedTimeframes.TryGetValue(seconds, out var item) ? (item.Session, item.Error) : (null, null);

    /// <summary>Calculation timeframe of a standard indicator: null follows the chart.</summary>
    internal void SetGraphIndicatorTimeframe(IGraphIndicator indicator, int? seconds)
    {
        if (seconds is int value) _indicatorTimeframes[indicator] = value;
        else _indicatorTimeframes.Remove(indicator);
        RebuildIndicatorsFromRing();
        InvalidateVisual();
    }

    internal int? GraphIndicatorTimeframe(IGraphIndicator indicator) =>
        _indicatorTimeframes.TryGetValue(indicator, out int seconds) ? seconds : null;

    private bool FollowsChart(IGraphIndicator indicator) => !_indicatorTimeframes.ContainsKey(indicator);

    // Standard indicators with a fixed timeframe receive the closed bars of their own series.
    private void FeedFixedIndicators()
    {
        foreach (var group in _indicators.Where(i => !FollowsChart(i)).GroupBy(i => _indicatorTimeframes[i]))
        {
            TimeframeSeries? series;
            try { series = FixedSeries(group.Key); }
            catch (InvalidOperationException ex)
            {
                DebugMessage.Write(ex.Message);
                continue;
            }
            if (series == null) continue;
            const decimal scale = MarketDataFormat.FixedPointScale;
            foreach (var bar in series.Bars)
            foreach (var indicator in group)
                indicator.OnCandle(bar.TimestampNanoseconds, Fixed(bar.Open), Fixed(bar.High), Fixed(bar.Low), Fixed(bar.Close),
                    (uint)Math.Min(bar.Volume, uint.MaxValue), 0, PriceScale);

            static long Fixed(decimal price) => checked((long)decimal.Round(price * scale));
        }
    }
}
