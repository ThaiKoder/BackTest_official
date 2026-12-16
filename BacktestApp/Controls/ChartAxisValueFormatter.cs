using System;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>
/// Provides the shared, allocation-light textual conventions for chart axes.
/// </summary>
internal static class ChartAxisValueFormatter
{
    private static readonly string[] Weekdays =
        ["dim.", "lun.", "mar.", "mer.", "jeu.", "ven.", "sam."];

    private static readonly string[] Months =
        ["", "Jan.", "Feb.", "Mar.", "Apr.", "May", "Jun.", "Jul.",
         "Aug.", "Sep.", "Oct.", "Nov.", "Dec."];

    private static readonly NumberFormatInfo PriceNumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    internal static string FormatTimestamp(DateTime time) => string.Concat(
        Weekdays[(int)time.DayOfWeek],
        " ",
        time.Day.ToString(CultureInfo.InvariantCulture),
        " ",
        Months[time.Month],
        " ",
        time.Year.ToString(CultureInfo.InvariantCulture),
        " ",
        time.ToString("HH:mm", CultureInfo.InvariantCulture));

    /// <summary>Wall-clock date of a Unix time in <paramref name="zone"/> (whole seconds).</summary>
    internal static DateTime ToDisplayTime(double epochSeconds, TimeZoneInfo zone)
    {
        DateTime utc = DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(epochSeconds)).UtcDateTime;
        return zone == TimeZoneInfo.Utc ? utc : TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
    }

    /// <summary>
    /// Last axis tick at or before <paramref name="epochSeconds"/>: ticks fall on whole multiples
    /// of the step in the wall clock of <paramref name="zone"/>, so a daily tick is at its midnight.
    /// </summary>
    internal static double AlignTickDown(double epochSeconds, double stepSeconds, TimeZoneInfo zone)
    {
        double wall = epochSeconds + OffsetSeconds(epochSeconds, zone);
        return WallToUtcSeconds(Math.Floor(wall / stepSeconds) * stepSeconds, zone);
    }

    /// <summary>Axis tick following <paramref name="tick"/>; always strictly later, even across a clock change.</summary>
    internal static double NextTick(double tick, double stepSeconds, TimeZoneInfo zone)
    {
        double next = WallToUtcSeconds(tick + OffsetSeconds(tick, zone) + stepSeconds, zone);
        return next > tick ? next : tick + stepSeconds;
    }

    private static double OffsetSeconds(double epochSeconds, TimeZoneInfo zone)
    {
        if (zone == TimeZoneInfo.Utc || !IsRepresentable(epochSeconds))
            return 0;
        return zone.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(epochSeconds))).TotalSeconds;
    }

    private static double WallToUtcSeconds(double wallSeconds, TimeZoneInfo zone)
    {
        if (zone == TimeZoneInfo.Utc || !IsRepresentable(wallSeconds))
            return wallSeconds;
        var wall = DateTime.SpecifyKind(
            DateTime.UnixEpoch.AddSeconds(Math.Floor(wallSeconds)), DateTimeKind.Unspecified);
        // A wall time skipped by a clock change does not exist: its tick moves to the next hour.
        if (zone.IsInvalidTime(wall))
        {
            wall = wall.AddHours(1);
            wallSeconds += 3600;
        }
        return wallSeconds - zone.GetUtcOffset(wall).TotalSeconds;
    }

    // Keeps one day of margin inside the range DateTime accepts.
    private static bool IsRepresentable(double epochSeconds) =>
        epochSeconds > -62_135_510_400d && epochSeconds < 253_402_214_400d;

    internal static string FormatPrice(double price) =>
        double.IsFinite(price)
            ? price.ToString("N2", PriceNumberFormat)
            : "-";
}
