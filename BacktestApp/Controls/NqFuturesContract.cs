using MarketData.Core;
using System;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>
/// Centralizes the NQ contract values used by simulated orders and their UI.
/// </summary>
internal static class NqFuturesContract
{
    internal const long TickSizeFixed = MarketDataFormat.FixedPointScale / 4;
    internal const decimal TickValueUsd = 5m;

    private static readonly NumberFormatInfo PnlNumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    internal static string TickValueLabel =>
        $"{TickValueUsd.ToString("0.00", CultureInfo.InvariantCulture)} USD";

    internal static decimal CalculatePnlUsd(
        SimulatedOrderSide side,
        long entryPriceFixed,
        long exitPriceFixed,
        int quantity = 1)
    {
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));

        decimal signedTicks =
            (exitPriceFixed - entryPriceFixed) /
            (decimal)TickSizeFixed *
            (sbyte)side;
        return signedTicks * TickValueUsd * quantity;
    }

    internal static string FormatSignedPnlUsd(decimal value)
    {
        string sign = value >= 0 ? "+" : "-";
        decimal absolute = Math.Abs(value);
        string format = absolute == decimal.Truncate(absolute)
            ? "#,##0"
            : "#,##0.00";
        return $"{sign}{absolute.ToString(format, PnlNumberFormat)} USD";
    }
}
