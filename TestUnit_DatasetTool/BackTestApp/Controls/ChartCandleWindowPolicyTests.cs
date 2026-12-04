using BacktestApp.Controls;

namespace TestUnit_DatasetTool.BackTestApp.Controls;

public sealed class ChartCandleWindowPolicyTests
{
    [Fact]
    public void Default_Policy_Uses_Normal_Exceptional_And_Preload_Limits()
    {
        ChartCandleWindowPolicy policy = ChartCandleWindowPolicy.Default;

        Assert.Equal(1_024, policy.NormalVisibleCount);
        Assert.Equal(6_144, policy.MaximumVisibleCount);
        Assert.Equal(512, policy.PreloadCountPerSide);
        Assert.Equal(7_168, policy.LoadedCapacity);
    }

    [Theory]
    [InlineData(1_024, 5_120, true, 5_120)]
    [InlineData(2_048, 10_240, true, 1_024)]
    [InlineData(1_024, 15_360, true, 6_144)]
    [InlineData(2_048, 410, false, 410)]
    public void ResolveVisibleCountAfterTimeframeChange_Applies_The_Normal_And_Exceptional_Rules(
        double previousVisibleCount,
        double requestedVisibleCount,
        bool isFinerTimeframe,
        double expectedVisibleCount)
    {
        double result = ChartCandleWindowPolicy.Default.ResolveVisibleCountAfterTimeframeChange(
            previousVisibleCount,
            requestedVisibleCount,
            isFinerTimeframe);

        Assert.Equal(expectedVisibleCount, result);
    }

    [Fact]
    public void SecondsPerPixelForVisibleCount_Uses_The_Requested_Candle_Count()
    {
        double result = ChartCandleWindowPolicy.Default.SecondsPerPixelForVisibleCount(
            plotWidth: 1_200,
            candleDurationSeconds: 60,
            visibleCandleCount: 1_024);

        Assert.Equal(51.15, result, precision: 10);
    }
}
