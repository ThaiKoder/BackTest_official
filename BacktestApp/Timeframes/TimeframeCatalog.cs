using DatasetTool;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Timeframes;

/// <summary>Whether a timeframe can be built from the data of a dataset, with the reason when it cannot.</summary>
internal readonly record struct TimeframeAvailability(bool IsAvailable, string? Reason)
{
    internal static readonly TimeframeAvailability Available = new(true, null);
    internal static TimeframeAvailability Unavailable(string reason) => new(false, reason);
}

/// <summary>One entry of a timeframe selector: a fixed interval (or a calendar period that is never available).</summary>
internal sealed record TimeframeChoice(int? Seconds, string Label, TimeframeAvailability Availability)
{
    public override string ToString() => Availability.IsAvailable ? Label : $"{Label} (indisponible)";
}

/// <summary>
/// Standard timeframes offered by every selector of the application. Intervals reuse
/// <see cref="CandleIntervalSpec"/>, the single definition of an interval; this class
/// only adds the short labels (<c>M15</c>, <c>H1</c>) and the availability rule:
/// a timeframe is built by aggregating the dataset's base series, so it must be a
/// multiple of the base interval. A finer timeframe would need data that does not
/// exist (intrabar paths are never invented). Weekly and monthly periods follow
/// calendar rules that the epoch-aligned aggregation does not provide: they are
/// listed as unavailable rather than approximated by a fixed duration.
/// </summary>
internal static class TimeframeCatalog
{
    internal static readonly IReadOnlyList<int> StandardSeconds =
        [1, 5, 15, 30, 60, 120, 180, 300, 600, 900, 1_800, 3_600, 7_200, 14_400, 86_400];

    private static readonly string[] CalendarPeriods = ["W1", "MN1"];

    /// <summary>Short label: <c>S15</c>, <c>M1</c>, <c>M15</c>, <c>H4</c>, <c>D1</c>.</summary>
    internal static string Label(int seconds)
    {
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        return seconds % 86_400 == 0 ? $"D{seconds / 86_400}"
            : seconds % 3_600 == 0 ? $"H{seconds / 3_600}"
            : seconds % 60 == 0 ? $"M{seconds / 60}"
            : $"S{seconds}";
    }

    /// <summary>Parses a short label (<c>M15</c>) or an interval slug (<c>15m</c>).</summary>
    internal static bool TryParse(string? text, out int seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (CandleIntervalSpec.TryParseSlug(text, out var interval)) { seconds = interval.Seconds; return true; }
        int multiplier = char.ToUpperInvariant(text[0]) switch { 'S' => 1, 'M' => 60, 'H' => 3_600, 'D' => 86_400, _ => 0 };
        if (multiplier == 0 || !int.TryParse(text.AsSpan(1), out int value) || value <= 0) return false;
        long total = (long)value * multiplier;
        if (total > CandleIntervalSpec.MaximumSeconds) return false;
        seconds = (int)total;
        return true;
    }

    /// <summary>Whether <paramref name="seconds"/> can be built from a base series of <paramref name="baseSeconds"/>.</summary>
    internal static TimeframeAvailability Availability(int seconds, int? baseSeconds)
    {
        if (seconds < CandleIntervalSpec.MinimumSeconds || seconds > CandleIntervalSpec.MaximumSeconds)
            return TimeframeAvailability.Unavailable("Intervalle hors des limites prises en charge.");
        if (baseSeconds is not int source || source <= 0)
            return TimeframeAvailability.Unavailable("Aucun dataset chargé.");
        if (seconds < source)
            return TimeframeAvailability.Unavailable(
                $"Plus fin que les données du dataset ({Label(source)}) : aucune bougie {Label(seconds)} ne peut être construite sans inventer de prix.");
        if (seconds % source != 0)
            return TimeframeAvailability.Unavailable($"N'est pas un multiple de la série de base ({Label(source)}).");
        return TimeframeAvailability.Available;
    }

    /// <summary>The standard timeframes, then the calendar periods, each with its availability for the dataset.</summary>
    internal static IReadOnlyList<TimeframeChoice> Choices(int? baseSeconds) =>
        StandardSeconds.Select(seconds => new TimeframeChoice(seconds, Label(seconds), Availability(seconds, baseSeconds)))
            .Concat(CalendarPeriods.Select(label => new TimeframeChoice(null, label,
                TimeframeAvailability.Unavailable("Période calendaire non prise en charge par l'agrégation alignée sur l'UTC."))))
            .ToArray();

    /// <summary>Duration of a timeframe in nanoseconds.</summary>
    internal static long Nanoseconds(int seconds) => checked(seconds * 1_000_000_000L);
}
