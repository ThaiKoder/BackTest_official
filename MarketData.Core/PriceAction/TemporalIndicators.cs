namespace MarketData.Core.PriceAction;

public static class PeriodOutputKeys
{
    public const string Open = "period.open";
    public const string High = "period.high";
    public const string Low = "period.low";
    public const string Close = "period.close";
    public const string Range = "period.range";
    public const string Midpoint = "period.midpoint";
    public const string Previous = "period.previous";
    public const string ElapsedTime = "period.elapsed_time";
    public const string BarCount = "period.bar_count";
}

public sealed class PeriodIndicator : IPriceActionIndicator
{
    private PeriodAggregator? _aggregator;

    public IndicatorDescriptor Descriptor { get; } = new(
        "period.metrics",
        "Period metrics",
        "Evolving OHLC metrics and the last completed fixed/day/week/month period.",
        IndicatorCategory.Period,
        new Version(1, 0),
        [],
        [
            new(PeriodOutputKeys.Open, IndicatorValueType.Number),
            new(PeriodOutputKeys.High, IndicatorValueType.Number),
            new(PeriodOutputKeys.Low, IndicatorValueType.Number),
            new(PeriodOutputKeys.Close, IndicatorValueType.Number),
            new(PeriodOutputKeys.Range, IndicatorValueType.Number),
            new(PeriodOutputKeys.Midpoint, IndicatorValueType.Number),
            new(PeriodOutputKeys.Previous, IndicatorValueType.Candle),
            new(PeriodOutputKeys.ElapsedTime, IndicatorValueType.Number),
            new(PeriodOutputKeys.BarCount, IndicatorValueType.Number)
        ],
        [
            new("kind", IndicatorParameterKind.Custom, typeof(TemporalPeriodKind), TemporalPeriodKind.Day),
            new("duration", IndicatorParameterKind.Timeframe, typeof(TimeSpan), TimeSpan.FromMinutes(1)),
            new("timeZoneId", IndicatorParameterKind.Custom, typeof(string), "UTC"),
            new("weeklyStart", IndicatorParameterKind.Custom, typeof(DayOfWeek), DayOfWeek.Monday),
            new("previousPeriods", IndicatorParameterKind.Lookback, typeof(int), 1)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _aggregator = new PeriodAggregator(
            new TemporalPeriodDefinition(
                Get(context.Parameters, "kind", TemporalPeriodKind.Day),
                Get(context.Parameters, "duration", context.Timeframe),
                Get(context.Parameters, "timeZoneId", "UTC"),
                Get(context.Parameters, "weeklyStart", DayOfWeek.Monday)),
            Get(context.Parameters, "previousPeriods", 1));
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Reset();
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PeriodAggregator aggregator = _aggregator
            ?? throw new InvalidOperationException("The indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Period metrics require a candle.");
        PeriodAggregationResult result = aggregator.Update(candle);
        OhlcPeriod current = result.Current;
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                [PeriodOutputKeys.Open] = Number(current.Open),
                [PeriodOutputKeys.High] = Number(current.High),
                [PeriodOutputKeys.Low] = Number(current.Low),
                [PeriodOutputKeys.Close] = Number(current.Close),
                [PeriodOutputKeys.Range] = Number(current.Range),
                [PeriodOutputKeys.Midpoint] = Number(current.Midpoint),
                [PeriodOutputKeys.Previous] = result.Previous is null
                    ? IndicatorValue.Invalid(IndicatorValueType.Candle, "No completed period is available.")
                    : new IndicatorValue(IndicatorValueType.Candle, result.Previous.ToCandle()),
                [PeriodOutputKeys.ElapsedTime] = Number(
                    result.ElapsedNanoseconds / (decimal)MarketDataFormat.NanosecondsPerSecond),
                [PeriodOutputKeys.BarCount] = Number(current.BarCount)
            });
    }

    public void Reset() => _aggregator?.Reset();

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static T Get<T>(IReadOnlyDictionary<string, object?> values, string key, T fallback) =>
        values.TryGetValue(key, out object? value) && value is T typed ? typed : fallback;
}

public static class SessionOutputKeys
{
    public const string High = "session.high";
    public const string Low = "session.low";
    public const string Open = "session.open";
    public const string Close = "session.close";
    public const string Range = "session.range";
    public const string IsActive = "session.is_active";
    public const string Zone = "session.zone";
}

public sealed class SessionIndicator : IPriceActionIndicator
{
    private static readonly IReadOnlyList<DayOfWeek> DefaultDays =
        Array.AsReadOnly<DayOfWeek>(
        [
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday
        ]);

    private readonly IMarketCalendar _calendar;
    private SessionAggregator? _aggregator;

    public SessionIndicator(IMarketCalendar? calendar = null)
    {
        _calendar = calendar ?? new WeekdayMarketCalendar();
    }

    public IndicatorDescriptor Descriptor { get; } = new(
        "session.metrics",
        "Session metrics",
        "Active or last completed custom/RTH/ETH session metrics.",
        IndicatorCategory.Period,
        new Version(1, 0),
        [],
        [
            new(SessionOutputKeys.High, IndicatorValueType.Number),
            new(SessionOutputKeys.Low, IndicatorValueType.Number),
            new(SessionOutputKeys.Open, IndicatorValueType.Number),
            new(SessionOutputKeys.Close, IndicatorValueType.Number),
            new(SessionOutputKeys.Range, IndicatorValueType.Number),
            new(SessionOutputKeys.IsActive, IndicatorValueType.Boolean),
            new(SessionOutputKeys.Zone, IndicatorValueType.Zone)
        ],
        [
            new("name", IndicatorParameterKind.Custom, typeof(string), "Custom session"),
            new("start", IndicatorParameterKind.Custom, typeof(TimeOnly), new TimeOnly(9, 30)),
            new("end", IndicatorParameterKind.Custom, typeof(TimeOnly), new TimeOnly(16, 0)),
            new("activeDays", IndicatorParameterKind.Custom, typeof(IReadOnlyList<DayOfWeek>), DefaultDays),
            new("timeZoneId", IndicatorParameterKind.Custom, typeof(string), "America/New_York"),
            new("kind", IndicatorParameterKind.Custom, typeof(MarketSessionKind), MarketSessionKind.Custom),
            new("previousSessions", IndicatorParameterKind.Lookback, typeof(int), 1),
            new("calendarId", IndicatorParameterKind.Custom, typeof(string), "weekday")
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string calendarId = Get(context.Parameters, "calendarId", "weekday");
        if (!string.Equals(calendarId, _calendar.Id, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Configured calendar '{calendarId}' does not match injected calendar '{_calendar.Id}'.",
                nameof(context));
        }

        _aggregator = new SessionAggregator(
            new SessionTemplate(
                Get(context.Parameters, "name", "Custom session"),
                Get(context.Parameters, "start", new TimeOnly(9, 30)),
                Get(context.Parameters, "end", new TimeOnly(16, 0)),
                Get(context.Parameters, "activeDays", DefaultDays),
                Get(context.Parameters, "timeZoneId", "America/New_York"),
                Get(context.Parameters, "kind", MarketSessionKind.Custom)),
            _calendar,
            Get(context.Parameters, "previousSessions", 1));
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Reset();
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        SessionAggregator aggregator = _aggregator
            ?? throw new InvalidOperationException("The indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Session metrics require a candle.");
        SessionAggregationResult result = aggregator.Update(candle);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                [SessionOutputKeys.High] = Metric(result.Value?.High, "No session value is available."),
                [SessionOutputKeys.Low] = Metric(result.Value?.Low, "No session value is available."),
                [SessionOutputKeys.Open] = Metric(result.Value?.Open, "No session value is available."),
                [SessionOutputKeys.Close] = Metric(result.Value?.Close, "No session value is available."),
                [SessionOutputKeys.Range] = Metric(result.Value?.Range, "No session value is available."),
                [SessionOutputKeys.IsActive] = new(IndicatorValueType.Boolean, result.IsActive),
                [SessionOutputKeys.Zone] = Zone(result, update.TimestampNanoseconds)
            });
    }

    public void Reset() => _aggregator?.Reset();

    private static IndicatorValue Metric(decimal? value, string error) => value.HasValue
        ? new IndicatorValue(IndicatorValueType.Number, value.Value)
        : IndicatorValue.Invalid(IndicatorValueType.Number, error);

    private static IndicatorValue Zone(SessionAggregationResult result, long timestamp)
    {
        if (result.Value is not OhlcPeriod period)
        {
            return IndicatorValue.Invalid(
                IndicatorValueType.Zone,
                "No session zone is available.");
        }
        long end = result.IsActive ? timestamp : period.EndTimestampNanoseconds;
        Span<byte> identity = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(
            identity[..8],
            period.StartTimestampNanoseconds);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(
            identity[8..],
            period.EndTimestampNanoseconds);
        return new IndicatorValue(
            IndicatorValueType.Zone,
            new PriceZone(
                new Guid(identity),
                period.Low,
                period.High,
                period.StartTimestampNanoseconds,
                end));
    }

    private static T Get<T>(IReadOnlyDictionary<string, object?> values, string key, T fallback) =>
        values.TryGetValue(key, out object? value) && value is T typed ? typed : fallback;
}
