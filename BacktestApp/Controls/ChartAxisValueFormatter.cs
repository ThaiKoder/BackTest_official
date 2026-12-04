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

    internal static string FormatTimestamp(DateTime utc) => string.Concat(
        Weekdays[(int)utc.DayOfWeek],
        " ",
        utc.Day.ToString(CultureInfo.InvariantCulture),
        " ",
        Months[utc.Month],
        " ",
        utc.Year.ToString(CultureInfo.InvariantCulture),
        " ",
        utc.ToString("HH:mm", CultureInfo.InvariantCulture));

    internal static string FormatPrice(double price) =>
        double.IsFinite(price)
            ? price.ToString("N2", PriceNumberFormat)
            : "-";
}
