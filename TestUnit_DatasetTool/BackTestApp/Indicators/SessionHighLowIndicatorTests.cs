using Avalonia.Headless.XUnit;
using BacktestApp.Indicators;
using System.Globalization;

namespace DatasetToolTest.BackTestApp.Indicators;

public sealed class SessionHighLowIndicatorTests
{
    [AvaloniaFact]
    public void Constructor_Rejects_Invalid_Configuration()
    {
        Assert.Throws<ArgumentException>(
            () => new SessionHighLowIndicator(" ", TimeSpan.FromHours(8), TimeSpan.FromHours(9)));
        Assert.Throws<ArgumentException>(
            () => new SessionHighLowIndicator("London", TimeSpan.FromHours(8), TimeSpan.FromHours(8)));
    }

    [AvaloniaFact]
    public void Same_Day_Session_Is_Start_Inclusive_And_End_Exclusive()
    {
        var indicator = new SessionHighLowIndicator(
            "London", TimeSpan.FromHours(8), TimeSpan.FromHours(10));

        Add(indicator, "2026-01-05T07:59:00Z", high: 999, low: 1);
        Add(indicator, "2026-01-05T08:00:00Z", high: 110, low: 100);
        Add(indicator, "2026-01-05T09:59:00Z", high: 120, low: 90);

        Assert.Equal(SessionHighLowIndicator.SessionState.In, indicator.CurrentOutput.State);
        Assert.False(indicator.CurrentOutput.HasLast);

        Add(indicator, "2026-01-05T10:00:00Z", high: 999, low: 1);

        var output = indicator.CurrentOutput;
        Assert.Equal(SessionHighLowIndicator.SessionState.Out, output.State);
        Assert.True(output.HasLast);
        Assert.Equal(120, output.LastHigh);
        Assert.Equal(90, output.LastLow);
        Assert.Equal(Ts("2026-01-05T08:00:00Z"), output.LastStartTs);
        Assert.Equal(Ts("2026-01-05T09:59:00Z"), output.LastEndTs);
    }

    [AvaloniaFact]
    public void Overnight_Session_Continues_Across_Midnight()
    {
        var indicator = new SessionHighLowIndicator(
            "Asian", TimeSpan.FromHours(21), TimeSpan.FromHours(8));

        Add(indicator, "2026-01-05T20:59:00Z", high: 999, low: 1);
        Add(indicator, "2026-01-05T21:00:00Z", high: 105, low: 95);
        Add(indicator, "2026-01-05T23:59:00Z", high: 115, low: 90);
        Add(indicator, "2026-01-06T07:59:00Z", high: 110, low: 85);
        Add(indicator, "2026-01-06T08:00:00Z", high: 999, low: 1);

        var output = indicator.CurrentOutput;
        Assert.True(output.HasLast);
        Assert.Equal(115, output.LastHigh);
        Assert.Equal(85, output.LastLow);
        Assert.Equal(Ts("2026-01-05T21:00:00Z"), output.LastStartTs);
        Assert.Equal(Ts("2026-01-06T07:59:00Z"), output.LastEndTs);
    }

    [AvaloniaFact]
    public void Closing_A_Second_Session_Shifts_Last_To_Previous()
    {
        var indicator = new SessionHighLowIndicator(
            "Session", TimeSpan.FromHours(8), TimeSpan.FromHours(9));

        Add(indicator, "2026-01-05T08:00:00Z", high: 110, low: 100);
        Add(indicator, "2026-01-05T09:00:00Z", high: 0, low: 0);
        Add(indicator, "2026-01-06T08:00:00Z", high: 210, low: 200);
        Add(indicator, "2026-01-06T09:00:00Z", high: 0, low: 0);

        var output = indicator.CurrentOutput;
        Assert.True(output.HasPrevious);
        Assert.Equal(110, output.PreviousHigh);
        Assert.Equal(100, output.PreviousLow);
        Assert.Equal(210, output.LastHigh);
        Assert.Equal(200, output.LastLow);
    }

    [AvaloniaFact]
    public void Reset_Clears_All_Accumulated_State()
    {
        var indicator = new SessionHighLowIndicator(
            "Session", TimeSpan.FromHours(8), TimeSpan.FromHours(9));
        Add(indicator, "2026-01-05T08:00:00Z", high: 110, low: 100);
        Add(indicator, "2026-01-05T09:00:00Z", high: 0, low: 0);

        indicator.Reset();

        var output = indicator.CurrentOutput;
        Assert.Equal(SessionHighLowIndicator.SessionState.Out, output.State);
        Assert.False(output.HasLast);
        Assert.False(output.HasPrevious);
    }

    private static void Add(
        SessionHighLowIndicator indicator,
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
