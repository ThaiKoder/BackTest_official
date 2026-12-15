using BacktestApp.Timeframes;
using MarketData.Core.PriceAction;

namespace TestUnit_DatasetTool.BackTestApp.Timeframes;

/// <summary>In-memory base series used by the timeframe tests.</summary>
internal sealed class ListBaseSource(string source, int baseSeconds, IReadOnlyList<PriceActionCandle> bars) : ITimeframeBaseSource
{
    public string Source { get; } = source;
    public int BaseSeconds { get; } = baseSeconds;
    public int Reads { get; private set; }

    public IEnumerable<PriceActionCandle> Read(long fromNanoseconds, long throughNanoseconds)
    {
        Reads++;
        long duration = BaseSeconds * 1_000_000_000L;
        return bars.Where(b => b.TimestampNanoseconds >= fromNanoseconds && b.TimestampNanoseconds + duration - 1 <= throughNanoseconds).ToArray();
    }
}

public sealed class TimeframeSeriesTests
{
    internal const long Minute = 60_000_000_000L;
    // Monday 2026-03-09 10:00 UTC.
    internal static readonly long T0 = new DateTimeOffset(2026, 3, 9, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;

    /// <summary>One-minute bars from <paramref name="firstMinute"/> (minutes after T0); price = 100 + minute.</summary>
    internal static PriceActionCandle[] Minutes(int firstMinute, int count, Func<int, bool>? skip = null) =>
        Enumerable.Range(firstMinute, count).Where(m => skip?.Invoke(m) != true)
            .Select(m => new PriceActionCandle(T0 + m * Minute, 100 + m, 100.5m + m, 99.5m + m, 100.25m + m, m + 1)).ToArray();

    [Fact]
    public void CatalogUsesShortLabelsAndRefusesFinerOrCalendarTimeframes()
    {
        Assert.Equal("S15", TimeframeCatalog.Label(15));
        Assert.Equal("M15", TimeframeCatalog.Label(900));
        Assert.Equal("H4", TimeframeCatalog.Label(14_400));
        Assert.Equal("D1", TimeframeCatalog.Label(86_400));
        Assert.True(TimeframeCatalog.TryParse("M15", out int m15) && m15 == 900);
        Assert.True(TimeframeCatalog.TryParse("15m", out int slug) && slug == 900);

        Assert.True(TimeframeCatalog.Availability(900, 60).IsAvailable);
        var finer = TimeframeCatalog.Availability(15, 60);
        Assert.False(finer.IsAvailable);
        Assert.Contains("Plus fin", finer.Reason);
        Assert.False(TimeframeCatalog.Availability(90, 60).IsAvailable);
        Assert.False(TimeframeCatalog.Availability(60, null).IsAvailable);
        // With second data, S15 becomes available.
        Assert.True(TimeframeCatalog.Availability(15, 1).IsAvailable);

        var choices = TimeframeCatalog.Choices(60);
        Assert.Contains(choices, c => c.Label == "W1" && !c.Availability.IsAvailable);
        Assert.Contains(choices, c => c.Label == "MN1" && !c.Availability.IsAvailable);
        Assert.All(choices.Where(c => c.Seconds < 60), c => Assert.False(c.Availability.IsAvailable));
    }

    [Fact]
    public void AggregationFollowsOhlcvRules()
    {
        var aggregator = new CandleAggregator(5 * Minute);
        var closed = Minutes(0, 6).Select(aggregator.Add).OfType<PriceActionCandle>().ToArray();

        var m5 = Assert.Single(closed);
        Assert.Equal(T0, m5.TimestampNanoseconds);
        Assert.Equal(100m, m5.Open);
        Assert.Equal(104.5m, m5.High);
        Assert.Equal(99.5m, m5.Low);
        Assert.Equal(104.25m, m5.Close);
        Assert.Equal(1 + 2 + 3 + 4 + 5, m5.Volume);
        Assert.True(m5.IsClosed);
        Assert.False(aggregator.Forming!.Value.IsClosed);
        Assert.Equal(T0 + 5 * Minute, aggregator.Forming.Value.TimestampNanoseconds);
    }

    [Fact]
    public void BucketsAreAlignedOnUtcNotOnTheFirstBar()
    {
        var source = new ListBaseSource("A", 60, Minutes(7, 40));
        var series = new TimeframeSeriesCache().Get(source, 900, T0 + 7 * Minute, T0 + 47 * Minute - 1);

        Assert.Equal([T0, T0 + 15 * Minute, T0 + 30 * Minute], series.Bars.Select(b => b.TimestampNanoseconds));
        // The first bucket only holds what exists from 10:07; the bucket 10:45 is not complete at 10:46:59.
        Assert.Equal(107m, series.Bars[0].Open);
    }

    [Fact]
    public void FormingAndIncompleteBucketsNeverEnterTheSeries()
    {
        var source = new ListBaseSource("A", 60, Minutes(0, 30));
        var cache = new TimeframeSeriesCache();

        // At 10:14:59.999 the bucket 10:00 closes exactly; at 10:14:00 it is still forming.
        Assert.Empty(cache.Get(source, 900, T0, T0 + 14 * Minute).Bars);
        Assert.Single(cache.Get(source, 900, T0, T0 + 15 * Minute - 1).Bars);
        // The data stops at 10:29:59.999: bucket 10:15 complete, nothing after.
        Assert.Equal(2, cache.Get(source, 900, T0, T0 + 30 * Minute - 1).Count);
        Assert.Equal(2, cache.Get(source, 900, T0, T0 + 40 * Minute).Count);
    }

    [Fact]
    public void MissingBaseBarsAreNotInventedAndAGapClosesTheBucketAtItsEnd()
    {
        // No trade between 10:12 and 10:20; nothing at all between 10:30 and 11:00 (market closed).
        var bars = Minutes(0, 75, m => m is >= 12 and < 20 or >= 30 and < 60);
        var series = new TimeframeSeriesCache().Get(new ListBaseSource("A", 60, bars), 900, T0, T0 + 75 * Minute - 1);

        Assert.Equal([T0, T0 + 15 * Minute, T0 + 60 * Minute], series.Bars.Select(b => b.TimestampNanoseconds));
        Assert.Equal(111.25m, series.Bars[0].Close); // last observed bar 10:11
        Assert.Equal(120m, series.Bars[1].Open);     // first observed bar 10:20
        Assert.DoesNotContain(series.Bars, b => b.TimestampNanoseconds == T0 + 30 * Minute);
    }

    [Fact]
    public void ClosedCountNeverExposesABarBeforeItsClose()
    {
        var series = new TimeframeSeriesCache().Get(new ListBaseSource("A", 60, Minutes(0, 60)), 900, T0, T0 + 60 * Minute - 1);

        Assert.Equal(4, series.Count);
        Assert.Equal(0, series.ClosedCountAt(T0 + 15 * Minute - 2));
        Assert.Equal(1, series.ClosedCountAt(T0 + 15 * Minute - 1));
        Assert.Equal(1, series.ClosedCountAt(T0 + 29 * Minute));
        Assert.Equal(4, series.ClosedCountAt(long.MaxValue));
    }

    [Fact]
    public void CompatibleConsumersShareOneSeriesAndIncompatibleOnesDoNot()
    {
        var source = new ListBaseSource("A", 60, Minutes(0, 120));
        var cache = new TimeframeSeriesCache();
        long through = T0 + 60 * Minute - 1;

        var first = cache.Get(source, 900, T0, through);
        int reads = source.Reads;
        for (int i = 0; i < 10; i++) Assert.Same(first, cache.Get(source, 900, T0, through));
        Assert.Equal(reads, source.Reads);

        Assert.NotSame(first, cache.Get(new ListBaseSource("B", 60, Minutes(0, 120)), 900, T0, through));
        Assert.NotSame(first, cache.Get(source, 900, T0 + 30 * Minute, through));
        Assert.NotSame(first, cache.Get(source, 300, T0, through));
        Assert.Equal(4, cache.Count);

        cache.Invalidate("B");
        cache.Retain([900]);
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void ExtensionIsIncrementalAndAStepBackRebuildsTheSameBars()
    {
        var source = new ListBaseSource("A", 60, Minutes(0, 180));
        var reference = new TimeframeSeriesCache().Get(source, 900, T0, T0 + 180 * Minute - 1).Bars.ToArray();
        var cache = new TimeframeSeriesCache();

        TimeframeSeries series = null!;
        for (int minute = 1; minute <= 180; minute++) series = cache.Get(source, 900, T0, T0 + minute * Minute - 1);
        Assert.Equal(reference, series.Bars);

        cache.Get(source, 900, T0, T0 + 50 * Minute);
        Assert.Equal(3, series.Count);
        cache.Get(source, 900, T0, T0 + 180 * Minute - 1);
        Assert.Equal(reference, series.Bars);
    }

    [Fact]
    public void DailyBucketsFollowUtcDaysAcrossADaylightSavingChange()
    {
        // 2026-03-08 is the US daylight saving change: UTC days stay 24 hours long.
        long day = 86_400_000_000_000L;
        long start = new DateTimeOffset(2026, 3, 7, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        var hours = Enumerable.Range(0, 72).Select(h => new PriceActionCandle(start + h * day / 24, h, h + 1, h - 1, h, 1)).ToArray();
        var series = new TimeframeSeriesCache().Get(new ListBaseSource("A", 3_600, hours), 86_400, start, start + 3 * day - 1);

        Assert.Equal([start, start + day, start + 2 * day], series.Bars.Select(b => b.TimestampNanoseconds));
        Assert.All(series.Bars, b => Assert.Equal(24, b.Volume));
    }

    [Fact]
    public void AnUnavailableTimeframeIsRefusedInsteadOfReplaced()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new TimeframeSeriesCache().Get(new ListBaseSource("A", 60, Minutes(0, 10)), 15, T0, T0 + 10 * Minute));
        Assert.Contains("S15 indisponible", error.Message);
    }
}
