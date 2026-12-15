using BacktestApp.Timeframes;
using MarketData.Core.PriceAction;
using static TestUnit_DatasetTool.BackTestApp.Timeframes.TimeframeSeriesTests;

namespace TestUnit_DatasetTool.BackTestApp.Timeframes;

public sealed class TimeframeClockTests
{
    private static List<(long Instant, TimeframeEvent Event)> Drive(TimeframeClock clock, IEnumerable<PriceActionCandle> bars)
    {
        var log = new List<(long, TimeframeEvent)>();
        foreach (var bar in bars)
        {
            foreach (var e in clock.Open(bar)) log.Add((clock.Now, e));
            foreach (var e in clock.Close()) log.Add((clock.Now, e));
        }
        return log;
    }

    private static string Describe(TimeframeEvent e) => $"{e.Kind} {TimeframeCatalog.Label(e.Seconds)}";

    [Fact]
    public void SimultaneousEventsFollowADeterministicOrder()
    {
        // The order of declaration must not matter.
        var a = Drive(new TimeframeClock(60, [900, 60, 300]), Minutes(0, 16));
        var b = Drive(new TimeframeClock(60, [300, 900]), Minutes(0, 16));
        Assert.Equal(a.Select(x => x.Event), b.Select(x => x.Event));

        long close1445 = T0 + 15 * Minute - 1;
        Assert.Equal(["Close M1", "Close M5", "Close M15"],
            a.Where(x => x.Instant == close1445).Select(x => Describe(x.Event)));
        Assert.Equal(["Open M1", "Open M5", "Open M15"],
            a.Where(x => x.Instant == T0 + 15 * Minute).Select(x => Describe(x.Event)));
    }

    [Fact]
    public void AHigherBarIsNeitherClosedNorReadableBeforeItsEnd()
    {
        var clock = new TimeframeClock(60, [900]);
        var bars = Minutes(0, 45);
        // Up to 10:40 (bar 10:39 closed): the bucket 10:30–10:45 is still forming.
        var log = Drive(clock, bars.Take(40));
        Assert.DoesNotContain(log, x => x.Event.Kind == TimeframeEventKind.Close && x.Event.Seconds == 900 &&
            x.Event.Bar.TimestampNanoseconds == T0 + 30 * Minute);
        var series = clock.Series(900);
        Assert.Equal(2, series.ClosedCountAt(clock.Now));
        var forming = clock.Forming(900)!.Value;
        Assert.False(forming.IsClosed);
        Assert.Equal(T0 + 30 * Minute, forming.TimestampNanoseconds);
        Assert.Equal(139.25m, forming.Close);        // last observed close (10:39), not the final 10:44 one
        Assert.Equal(139.5m, forming.High);

        // At the opening of 10:44 only its open is observed.
        clock.Open(bars[40]);
        Assert.Equal(140m, clock.Forming(900)!.Value.Close);
        clock.Close();
        var rest = Drive(clock, bars.Skip(41));
        var close = Assert.Single(rest, x => x.Event.Kind == TimeframeEventKind.Close && x.Event.Seconds == 900);
        Assert.Equal(T0 + 45 * Minute - 1, close.Instant);
        Assert.Equal(144.25m, close.Event.Bar.Close);
    }

    [Fact]
    public void AnOpeningExposesOnlyTheOpenPrice()
    {
        var clock = new TimeframeClock(60, [900]);
        var events = clock.Open(Minutes(15, 1)[0]);
        var open = Assert.Single(events, e => e.Seconds == 900);
        Assert.Equal(TimeframeEventKind.Open, open.Kind);
        Assert.False(open.Bar.IsClosed);
        Assert.Equal(115m, open.Bar.Open);
        Assert.Equal(open.Bar.Open, open.Bar.High);
        Assert.Equal(open.Bar.Open, open.Bar.Close);
    }

    [Fact]
    public void ABucketWithoutItsLastBaseBarClosesAtTheNextInstantNotBefore()
    {
        // 10:14 is missing; the next bar is 10:20.
        var bars = Minutes(0, 21, m => m is >= 14 and < 20);
        var log = Drive(new TimeframeClock(60, [900]), bars);
        var close = Assert.Single(log, x => x.Event.Kind == TimeframeEventKind.Close && x.Event.Seconds == 900);
        Assert.Equal(T0 + 20 * Minute, close.Instant);           // opening of 10:20
        Assert.True(close.Instant >= T0 + 15 * Minute - 1);       // never before the end of the bucket
        // The close is reported before the opening of the next bucket at the same instant.
        var atInstant = log.Where(x => x.Instant == close.Instant && x.Event.Seconds == 900).Select(x => x.Event.Kind).ToArray();
        Assert.Equal([TimeframeEventKind.Close, TimeframeEventKind.Open], atInstant);
    }

    [Fact]
    public void LowerTimeframeEventsAreNotSkippedAndHigherOnesAreNotRepeated()
    {
        var log = Drive(new TimeframeClock(60, [60, 3_600]), Minutes(0, 120));
        Assert.Equal(120, log.Count(x => x.Event.Kind == TimeframeEventKind.Close && x.Event.Seconds == 60));
        Assert.Equal(2, log.Count(x => x.Event.Kind == TimeframeEventKind.Close && x.Event.Seconds == 3_600));
        Assert.Equal(2, log.Count(x => x.Event.Kind == TimeframeEventKind.Open && x.Event.Seconds == 3_600));
    }

    [Fact]
    public void RewindRestoresTheStateAndReplaysTheSameEventsOnce()
    {
        var bars = Minutes(0, 90, m => m == 44);
        var reference = new TimeframeClock(60, [300, 900]);
        var expected = Drive(reference, bars);

        var clock = new TimeframeClock(60, [300, 900]);
        Drive(clock, bars.Take(70));
        clock.Rewind(37);
        Assert.Equal(2, clock.Series(900).Count);
        Assert.Equal(clock.BaseBars[^1].TimestampNanoseconds + Minute - 1, clock.Now);
        var replayed = Drive(clock, bars.Skip(37));

        Assert.Equal(expected.SkipWhile(x => x.Instant <= T0 + 37 * Minute - 1), replayed);
        Assert.Equal(reference.Series(900).Bars, clock.Series(900).Bars);
        Assert.Equal(reference.Series(300).Bars, clock.Series(300).Bars);
    }

    [Fact]
    public void UnavailableOrDisorderedInputIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => new TimeframeClock(60, [15]));
        var clock = new TimeframeClock(60, [300]);
        var bars = Minutes(0, 2);
        clock.Open(bars[1]);
        Assert.Throws<InvalidOperationException>(() => clock.Open(bars[0]));
        clock.Close();
        Assert.Throws<InvalidDataException>(() => clock.Open(bars[0]));
    }
}
