using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class TemporalAggregationTests
{
    private const long Second = 1_000_000_000;
    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    [Fact]
    public void FixedPeriod_Aggregates_Ohlcv_And_Exposes_Only_Completed_Previous_Period()
    {
        var aggregator = new PeriodAggregator(new TemporalPeriodDefinition(
            TemporalPeriodKind.Fixed, TimeSpan.FromMinutes(1)));

        PeriodAggregationResult first = aggregator.Update(Candle(0, 100, 110, 90, 105, 10));
        PeriodAggregationResult evolving = aggregator.Update(Candle(30 * Second, 105, 120, 100, 115, 20));
        PeriodAggregationResult next = aggregator.Update(Candle(60 * Second, 115, 125, 110, 120, 30));

        Assert.Null(first.Previous);
        Assert.False(evolving.Current.IsComplete);
        Assert.Equal(100, evolving.Current.Open);
        Assert.Equal(120, evolving.Current.High);
        Assert.Equal(90, evolving.Current.Low);
        Assert.Equal(115, evolving.Current.Close);
        Assert.Equal(30, evolving.Current.Volume);
        Assert.Equal(2, evolving.Current.BarCount);
        Assert.Equal(30 * Second, evolving.ElapsedNanoseconds);
        Assert.True(next.Previous!.IsComplete);
        Assert.Equal(0, next.Previous.StartTimestampNanoseconds);
        Assert.Equal(60 * Second, next.Previous.EndTimestampNanoseconds);
    }

    [Theory]
    [InlineData("2026-03-08T12:00:00Z", 23)]
    [InlineData("2026-11-01T12:00:00Z", 25)]
    public void DailyPeriod_Uses_Local_Dst_Boundaries(string utcTimestamp, int expectedHours)
    {
        var aggregator = new PeriodAggregator(new TemporalPeriodDefinition(
            TemporalPeriodKind.Day,
            TimeSpan.Zero,
            "America/New_York"));

        PeriodAggregationResult result = aggregator.Update(Candle(
            Ns(DateTimeOffset.Parse(utcTimestamp)), 100, 101, 99, 100, 1));

        Assert.Equal(
            expectedHours * 60L * 60L * Second,
            result.Current.EndTimestampNanoseconds - result.Current.StartTimestampNanoseconds);
    }

    [Fact]
    public void PeriodAggregator_Retains_Configured_Number_Of_Previous_Periods()
    {
        var aggregator = new PeriodAggregator(
            new TemporalPeriodDefinition(TemporalPeriodKind.Fixed, TimeSpan.FromSeconds(1)),
            previousPeriodCount: 2);

        aggregator.Update(Candle(0, 1, 1, 1, 1, 1));
        aggregator.Update(Candle(Second, 2, 2, 2, 2, 1));
        PeriodAggregationResult result = aggregator.Update(Candle(2 * Second, 3, 3, 3, 3, 1));

        Assert.Equal([0L, Second],
            result.PreviousPeriods.Select(period => period.StartTimestampNanoseconds));
    }

    [Fact]
    public void OvernightSession_Uses_Trading_Start_Date_Across_Midnight()
    {
        var template = new SessionTemplate(
            "Overnight",
            new TimeOnly(22, 0),
            new TimeOnly(3, 0),
            [DayOfWeek.Monday],
            "UTC");
        var aggregator = new SessionAggregator(template, new WeekdayMarketCalendar());

        SessionAggregationResult start = aggregator.Update(Candle(
            Ns(new DateTimeOffset(2026, 12, 7, 22, 0, 0, TimeSpan.Zero)),
            100, 110, 90, 105, 1));
        SessionAggregationResult afterMidnight = aggregator.Update(Candle(
            Ns(new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero)),
            105, 120, 100, 115, 1));
        SessionAggregationResult ended = aggregator.Update(Candle(
            Ns(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero)),
            115, 116, 114, 115, 1));

        Assert.True(start.IsActive);
        Assert.True(afterMidnight.IsActive);
        Assert.Equal(new DateOnly(2026, 12, 7), afterMidnight.Schedule!.TradingDate);
        Assert.Equal(120, afterMidnight.Value!.High);
        Assert.False(ended.IsActive);
        Assert.True(ended.Value!.IsComplete);
        Assert.Equal(2, ended.Value.BarCount);
    }

    [Fact]
    public void Calendar_Handles_Holidays_And_Shortened_Sessions()
    {
        var holiday = new DateOnly(2026, 12, 25);
        var shortened = new DateOnly(2026, 12, 24);
        var calendar = new WeekdayMarketCalendar(
            holidays: [holiday],
            overrides: new Dictionary<DateOnly, MarketCalendarOverride>
            {
                [shortened] = new(false, End: new TimeOnly(13, 0))
            });
        var template = new SessionTemplate(
            "RTH",
            new TimeOnly(9, 30),
            new TimeOnly(16, 0),
            EveryDay,
            "America/New_York",
            MarketSessionKind.RegularTradingHours);

        Assert.Null(calendar.GetSchedule(holiday, template));
        MarketSessionSchedule schedule = Assert.IsType<MarketSessionSchedule>(
            calendar.GetSchedule(shortened, template));
        DateTimeOffset endUtc = DateTimeOffset.UnixEpoch.AddTicks(
            schedule.EndTimestampNanoseconds / 100);
        DateTimeOffset endLocal = TimeZoneInfo.ConvertTime(
            endUtc, MarketTimeZones.Resolve(template.TimeZoneId));
        Assert.Equal(new TimeOnly(13, 0), TimeOnly.FromDateTime(endLocal.DateTime));
    }

    [Fact]
    public void SessionSchedule_Uses_Dst_Offsets_Without_Fixed_Utc_Assumptions()
    {
        var calendar = new WeekdayMarketCalendar();
        var spring = new SessionTemplate(
            "DST spring",
            new TimeOnly(1, 30),
            new TimeOnly(3, 30),
            [DayOfWeek.Sunday],
            "America/New_York");
        var fall = new SessionTemplate(
            "DST fall",
            new TimeOnly(0, 30),
            new TimeOnly(2, 30),
            [DayOfWeek.Sunday],
            "America/New_York");

        MarketSessionSchedule springSchedule = calendar.GetSchedule(
            new DateOnly(2026, 3, 8), spring)!;
        MarketSessionSchedule fallSchedule = calendar.GetSchedule(
            new DateOnly(2026, 11, 1), fall)!;

        Assert.Equal(1 * 60L * 60L * Second,
            springSchedule.EndTimestampNanoseconds - springSchedule.StartTimestampNanoseconds);
        Assert.Equal(3 * 60L * 60L * Second,
            fallSchedule.EndTimestampNanoseconds - fallSchedule.StartTimestampNanoseconds);
    }

    [Fact]
    public void PeriodIndicator_Publishes_Current_And_Previous_Contracts()
    {
        var indicator = new PeriodIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["kind"] = TemporalPeriodKind.Fixed,
                ["duration"] = TimeSpan.FromMinutes(1),
                ["timeZoneId"] = "UTC",
                ["weeklyStart"] = DayOfWeek.Monday,
                ["previousPeriods"] = 1
            }));

        IndicatorResult first = indicator.Update(Context(0, 100));
        IndicatorResult next = indicator.Update(Context(60 * Second, 110));

        Assert.False(first.Outputs[PeriodOutputKeys.Previous].IsValid);
        PriceActionCandle previous = next.Outputs[PeriodOutputKeys.Previous]
            .Require<PriceActionCandle>(IndicatorValueType.Candle);
        Assert.True(previous.IsClosed);
        Assert.Equal(100, previous.Close);
        Assert.Equal(110m, next.Outputs[PeriodOutputKeys.Open]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void SessionIndicator_Publishes_Active_State_And_Last_Completed_Values()
    {
        var indicator = new SessionIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["name"] = "UTC test",
                ["start"] = new TimeOnly(9, 0),
                ["end"] = new TimeOnly(10, 0),
                ["activeDays"] = EveryDay,
                ["timeZoneId"] = "UTC",
                ["kind"] = MarketSessionKind.Custom,
                ["previousSessions"] = 1,
                ["calendarId"] = "weekday"
            }));
        long activeTimestamp = Ns(new DateTimeOffset(2026, 12, 6, 9, 30, 0, TimeSpan.Zero));
        long endedTimestamp = Ns(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));

        IndicatorResult active = indicator.Update(Context(activeTimestamp, 100));
        IndicatorResult ended = indicator.Update(Context(endedTimestamp, 105));

        Assert.True(active.Outputs[SessionOutputKeys.IsActive]
            .Require<bool>(IndicatorValueType.Boolean));
        Assert.False(ended.Outputs[SessionOutputKeys.IsActive]
            .Require<bool>(IndicatorValueType.Boolean));
        Assert.Equal(100m, ended.Outputs[SessionOutputKeys.Close]
            .Require<decimal>(IndicatorValueType.Number));
        PriceZone activeZone = active.Outputs[SessionOutputKeys.Zone]
            .Require<PriceZone>(IndicatorValueType.Zone);
        PriceZone completedZone = ended.Outputs[SessionOutputKeys.Zone]
            .Require<PriceZone>(IndicatorValueType.Zone);
        Assert.Equal(100, activeZone.Lower);
        Assert.Equal(100, activeZone.Upper);
        Assert.Equal(activeTimestamp, activeZone.EndTimestampNanoseconds);
        Assert.Equal(activeZone.Id, completedZone.Id);
        Assert.Equal(endedTimestamp, completedZone.EndTimestampNanoseconds);
    }

    [Fact]
    public void Default_Catalog_Registers_Period_And_Session_Indicators()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<PeriodIndicator>(registry.Create("period.metrics"));
        Assert.IsType<SessionIndicator>(registry.Create("session.metrics"));
    }

    private static PriceActionCandle Candle(
        long timestamp,
        decimal open,
        decimal high,
        decimal low,
        decimal close,
        decimal volume) => new(timestamp, open, high, low, close, volume);

    private static IndicatorUpdateContext Context(long timestamp, decimal price) => new(
        timestamp,
        timestamp,
        Candle(timestamp, price, price, price, price, 1),
        new Dictionary<string, IndicatorValue>());

    private static long Ns(DateTimeOffset timestamp) =>
        checked((timestamp.ToUniversalTime().Ticks - DateTimeOffset.UnixEpoch.Ticks) * 100);
}
