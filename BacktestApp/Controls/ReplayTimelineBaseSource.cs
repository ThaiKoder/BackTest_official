using BacktestApp.Timeframes;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;

namespace BacktestApp.Controls;

/// <summary>
/// Base series of a dataset read with the existing <see cref="ReplayTimeline"/> (the
/// same reader as the Replay's forming candle), independently of the timeframe shown
/// by the chart. Feeds <see cref="TimeframeSeriesCache"/>.
/// </summary>
internal sealed class ReplayTimelineBaseSource : ITimeframeBaseSource, IDisposable
{
    private readonly ReplayTimeline _timeline = new();

    internal ReplayTimelineBaseSource(string baseDirectory, string baseSlug, int baseSeconds)
    {
        _timeline.Configure(baseDirectory, baseSlug, baseSeconds);
        Source = Path.GetFullPath(baseDirectory) + "|" + baseSlug;
        BaseSeconds = baseSeconds;
    }

    public string Source { get; }
    public int BaseSeconds { get; }

    internal bool TryGetBounds(out long first, out long last) => _timeline.TryGetBounds(out first, out last);

    public IEnumerable<PriceActionCandle> Read(long fromNanoseconds, long throughNanoseconds)
    {
        var bars = new List<PriceActionCandle>();
        if (throughNanoseconds < fromNanoseconds) return bars;
        long duration = TimeframeCatalog.Nanoseconds(BaseSeconds);
        const decimal scale = MarketDataFormat.FixedPointScale;
        _timeline.ForEachAggregate(fromNanoseconds, throughNanoseconds, BaseSeconds, item =>
        {
            if (item.Ts < fromNanoseconds || item.Ts + duration - 1 > throughNanoseconds) return;
            bars.Add(new(item.Ts, item.O / scale, item.H / scale, item.L / scale, item.C / scale, item.V));
        });
        return bars;
    }

    public void Dispose() => _timeline.Dispose();
}
