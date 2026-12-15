using Avalonia;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>
/// Libellé financier du RR, toujours recalculé depuis le modèle métier (jamais stocké).
/// Les montants absents (valeur du tick inconnue) sont signalés, jamais inventés.
/// </summary>
internal static class RiskRewardFormatter
{
    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberDecimalSeparator = ".",
        NumberGroupSeparator = " "
    };

    public static string FormatPrice(ManualRiskReward rr, long priceFixed)
    {
        int decimals = rr.Instrument.PriceDecimals();
        decimal price = priceFixed / (decimal)MarketData.Core.MarketDataFormat.FixedPointScale;
        return price.ToString("#,##0." + new string('0', decimals), Numbers).TrimEnd('.');
    }

    public static string FormatRatio(double ratio) =>
        "1:" + ratio.ToString("0.00", CultureInfo.InvariantCulture);

    public static string FormatTicks(decimal ticks) =>
        ticks.ToString(ticks == decimal.Truncate(ticks) ? "#,##0" : "#,##0.##", Numbers);

    public static string[] Lines(ManualRiskReward rr)
    {
        string direction = rr.Direction == RiskRewardDirection.Long ? "LONG" : "SHORT";
        string units = rr.Quantity == 1 ? "contrat" : "contrats";
        string header = $"{direction} — RR {FormatRatio(rr.RiskRewardRatio)} — {rr.Quantity} {units}";
        if (rr.RatioDeviatesFromLock)
            header += $" (cible {FormatRatio(rr.LockedRiskRewardRatio!.Value)})";
        return new[]
        {
            header,
            $"Entrée : {FormatPrice(rr, rr.EntryFixed)}",
            Level("SL", rr, rr.StopLossFixed, rr.RiskTicks, rr.RiskDistance, rr.PotentialLoss, -1),
            Level("TP", rr, rr.TakeProfitFixed, rr.RewardTicks, rr.RewardDistance, rr.PotentialGain, 1)
        };
    }

    private static string Level(
        string name, ManualRiskReward rr, long priceFixed, decimal ticks, decimal points, decimal? money, int sign)
    {
        string amount = money is decimal value
            ? FuturesInstrument.FormatSignedMoney(sign * value, rr.Currency)
            : "montant indisponible";
        return $"{name} : {FormatPrice(rr, priceFixed)} | {FormatTicks(ticks)} ticks ({FormatTicks(points)} pts) | {amount}";
    }

    public static string LockTooltip(bool locked) =>
        locked ? "Déverrouiller le ratio Risk/Reward" : "Verrouiller le ratio Risk/Reward";
}

/// <summary>
/// Disposition en pixels du libellé et du cadenas, dérivée de la géométrie et
/// partagée par le rendu et le hit-testing pour qu'ils coïncident toujours :
/// libellé centré au-dessus de la ligne d'entrée, cadenas à sa droite.
/// </summary>
internal readonly record struct RiskRewardLayout(Rect Outer, double EntryY, Rect Label, Rect LockButton, string[] Lines)
{
    public const double LockButtonSize = 20;
    public const double LabelGap = 10;
    private const double ButtonGap = 6;
    private const double LabelFontSize = 11;
    private const int MeasureCacheLimit = 64;

    private static readonly Dictionary<string, Size> Measured = new(StringComparer.Ordinal);

    public static RiskRewardLayout Compute(ManualRiskReward rr, Func<ChartPoint, Point> toPixel)
    {
        var outer = new Rect(
            toPixel(rr.ControlPoint(ManualRiskReward.TopLeft)),
            toPixel(rr.ControlPoint(ManualRiskReward.BottomRight)));
        double entryY = toPixel(new ChartPoint(rr.StartTimestampNs, rr.EntryFixed)).Y;
        string[] lines = RiskRewardFormatter.Lines(rr);
        Size size = Measure(string.Join('\n', lines));

        // Le bloc libellé + cadenas est centré ; le libellé reste au-dessus de la ligne d'entrée.
        double blockWidth = size.Width + ButtonGap + LockButtonSize;
        double left = outer.Center.X - blockWidth / 2;
        var label = new Rect(left, entryY - LabelGap - size.Height, size.Width, size.Height);
        var button = new Rect(label.Right + ButtonGap, label.Top, LockButtonSize, LockButtonSize);
        return new RiskRewardLayout(outer, entryY, label, button, lines);
    }

    private static Size Measure(string text)
    {
        if (Measured.TryGetValue(text, out Size cached)) return cached;
        if (Measured.Count >= MeasureCacheLimit) Measured.Clear();
        FormattedText formatted = CreateText(text, Colors.White);
        var size = new Size(formatted.Width, formatted.Height);
        Measured[text] = size;
        return size;
    }

    internal static FormattedText CreateText(string text, Color color) => new(
        text,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface("Inter"),
        LabelFontSize,
        new SolidColorBrush(color));
}
