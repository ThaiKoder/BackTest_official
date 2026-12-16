using DatasetTool;
using MarketData.Core;
using System;

namespace BacktestApp.IndicatorPresets;

/// <summary>Period after which a cumulative calculation starts again.</summary>
internal enum IndicatorResetPeriod
{
    Never,
    /// <summary>Trading session (CME Globex: from the session open, 18:00 New York, the day before the trading date).</summary>
    Session,
    /// <summary>Regular trading hours: from the RTH open (09:30 New York) to the next one.</summary>
    Rth,
    /// <summary>Civil day of the exchange time zone.</summary>
    Day,
    Week,
    Month,
    Quarter,
    Year
}

/// <summary>
/// Converts timestamps into period keys in the exchange time zone, daylight saving time included. Weeks,
/// months, quarters and years follow the trading date of the session (a session opened on Sunday evening
/// belongs to Monday). Keys are cached per quarter of an hour of UTC time: every boundary of a time zone
/// with a whole or quarter-hour offset falls on such a step, so conversions are rare.
/// </summary>
internal sealed class IndicatorSessionCalendar
{
    private const long QuarterHourNs = 15 * MarketDataFormat.NanosecondsPerMinute;

    internal IndicatorSessionCalendar(TimeZoneInfo timeZone, TimeSpan sessionOpen, TimeSpan rthOpen)
    {
        TimeZone = timeZone;
        SessionOpen = sessionOpen;
        RthOpen = rthOpen;
    }

    /// <summary>CME equity index futures: New York time, Globex open 18:00, RTH open 09:30.</summary>
    internal static IndicatorSessionCalendar CmeEquityFutures { get; } =
        new(CvdTimeZones.Resolve("America/New_York"), TimeSpan.FromHours(18), new TimeSpan(9, 30, 0));

    internal TimeZoneInfo TimeZone { get; }
    internal TimeSpan SessionOpen { get; }
    internal TimeSpan RthOpen { get; }

    internal DateTime Local(long timestampNs) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UnixEpoch.AddTicks(timestampNs / 100), TimeZone);

    /// <summary>Trading date of the session containing the instant.</summary>
    internal DateOnly TradingDate(long timestampNs)
    {
        var local = Local(timestampNs);
        var date = DateOnly.FromDateTime(local);
        return local.TimeOfDay >= SessionOpen && SessionOpen > TimeSpan.Zero ? date.AddDays(1) : date;
    }

    internal long Key(IndicatorResetPeriod period, long timestampNs)
    {
        if (period == IndicatorResetPeriod.Never) return 0;
        var local = Local(timestampNs);
        var trading = local.TimeOfDay >= SessionOpen && SessionOpen > TimeSpan.Zero
            ? DateOnly.FromDateTime(local).AddDays(1) : DateOnly.FromDateTime(local);
        return period switch
        {
            IndicatorResetPeriod.Session => trading.DayNumber,
            IndicatorResetPeriod.Rth => DateOnly.FromDateTime(local - RthOpen).DayNumber,
            IndicatorResetPeriod.Day => DateOnly.FromDateTime(local).DayNumber,
            IndicatorResetPeriod.Week => trading.DayNumber - ((int)trading.DayOfWeek + 6) % 7,
            IndicatorResetPeriod.Month => trading.Year * 12L + trading.Month,
            IndicatorResetPeriod.Quarter => trading.Year * 4L + (trading.Month - 1) / 3,
            IndicatorResetPeriod.Year => trading.Year,
            _ => 0
        };
    }

    /// <summary>Local time as HHMM (e.g. 930 for 09:30).</summary>
    internal int ClockTime(long timestampNs)
    {
        var local = Local(timestampNs);
        return local.Hour * 100 + local.Minute;
    }

    /// <summary>Remembers the last key of one period, for the incremental nodes.</summary>
    internal struct Tracker(IndicatorSessionCalendar calendar, IndicatorResetPeriod period)
    {
        private long _bucket = long.MinValue;
        private long _key;

        internal long Key(long timestampNs)
        {
            long bucket = Math.DivRem(timestampNs, QuarterHourNs, out long remainder);
            if (remainder < 0) bucket--;
            if (bucket != _bucket)
            {
                _bucket = bucket;
                _key = calendar.Key(period, timestampNs);
            }
            return _key;
        }
    }
}
