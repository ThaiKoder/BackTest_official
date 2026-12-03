using Avalonia.Headless.XUnit;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class ReplayPlaybackControllerTests
{
    [AvaloniaTheory]
    [InlineData(0.2, 5.0)]
    [InlineData(0.5, 2.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.0, 0.5)]
    [InlineData(5.0, 0.2)]
    [InlineData(10.0, 0.1)]
    [InlineData(100.0, 0.01)]
    public void Speed_Defines_The_Number_Of_Next_Steps_Per_Second(
        double speed,
        double expectedSeconds)
    {
        using var controller = new ReplayPlaybackController(() => true);

        controller.SetSpeed(speed);

        Assert.Equal(expectedSeconds, controller.Interval.TotalSeconds, precision: 6);
    }

    [AvaloniaFact]
    public void Playback_Reuses_Next_Until_It_Cannot_Advance_Then_Pauses()
    {
        int advances = 0;
        using var controller = new ReplayPlaybackController(
            () => ++advances < 3);

        controller.Start();
        controller.AdvanceOnce();
        controller.AdvanceOnce();

        Assert.True(controller.IsPlaying);
        Assert.Equal(2, advances);

        controller.AdvanceOnce();

        Assert.False(controller.IsPlaying);
        Assert.Equal(3, advances);
    }

    [AvaloniaFact]
    public void Speed_Rejects_Values_Outside_The_Visible_Range()
    {
        using var controller = new ReplayPlaybackController(() => true);

        Assert.Throws<ArgumentOutOfRangeException>(() => controller.SetSpeed(0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.SetSpeed(101));
    }
}
