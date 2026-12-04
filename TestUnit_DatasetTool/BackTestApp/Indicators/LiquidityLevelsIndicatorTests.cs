using Avalonia.Headless.XUnit;
using BacktestApp.Indicators;
using System.Globalization;

namespace DatasetToolTest.BackTestApp.Indicators;

public sealed class LiquidityLevelsIndicatorTests
{
    [AvaloniaFact]
    public void New_Utc_Day_Publishes_Previous_Day_High_And_Low()
    {
        var indicator = new LiquidityLevelsIndicator();
        Add(indicator, "2026-01-05T10:00:00Z", high: 110, low: 90);
        Add(indicator, "2026-01-05T23:59:00Z", high: 120, low: 80);

        Add(indicator, "2026-01-06T00:00:00Z", high: 105, low: 95);

        var output = indicator.CurrentOutput;
        var pdh = Assert.IsType<LiquidityLevelsIndicator.LiquidityLevel>(output.Pdh);
        var pdl = Assert.IsType<LiquidityLevelsIndicator.LiquidityLevel>(output.Pdl);
        Assert.Equal(120, pdh.Price);
        Assert.Equal(80, pdl.Price);
        Assert.Equal(Ts("2026-01-05T23:59:00Z"), pdh.StartTs);
        Assert.Equal(pdh.StartTs + 12L * 60 * 60 * 1_000_000_000L, pdh.EndTs);
    }

    [AvaloniaFact]
    public void Leg_Rotations_Publish_Swing_High_And_Swing_Low()
    {
        var indicator = new LiquidityLevelsIndicator();
        Add(indicator, "2026-01-05T10:00:00Z", high: 100, low: 90);
        Add(indicator, "2026-01-05T10:01:00Z", high: 110, low: 100);
        Add(indicator, "2026-01-05T10:02:00Z", high: 120, low: 105);
        Add(indicator, "2026-01-05T10:03:00Z", high: 115, low: 95);

        var swingHigh = Assert.IsType<LiquidityLevelsIndicator.LiquidityLevel>(
            indicator.CurrentOutput.LastSwingHigh);
        Assert.Equal(120, swingHigh.Price);
        Assert.Equal(Ts("2026-01-05T10:02:00Z"), swingHigh.StartTs);

        Add(indicator, "2026-01-05T10:04:00Z", high: 100, low: 80);
        Add(indicator, "2026-01-05T10:05:00Z", high: 110, low: 90);

        var swingLow = Assert.IsType<LiquidityLevelsIndicator.LiquidityLevel>(
            indicator.CurrentOutput.LastSwingLow);
        Assert.Equal(80, swingLow.Price);
        Assert.Equal(Ts("2026-01-05T10:04:00Z"), swingLow.StartTs);
    }

    [AvaloniaFact]
    public void Price_Scale_Is_Applied_To_All_Levels()
    {
        var indicator = new LiquidityLevelsIndicator();
        Add(indicator, "2026-01-05T23:59:00Z", high: 12_000, low: 8_000, priceScale: 100);
        Add(indicator, "2026-01-06T00:00:00Z", high: 10_000, low: 9_000, priceScale: 100);

        Assert.Equal(120, indicator.CurrentOutput.Pdh!.Price);
        Assert.Equal(80, indicator.CurrentOutput.Pdl!.Price);
    }

    [AvaloniaFact]
    public void Reset_Clears_Daily_And_Swing_Levels()
    {
        var indicator = new LiquidityLevelsIndicator();
        Add(indicator, "2026-01-05T23:59:00Z", high: 120, low: 80);
        Add(indicator, "2026-01-06T00:00:00Z", high: 100, low: 90);
        Assert.NotNull(indicator.CurrentOutput.Pdh);

        indicator.Reset();

        Assert.Null(indicator.CurrentOutput.Pdh);
        Assert.Null(indicator.CurrentOutput.Pdl);
        Assert.Null(indicator.CurrentOutput.LastSwingHigh);
        Assert.Null(indicator.CurrentOutput.LastSwingLow);
    }

    private static void Add(
        LiquidityLevelsIndicator indicator,
        string timestamp,
        long high,
        long low,
        double priceScale = 1)
    {
        indicator.OnCandle(
            Ts(timestamp),
            open: low,
            high,
            low,
            close: high,
            volume: 1,
            sym: 1,
            priceScale);
    }

    private static long Ts(string value)
        => DateTimeOffset.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            .ToUnixTimeSeconds() * 1_000_000_000L;
}
