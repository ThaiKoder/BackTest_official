using System;
using System.Collections.Generic;
using System.Linq;
using DatasetTool;

namespace BacktestApp.Controls;

/// <summary>A display time zone offered for the chart axes.</summary>
internal sealed record ChartTimeZoneChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Display time zones of the chart. Market data is stored in UTC, so UTC is the default; the
/// other zones only change how dates and hours are shown.
/// </summary>
internal static class ChartTimeZones
{
    internal const string UtcId = "UTC";
    internal const string LocalId = "Local";

    internal static IReadOnlyList<ChartTimeZoneChoice> Choices { get; } =
    [
        new(UtcId, "UTC (data time)"),
        new("America/New_York", "New York (America/New_York)"),
        new("America/Chicago", "Chicago (America/Chicago)"),
        new("Europe/Paris", "Paris (Europe/Paris)"),
        new(LocalId, "This computer's time")
    ];

    internal static ChartTimeZoneChoice Default => Choices[0];

    internal static TimeZoneInfo Resolve(string id) => id switch
    {
        UtcId => TimeZoneInfo.Utc,
        LocalId => TimeZoneInfo.Local,
        _ when Choices.Any(choice => choice.Id == id) => CvdTimeZones.Resolve(id),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unsupported chart time zone.")
    };

    /// <summary>
    /// UTC instant of a wall-clock time read in <paramref name="zone"/>. A time skipped by a clock
    /// change moves forward by an hour; an ambiguous one takes the zone's standard offset.
    /// </summary>
    internal static DateTime ToUtc(DateTime wallClock, TimeZoneInfo zone)
    {
        var wall = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall))
            wall = wall.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(wall, zone);
    }

    /// <summary>Short name shown next to dates, e.g. "UTC" or "America/New_York".</summary>
    internal static string DisplayName(TimeZoneInfo zone) =>
        zone == TimeZoneInfo.Utc ? UtcId
        : zone == TimeZoneInfo.Local ? "local time"
        : Choices.FirstOrDefault(choice => choice.Id != LocalId && choice.Id != UtcId &&
              string.Equals(Resolve(choice.Id).Id, zone.Id, StringComparison.Ordinal))?.Id ?? zone.Id;
}
