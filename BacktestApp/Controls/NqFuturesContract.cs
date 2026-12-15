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

    internal static string TickValueLabel =>
        $"{TickValueUsd.ToString("0.00", CultureInfo.InvariantCulture)} USD";

    internal static decimal CalculatePnlUsd(
        SimulatedOrderSide side,
        long entryPriceFixed,
        long exitPriceFixed,
        int quantity = 1) =>
        FuturesInstrument.Nq.CalculatePnl(side, entryPriceFixed, exitPriceFixed, quantity);

    internal static string FormatSignedPnlUsd(decimal value) =>
        FuturesInstrument.FormatSignedMoney(value, "USD");
}
