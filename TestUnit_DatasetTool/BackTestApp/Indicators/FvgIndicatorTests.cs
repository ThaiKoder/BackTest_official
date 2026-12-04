using Avalonia.Headless.XUnit;
using BacktestApp.Indicators;

namespace DatasetToolTest.BackTestApp.Indicators;

public sealed class FvgIndicatorTests
{
    private const long Minute = 60_000_000_000L;

    [AvaloniaFact]
    public void Rising_Three_Candle_Structure_Creates_A_Bullish_Gap()
    {
        var indicator = new FvgIndicator("FVG");

        Add(indicator, 0 * Minute, high: 100, low: 90);
        Add(indicator, 1 * Minute, high: 110, low: 100);
        Add(indicator, 2 * Minute, high: 120, low: 105);

        var zone = Assert.Single(indicator.Zones);
        Assert.True(zone.IsBullish);
        Assert.Equal(1 * Minute, zone.AnchorTs);
        Assert.Equal(21 * Minute, zone.EndTs);
        Assert.Equal(100, zone.Low);
        Assert.Equal(105, zone.High);
    }

    [AvaloniaFact]
    public void Falling_Three_Candle_Structure_Creates_A_Bearish_Gap()
    {
        var indicator = new FvgIndicator("FVG");

        Add(indicator, 0 * Minute, high: 120, low: 110);
        Add(indicator, 1 * Minute, high: 110, low: 100);
        Add(indicator, 2 * Minute, high: 105, low: 90);

        var zone = Assert.Single(indicator.Zones);
        Assert.False(zone.IsBullish);
        Assert.Equal(105, zone.Low);
        Assert.Equal(110, zone.High);
    }

    [AvaloniaTheory]
    [InlineData(100, 90, 110, 100, 120, 100)] // structure haussière sans gap strict
    [InlineData(100, 90, 95, 80, 120, 105)]   // gap sans structure haussière
    public void Invalid_Structures_Do_Not_Create_A_Zone(
        long high1,
        long low1,
        long high2,
        long low2,
        long high3,
        long low3)
    {
        var indicator = new FvgIndicator("FVG");

        Add(indicator, 0 * Minute, high1, low1);
        Add(indicator, 1 * Minute, high2, low2);
        Add(indicator, 2 * Minute, high3, low3);

        Assert.Empty(indicator.Zones);
    }

    [AvaloniaFact]
    public void Price_Scale_Is_Applied_To_Zone_Bounds()
    {
        var indicator = new FvgIndicator("FVG");

        Add(indicator, 0 * Minute, high: 10_000, low: 9_000, priceScale: 100);
        Add(indicator, 1 * Minute, high: 11_000, low: 10_000, priceScale: 100);
        Add(indicator, 2 * Minute, high: 12_000, low: 10_500, priceScale: 100);

        var zone = Assert.Single(indicator.Zones);
        Assert.Equal(100, zone.Low);
        Assert.Equal(105, zone.High);
    }

    [AvaloniaFact]
    public void Reset_Removes_Zones_And_Candle_History()
    {
        var indicator = new FvgIndicator("FVG");
        Add(indicator, 0 * Minute, high: 100, low: 90);
        Add(indicator, 1 * Minute, high: 110, low: 100);
        Add(indicator, 2 * Minute, high: 120, low: 105);
        Assert.Single(indicator.Zones);

        indicator.Reset();
        Add(indicator, 3 * Minute, high: 120, low: 105);

        Assert.Empty(indicator.Zones);
    }

    private static void Add(
        FvgIndicator indicator,
        long timestamp,
        long high,
        long low,
        double priceScale = 1)
    {
        indicator.OnCandle(
            timestamp,
            open: low,
            high,
            low,
            close: high,
            volume: 1,
            sym: 1,
            priceScale);
    }
}
