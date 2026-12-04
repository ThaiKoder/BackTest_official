using BacktestApp.Controls;

namespace TestUnit_DatasetTool.BackTestApp.Controls;

public sealed class ChartTimeViewportTests
{
    [Fact]
    public void PanPixels_Updates_The_Shared_Center_Once()
    {
        var viewport = new ChartTimeViewport();
        int changes = 0;
        viewport.Changed += (_, _) => changes++;
        viewport.Set(centerTimeSec: 1_000, secondsPerPixel: 2);
        changes = 0;

        viewport.PanPixels(25);

        Assert.Equal(950, viewport.CenterTimeSec);
        Assert.Equal(2, viewport.SecondsPerPixel);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Invalid_Scale_Is_Rejected()
    {
        var viewport = new ChartTimeViewport();

        Assert.Throws<ArgumentOutOfRangeException>((Action)(() =>
            viewport.Set(1_000, secondsPerPixel: 0)));
    }
}
