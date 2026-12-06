using System.Diagnostics.CodeAnalysis;

namespace MarketData.Core.PriceAction;

public enum TemporalPeriodKind : byte
{
    Fixed,
    Day,
    Week,
    Month
}

public enum MarketSessionKind : byte
{
    Custom,
    RegularTradingHours,
    ExtendedTradingHours
}

public sealed record TemporalPeriodDefinition(
    TemporalPeriodKind Kind,
    TimeSpan Duration,
    string TimeZoneId = "UTC",
    DayOfWeek WeeklyStart = DayOfWeek.Monday);

public sealed record SessionTemplate(
    string Name,
    TimeOnly Start,
    TimeOnly End,
    IReadOnlyList<DayOfWeek> ActiveDays,
    string TimeZoneId,
    MarketSessionKind Kind = MarketSessionKind.Custom);

public sealed record MarketCalendarOverride(
    bool IsClosed,
    TimeOnly? Start = null,
    TimeOnly? End = null);

public sealed record MarketSessionSchedule(
    string Name,
    DateOnly TradingDate,
    long StartTimestampNanoseconds,
    long EndTimestampNanoseconds,
    MarketSessionKind Kind);

public interface IMarketCalendar
{
    string Id { get; }

    MarketSessionSchedule? GetSchedule(DateOnly tradingDate, SessionTemplate template);
}

public sealed class WeekdayMarketCalendar : IMarketCalendar
{
    private readonly HashSet<DateOnly> _holidays;
    private readonly IReadOnlyDictionary<DateOnly, MarketCalendarOverride> _overrides;

    public WeekdayMarketCalendar(
        string id = "weekday",
        IEnumerable<DateOnly>? holidays = null,
        IReadOnlyDictionary<DateOnly, MarketCalendarOverride>? overrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        _holidays = holidays?.ToHashSet() ?? [];
        _overrides = overrides ?? new Dictionary<DateOnly, MarketCalendarOverride>();
    }

    public string Id { get; }

    public MarketSessionSchedule? GetSchedule(DateOnly tradingDate, SessionTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (!template.ActiveDays.Contains(tradingDate.DayOfWeek))
        {
            return null;
        }

        _overrides.TryGetValue(tradingDate, out MarketCalendarOverride? dayOverride);
        if (dayOverride?.IsClosed == true || (dayOverride is null && _holidays.Contains(tradingDate)))
        {
            return null;
        }

        TimeOnly start = dayOverride?.Start ?? template.Start;
        TimeOnly end = dayOverride?.End ?? template.End;
        DateOnly endDate = end <= start ? tradingDate.AddDays(1) : tradingDate;
        TimeZoneInfo timeZone = MarketTimeZones.Resolve(template.TimeZoneId);
        long startTimestamp = TemporalTimestamp.ToUnixNanoseconds(
            ResolveLocalBoundary(tradingDate, start, timeZone, isEnd: false));
        long endTimestamp = TemporalTimestamp.ToUnixNanoseconds(
            ResolveLocalBoundary(endDate, end, timeZone, isEnd: true));

        return new MarketSessionSchedule(
            template.Name,
            tradingDate,
            startTimestamp,
            endTimestamp,
            template.Kind);
    }

    internal static DateTimeOffset ResolveLocalBoundary(
        DateOnly date,
        TimeOnly time,
        TimeZoneInfo timeZone,
        bool isEnd)
    {
        DateTime local = date.ToDateTime(time, DateTimeKind.Unspecified);
        while (timeZone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        if (timeZone.IsAmbiguousTime(local))
        {
            TimeSpan[] offsets = timeZone.GetAmbiguousTimeOffsets(local);
            TimeSpan offset = isEnd ? offsets.Min() : offsets.Max();
            return new DateTimeOffset(local, offset).ToUniversalTime();
        }

        return new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(local, timeZone),
            TimeSpan.Zero);
    }
}

public static class MarketTimeZones
{
    private static readonly IReadOnlyDictionary<string, string> WindowsToIana =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Eastern Standard Time"] = "America/New_York",
            ["Central Standard Time"] = "America/Chicago",
            ["Romance Standard Time"] = "Europe/Paris"
        };

    public static TimeZoneInfo Resolve(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (TryFind(id, out TimeZoneInfo? timeZone))
        {
            return timeZone;
        }

        string? counterpart = WindowsToIana.TryGetValue(id, out string? iana)
            ? iana
            : WindowsToIana.FirstOrDefault(item =>
                string.Equals(item.Value, id, StringComparison.OrdinalIgnoreCase)).Key;
        return counterpart is not null && TryFind(counterpart, out timeZone)
            ? timeZone
            : throw new TimeZoneNotFoundException($"Unsupported time zone '{id}'.");
    }

    private static bool TryFind(
        string id,
        [NotNullWhen(true)] out TimeZoneInfo? timeZone)
    {
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = null;
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            timeZone = null;
            return false;
        }
    }
}

public sealed record OhlcPeriod(
    long StartTimestampNanoseconds,
    long EndTimestampNanoseconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    int BarCount,
    bool IsComplete)
{
    public decimal Range => High - Low;
    public decimal Midpoint => (High + Low) / 2;

    public PriceActionCandle ToCandle() => new(
        StartTimestampNanoseconds,
        Open,
        High,
        Low,
        Close,
        Volume,
        IsComplete);
}

public sealed record PeriodAggregationResult(
    OhlcPeriod Current,
    OhlcPeriod? Previous,
    long ElapsedNanoseconds,
    IReadOnlyList<OhlcPeriod> PreviousPeriods);

public sealed class PeriodAggregator
{
    private readonly TemporalPeriodDefinition _definition;
    private readonly int _previousPeriodCount;
    private readonly Queue<OhlcPeriod> _previous = new();
    private MutablePeriod? _current;
    private long? _lastTimestamp;

    public PeriodAggregator(TemporalPeriodDefinition definition, int previousPeriodCount = 1)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Kind == TemporalPeriodKind.Fixed && definition.Duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(definition));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(previousPeriodCount);
        _definition = definition;
        _previousPeriodCount = previousPeriodCount;
        MarketTimeZones.Resolve(definition.TimeZoneId);
    }

    public PeriodAggregationResult Update(PriceActionCandle candle)
    {
        ValidateCandle(candle);
        PeriodBoundary boundary = ResolveBoundary(candle.TimestampNanoseconds);
        if (_current is null || candle.TimestampNanoseconds >= _current.End)
        {
            if (_current is not null)
            {
                AddPrevious(_current.Snapshot(isComplete: true));
            }

            _current = new MutablePeriod(boundary.Start, boundary.End, candle);
        }
        else
        {
            _current.Add(candle);
        }

        _lastTimestamp = candle.TimestampNanoseconds;
        OhlcPeriod current = _current.Snapshot(isComplete: false);
        OhlcPeriod? previous = _previous.Count == 0 ? null : _previous.Last();
        return new PeriodAggregationResult(
            current,
            previous,
            candle.TimestampNanoseconds - current.StartTimestampNanoseconds,
            _previous.ToArray());
    }

    public void Reset()
    {
        _current = null;
        _previous.Clear();
        _lastTimestamp = null;
    }

    private PeriodBoundary ResolveBoundary(long timestampNanoseconds)
    {
        if (_definition.Kind == TemporalPeriodKind.Fixed)
        {
            long duration = checked(_definition.Duration.Ticks * 100);
            Math.DivRem(timestampNanoseconds, duration, out long remainder);
            long start = timestampNanoseconds - remainder;
            return new PeriodBoundary(start, checked(start + duration));
        }

        DateTimeOffset utc = TemporalTimestamp.FromUnixNanoseconds(timestampNanoseconds);
        TimeZoneInfo zone = MarketTimeZones.Resolve(_definition.TimeZoneId);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(utc, zone);
        DateOnly date = DateOnly.FromDateTime(local.DateTime);
        DateOnly startDate;
        DateOnly endDate;
        switch (_definition.Kind)
        {
            case TemporalPeriodKind.Day:
                startDate = date;
                endDate = date.AddDays(1);
                break;
            case TemporalPeriodKind.Week:
                int offset = ((int)date.DayOfWeek - (int)_definition.WeeklyStart + 7) % 7;
                startDate = date.AddDays(-offset);
                endDate = startDate.AddDays(7);
                break;
            case TemporalPeriodKind.Month:
                startDate = new DateOnly(date.Year, date.Month, 1);
                endDate = startDate.AddMonths(1);
                break;
            default:
                throw new InvalidOperationException($"Unsupported period kind '{_definition.Kind}'.");
        }

        return new PeriodBoundary(
            TemporalTimestamp.ToUnixNanoseconds(WeekdayMarketCalendar.ResolveLocalBoundary(
                startDate, TimeOnly.MinValue, zone, isEnd: false)),
            TemporalTimestamp.ToUnixNanoseconds(WeekdayMarketCalendar.ResolveLocalBoundary(
                endDate, TimeOnly.MinValue, zone, isEnd: true)));
    }

    private void ValidateCandle(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        if (_lastTimestamp.HasValue && candle.TimestampNanoseconds <= _lastTimestamp.Value)
        {
            throw new ArgumentException("Period candles must be strictly ordered.", nameof(candle));
        }
    }

    private void AddPrevious(OhlcPeriod period)
    {
        if (_previousPeriodCount == 0)
        {
            return;
        }

        _previous.Enqueue(period);
        while (_previous.Count > _previousPeriodCount)
        {
            _previous.Dequeue();
        }
    }

    private readonly record struct PeriodBoundary(long Start, long End);
}

public sealed record SessionAggregationResult(
    bool IsActive,
    MarketSessionSchedule? Schedule,
    OhlcPeriod? Value,
    IReadOnlyList<OhlcPeriod> PreviousSessions);

public sealed class SessionAggregator
{
    private readonly SessionTemplate _template;
    private readonly IMarketCalendar _calendar;
    private readonly int _previousSessionCount;
    private readonly Queue<OhlcPeriod> _previous = new();
    private MarketSessionSchedule? _activeSchedule;
    private MutablePeriod? _active;
    private long? _lastTimestamp;

    public SessionAggregator(
        SessionTemplate template,
        IMarketCalendar calendar,
        int previousSessionCount = 1)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentException.ThrowIfNullOrWhiteSpace(template.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(previousSessionCount);
        MarketTimeZones.Resolve(template.TimeZoneId);
        _template = template;
        _calendar = calendar;
        _previousSessionCount = previousSessionCount;
    }

    public SessionAggregationResult Update(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        if (_lastTimestamp.HasValue && candle.TimestampNanoseconds <= _lastTimestamp.Value)
        {
            throw new ArgumentException("Session candles must be strictly ordered.", nameof(candle));
        }

        _lastTimestamp = candle.TimestampNanoseconds;
        CompleteExpired(candle.TimestampNanoseconds);
        MarketSessionSchedule? schedule = FindActiveSchedule(candle.TimestampNanoseconds);
        if (schedule is null)
        {
            return new SessionAggregationResult(
                false,
                null,
                _previous.Count == 0 ? null : _previous.Last(),
                _previous.ToArray());
        }

        if (_activeSchedule?.StartTimestampNanoseconds != schedule.StartTimestampNanoseconds)
        {
            CompleteActive();
            _activeSchedule = schedule;
            _active = new MutablePeriod(
                schedule.StartTimestampNanoseconds,
                schedule.EndTimestampNanoseconds,
                candle);
        }
        else
        {
            _active!.Add(candle);
        }

        return new SessionAggregationResult(
            true,
            schedule,
            _active.Snapshot(isComplete: false),
            _previous.ToArray());
    }

    public void Reset()
    {
        _activeSchedule = null;
        _active = null;
        _previous.Clear();
        _lastTimestamp = null;
    }

    private MarketSessionSchedule? FindActiveSchedule(long timestampNanoseconds)
    {
        DateTimeOffset utc = TemporalTimestamp.FromUnixNanoseconds(timestampNanoseconds);
        TimeZoneInfo zone = MarketTimeZones.Resolve(_template.TimeZoneId);
        DateOnly localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);
        foreach (DateOnly tradingDate in new[] { localDate, localDate.AddDays(-1) })
        {
            MarketSessionSchedule? schedule = _calendar.GetSchedule(tradingDate, _template);
            if (schedule is not null &&
                timestampNanoseconds >= schedule.StartTimestampNanoseconds &&
                timestampNanoseconds < schedule.EndTimestampNanoseconds)
            {
                return schedule;
            }
        }

        return null;
    }

    private void CompleteExpired(long timestampNanoseconds)
    {
        if (_activeSchedule is not null &&
            timestampNanoseconds >= _activeSchedule.EndTimestampNanoseconds)
        {
            CompleteActive();
        }
    }

    private void CompleteActive()
    {
        if (_active is not null && _previousSessionCount > 0)
        {
            _previous.Enqueue(_active.Snapshot(isComplete: true));
            while (_previous.Count > _previousSessionCount)
            {
                _previous.Dequeue();
            }
        }

        _active = null;
        _activeSchedule = null;
    }
}

internal sealed class MutablePeriod
{
    internal MutablePeriod(long start, long end, PriceActionCandle candle)
    {
        Start = start;
        End = end;
        Open = candle.Open;
        High = candle.High;
        Low = candle.Low;
        Close = candle.Close;
        Volume = candle.Volume;
        BarCount = 1;
    }

    internal long Start { get; }
    internal long End { get; }
    internal decimal Open { get; }
    internal decimal High { get; private set; }
    internal decimal Low { get; private set; }
    internal decimal Close { get; private set; }
    internal decimal Volume { get; private set; }
    internal int BarCount { get; private set; }

    internal void Add(PriceActionCandle candle)
    {
        High = Math.Max(High, candle.High);
        Low = Math.Min(Low, candle.Low);
        Close = candle.Close;
        Volume += candle.Volume;
        BarCount++;
    }

    internal OhlcPeriod Snapshot(bool isComplete) => new(
        Start, End, Open, High, Low, Close, Volume, BarCount, isComplete);
}

internal static class TemporalTimestamp
{
    internal static DateTimeOffset FromUnixNanoseconds(long timestampNanoseconds) =>
        DateTimeOffset.UnixEpoch.AddTicks(timestampNanoseconds / 100);

    internal static long ToUnixNanoseconds(DateTimeOffset value) =>
        checked((value.ToUniversalTime().Ticks - DateTimeOffset.UnixEpoch.Ticks) * 100);
}
