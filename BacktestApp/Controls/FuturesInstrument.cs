using MarketData.Core;
using System;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>
/// Caractéristiques de cotation et de valorisation d'un contrat future linéaire :
/// taille du tick et valeur monétaire d'un tick (absente = montants indisponibles,
/// jamais inventée). Source unique de la conversion prix/ticks et de la valorisation
/// partagée par les ordres simulés et par l'outil RR.
/// </summary>
internal sealed record FuturesInstrument(string Symbol, long TickSizeFixed, decimal? TickValue, string Currency)
{
    private static readonly NumberFormatInfo MoneyFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    /// <summary>Seul instrument actuellement géré par l'application (voir <see cref="NqFuturesContract"/>).</summary>
    public static readonly FuturesInstrument Nq =
        new("NQ", NqFuturesContract.TickSizeFixed, NqFuturesContract.TickValueUsd, "USD");

    public bool HasValidTickSize => TickSizeFixed > 0;

    public decimal TickSize => TickSizeFixed / (decimal)MarketDataFormat.FixedPointScale;

    /// <summary>Valeur monétaire d'un point = valeur du tick / taille du tick.</summary>
    public decimal? PointValue => HasValidTickSize ? TickValue / TickSize : null;

    /// <summary>Aligne un prix (virgule fixe) sur la grille de cotation, au tick le plus proche.</summary>
    public long Quantize(long priceFixed)
    {
        if (!HasValidTickSize) return priceFixed;
        long ticks = (long)Math.Round(priceFixed / (decimal)TickSizeFixed, MidpointRounding.AwayFromZero);
        return checked(ticks * TickSizeFixed);
    }

    public decimal Ticks(long distanceFixed) => distanceFixed / (decimal)TickSizeFixed;

    /// <summary>Montant pour un nombre de ticks signé ; absent si la valeur du tick est inconnue.</summary>
    public decimal? Money(decimal ticks, int quantity)
    {
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        return TickValue is decimal tickValue ? ticks * tickValue * quantity : null;
    }

    /// <summary>PnL d'une position (achat = +1, vente = -1) entre deux prix.</summary>
    public decimal CalculatePnl(SimulatedOrderSide side, long entryPriceFixed, long exitPriceFixed, int quantity) =>
        Money(Ticks(exitPriceFixed - entryPriceFixed) * (sbyte)side, quantity)
        ?? throw new InvalidOperationException("Tick value unavailable.");

    /// <summary>Décimales nécessaires pour afficher exactement un prix de cette cotation.</summary>
    public int PriceDecimals()
    {
        if (!HasValidTickSize) return 2;
        int digits = 0;
        long scale = MarketDataFormat.FixedPointScale;
        while (digits < 9 && TickSizeFixed % (scale / (long)Math.Pow(10, digits)) != 0) digits++;
        return digits;
    }

    public static string FormatSignedMoney(decimal value, string currency)
    {
        string sign = value >= 0 ? "+" : "-";
        decimal absolute = Math.Abs(value);
        string format = absolute == decimal.Truncate(absolute) ? "#,##0" : "#,##0.00";
        return $"{sign}{absolute.ToString(format, MoneyFormat)} {currency}";
    }
}
