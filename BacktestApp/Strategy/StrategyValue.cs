using DatasetTool;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Strategy;

/// <summary>Unit of a strategy value. A price, an instant and a duration are never interchangeable.</summary>
internal enum StrategyValueKind
{
    Number,
    Timestamp,
    Duration,
    TimeOfDay,
    Date,
    DayOfWeek
}

/// <summary>
/// Static type of an expression. <see cref="Zone"/> is set only on calendar
/// readings (hour, date, time of day…) and on the values derived from them: it
/// states explicitly in which time zone the reading was made. Instants and
/// durations are absolute (UTC) and never carry a zone.
/// </summary>
internal readonly record struct StrategyType(StrategyValueKind Kind, string? Zone = null)
{
    public override string ToString() => Zone == null ? Kind.ToString() : $"{Kind} [{Zone}]";

    /// <summary>Combines two zones: an unzoned operand adopts the other one, two different zones are refused.</summary>
    internal static string? MergeZones(string? left, string? right)
    {
        if (left == null) return right;
        if (right == null || left == right) return left;
        throw new InvalidOperationException($"Fuseaux horaires différents : {left} et {right}.");
    }
}

/// <summary>
/// Runtime value. <see cref="Number"/> holds numbers; <see cref="Integer"/> holds
/// nanoseconds (UTC instant, duration, time of day), a <see cref="DateOnly.DayNumber"/>
/// or an ISO day of week (Monday = 1 … Sunday = 7).
/// </summary>
internal readonly record struct StrategyValue(StrategyValueKind Kind, decimal Number = 0, long Integer = 0,
    string? Zone = null)
{
    internal const long NanosecondsPerDay = 86_400L * 1_000_000_000L;

    internal static StrategyValue OfNumber(decimal value, string? zone = null) =>
        new(StrategyValueKind.Number, value, Zone: zone);
    internal static StrategyValue OfTimestamp(long utcNanoseconds) =>
        new(StrategyValueKind.Timestamp, Integer: utcNanoseconds);
    internal static StrategyValue OfDuration(long nanoseconds) =>
        new(StrategyValueKind.Duration, Integer: nanoseconds);
    internal static StrategyValue OfTimeOfDay(long nanoseconds, string zone) =>
        new(StrategyValueKind.TimeOfDay, Integer: nanoseconds, Zone: zone);
    internal static StrategyValue OfDate(DateOnly date, string zone) =>
        new(StrategyValueKind.Date, Integer: date.DayNumber, Zone: zone);
    internal static StrategyValue OfDayOfWeek(DayOfWeek day, string? zone = null) =>
        new(StrategyValueKind.DayOfWeek, Integer: IsoDay(day), Zone: zone);

    internal static int IsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    internal int CompareTo(StrategyValue other)
    {
        if (Kind != other.Kind) throw new InvalidOperationException($"Comparaison impossible entre {Kind} et {other.Kind}.");
        StrategyType.MergeZones(Zone, other.Zone);
        return Kind == StrategyValueKind.Number ? Number.CompareTo(other.Number) : Integer.CompareTo(other.Integer);
    }

    public override string ToString()
    {
        string zone = Zone == null ? "" : $" [{Zone}]";
        return Kind switch
        {
            StrategyValueKind.Number => Number.ToString(CultureInfo.InvariantCulture) + zone,
            StrategyValueKind.Timestamp => StrategyTime.FormatUtc(Integer),
            StrategyValueKind.Duration => StrategyTime.FormatDuration(Integer),
            StrategyValueKind.TimeOfDay => StrategyTime.FormatTimeOfDay(Integer) + zone,
            StrategyValueKind.Date => DateOnly.FromDayNumber((int)Integer).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + zone,
            _ => ((DayOfWeek)(Integer % 7)).ToString() + zone
        };
    }
}

/// <summary>
/// Calendar conversions of simulated UTC instants. The zone is always named by
/// the caller: there is no implicit or machine-local zone. Conversions go through
/// <see cref="TimeZoneInfo"/>, so daylight saving changes and the different
/// European and American switch dates are applied, never a fixed offset.
/// </summary>
internal static class StrategyTime
{
    internal const string Utc = "UTC";
    internal const string NewYork = "America/New_York";

    /// <summary>Zones selectable in a strategy (those resolved by <see cref="CvdTimeZones"/>).</summary>
    internal static readonly IReadOnlyList<string> SupportedZones =
        [Utc, NewYork, "America/Chicago", "Europe/Paris"];

    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Zones = new(StringComparer.Ordinal);

    internal static bool IsSupported(string? zone) => zone != null && ((IList<string>)SupportedZones).Contains(zone);

    internal static TimeZoneInfo Resolve(string zone)
    {
        if (!IsSupported(zone)) throw new InvalidOperationException($"Fuseau horaire non pris en charge : {zone}.");
        return Zones.GetOrAdd(zone, CvdTimeZones.Resolve);
    }

    /// <summary>Wall-clock date and time of a UTC instant in the named zone, plus the sub-tick nanoseconds.</summary>
    internal static (DateTime Local, long ExtraNanoseconds) ToLocal(long utcNanoseconds, string zone)
    {
        if (utcNanoseconds < 0) throw new InvalidOperationException("Horodatage antérieur à 1970.");
        var utc = DateTime.UnixEpoch.AddTicks(utcNanoseconds / 100);
        return (TimeZoneInfo.ConvertTimeFromUtc(utc, Resolve(zone)), utcNanoseconds % 100);
    }

    /// <summary>
    /// UTC instant of a wall-clock time typed in the named zone. A time skipped or
    /// repeated by a daylight-saving change is refused instead of being guessed.
    /// </summary>
    internal static long FromLocal(DateTime wallClock, string zone)
    {
        var info = Resolve(zone);
        var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (info.IsInvalidTime(local))
            throw new InvalidOperationException($"Heure inexistante en {zone} (passage à l'heure d'été).");
        if (info.IsAmbiguousTime(local))
            throw new InvalidOperationException($"Heure ambiguë en {zone} (retour à l'heure d'hiver) : saisissez-la en UTC.");
        var utc = TimeZoneInfo.ConvertTimeToUtc(local, info);
        if (utc < DateTime.UnixEpoch) throw new InvalidOperationException("Horodatage antérieur à 1970.");
        return FromUtc(new DateTimeOffset(utc, TimeSpan.Zero));
    }

    /// <summary>
    /// Every UTC instant at which the clocks of the zone show this date and time, oldest first: none when a
    /// daylight-saving change skips it, two when it is repeated.
    /// </summary>
    internal static IReadOnlyList<long> Instants(DateOnly date, TimeOnly time, string zone)
    {
        var info = Resolve(zone);
        var local = date.ToDateTime(time);
        if (info.IsInvalidTime(local)) return [];
        var offsets = info.IsAmbiguousTime(local) ? info.GetAmbiguousTimeOffsets(local) : [info.GetUtcOffset(local)];
        var instants = new long[offsets.Length];
        for (int i = 0; i < offsets.Length; i++) instants[i] = FromUtc(new DateTimeOffset(local, offsets[i]));
        Array.Sort(instants);
        return instants;
    }

    internal static long FromUtc(DateTimeOffset value) =>
        checked((value.UtcTicks - DateTime.UnixEpoch.Ticks) * 100L);

    internal static string FormatUtc(long utcNanoseconds) =>
        DateTime.UnixEpoch.AddTicks(utcNanoseconds / 100).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

    internal static string FormatTimeOfDay(long nanoseconds)
    {
        var time = TimeSpan.FromTicks(nanoseconds / 100);
        return time.Seconds == 0 && time.Milliseconds == 0
            ? time.ToString(@"hh\:mm", CultureInfo.InvariantCulture)
            : time.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    }

    internal static string FormatDuration(long nanoseconds)
    {
        string sign = nanoseconds < 0 ? "−" : "";
        var span = TimeSpan.FromTicks(Math.Abs(nanoseconds / 100));
        return sign + (span.Days > 0
            ? span.ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture)
            : span.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture));
    }
}
