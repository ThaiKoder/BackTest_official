using Avalonia.Headless.XUnit;
using BacktestApp.Indicators;
using System.Globalization;

namespace DatasetToolTest.BackTestApp.Indicators;

public sealed class SilverBulletIfvgTargetIndicatorTests
{
    [AvaloniaFact]
    public void Bearish_Setup_Reaches_The_Opposite_Session_Extreme()
    {
        var indicator = CreateCompletedBearishSetup(hitStopLoss: false);

        var setup = Assert.IsType<SilverBulletIfvgTargetIndicator.SetupSnapshot>(
            indicator.CurrentSetup);
        Assert.Equal(1, indicator.SetupCount);
        Assert.True(setup.IsDone);
        Assert.True(setup.SweptHigh);
        Assert.False(setup.SweptLow);
        Assert.Equal(115, setup.SessionHigh);
        Assert.Equal(95, setup.SessionLow);
        Assert.True(setup.HasFirstIfvg);
        Assert.True(setup.HasStopLoss);
        Assert.Equal(120, setup.StopLossPrice);
        Assert.True(setup.TargetReached);
        Assert.False(setup.StopLossHit);
        Assert.Equal(95, setup.TargetPrice);
    }

    [AvaloniaFact]
    public void Stop_Loss_Wins_When_Stop_And_Target_Are_Touched_On_The_Same_Candle()
    {
        var indicator = CreateCompletedBearishSetup(hitStopLoss: true);

        var setup = Assert.IsType<SilverBulletIfvgTargetIndicator.SetupSnapshot>(
            indicator.CurrentSetup);
        Assert.True(setup.IsDone);
        Assert.True(setup.StopLossHit);
        Assert.False(setup.TargetReached);
    }

    [AvaloniaFact]
    public void A_Candle_Sweeping_Both_Sides_Does_Not_Start_A_Setup_Direction()
    {
        var indicator = CreateIndicatorWithClosedSession();

        Add(indicator, "2026-01-05T22:01:00Z", high: 120, low: 90);

        var setup = Assert.IsType<SilverBulletIfvgTargetIndicator.SetupSnapshot>(
            indicator.CurrentSetup);
        Assert.False(setup.SweptHigh);
        Assert.False(setup.SweptLow);
        Assert.False(setup.HasFirstIfvg);
    }

    [AvaloniaFact]
    public void Reset_Removes_All_Setups_And_Active_State()
    {
        var indicator = CreateCompletedBearishSetup(hitStopLoss: false);

        indicator.Reset();

        Assert.Equal(0, indicator.SetupCount);
        Assert.Null(indicator.CurrentSetup);
    }

    private static SilverBulletIfvgTargetIndicator CreateCompletedBearishSetup(bool hitStopLoss)
    {
        var indicator = CreateIndicatorWithClosedSession();

        Add(indicator, "2026-01-05T22:01:00Z", high: 120, low: 110); // sweep high
        Add(indicator, "2026-01-05T22:02:00Z", high: 115, low: 105);
        Add(indicator, "2026-01-05T22:03:00Z", high: 100, low: 90);  // bearish FVG
        Add(indicator, "2026-01-05T22:04:00Z", high: 105, low: 95);  // FVG touch

        if (hitStopLoss)
            Add(indicator, "2026-01-05T22:05:00Z", high: 120, low: 90);
        else
            Add(indicator, "2026-01-05T22:05:00Z", high: 110, low: 90);

        return indicator;
    }

    private static SilverBulletIfvgTargetIndicator CreateIndicatorWithClosedSession()
    {
        var indicator = new SilverBulletIfvgTargetIndicator();
        Add(indicator, "2026-01-05T21:00:00Z", high: 110, low: 100);
        Add(indicator, "2026-01-05T21:59:00Z", high: 115, low: 95);
        Add(indicator, "2026-01-05T22:00:00Z", high: 110, low: 100);
        return indicator;
    }

    private static void Add(
        SilverBulletIfvgTargetIndicator indicator,
        string timestamp,
        long high,
        long low)
    {
        indicator.OnCandle(
            Ts(timestamp),
            open: low,
            high,
            low,
            close: high,
            volume: 1,
            sym: 1,
            priceScale: 1);
    }

    private static long Ts(string value)
        => DateTimeOffset.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            .ToUnixTimeSeconds() * 1_000_000_000L;
}
