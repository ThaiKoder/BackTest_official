using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>
/// The chart shows dates in UTC, the time of the market data, unless another display zone is
/// chosen in the chart settings; the zone only changes the display, never the data read.
/// </summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class ChartTimeZoneTests
{
    private static readonly TimeZoneInfo NewYork = ChartTimeZones.Resolve("America/New_York");

    private static long Ns(int year, int month, int day, int hour, int minute = 0) =>
        new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;

    private static double Sec(int year, int month, int day, int hour, int minute = 0) =>
        Ns(year, month, day, hour, minute) / 1_000_000_000d;

    [AvaloniaFact]
    public void Chart_And_Shared_Viewport_Show_Utc_By_Default()
    {
        var chart = new CandleChartControl();
        Assert.Same(TimeZoneInfo.Utc, chart.DisplayTimeZone);
        Assert.Same(TimeZoneInfo.Utc, new ChartTimeViewport().TimeZone);
        Assert.Equal(ChartTimeZones.UtcId, ChartTimeZones.Default.Id);

        // The Sunday open of the trades sample (23:00 UTC) is labelled as such, without any shift.
        Assert.Equal("dim. 1 Nov. 2026 23:00", CandleChartControl.FormatCrosshairDate(Ns(2026, 11, 1, 23)));
        Assert.Equal("dim. 1 Nov. 2026 23:00", CandleChartControl.FormatXAxisLabel(Sec(2026, 11, 1, 23), 3600));
    }

    [Fact]
    public void Labels_Follow_The_Display_Zone_Including_Daylight_Saving()
    {
        // November: New York is UTC-5; July: UTC-4.
        Assert.Equal("dim. 1 Nov. 2026 18:00",
            CandleChartControl.FormatCrosshairDate(Ns(2026, 11, 1, 23), NewYork));
        Assert.Equal("mer. 1 Jul. 2026 08:00",
            CandleChartControl.FormatXAxisLabel(Sec(2026, 7, 1, 12), 3600, NewYork));
        Assert.Equal("mer. 1 Jul. 2026 14:00",
            CandleChartControl.FormatXAxisLabel(Sec(2026, 7, 1, 12), 3600, ChartTimeZones.Resolve("Europe/Paris")));
    }

    [Fact]
    public void Utc_Ticks_Stay_On_Whole_Utc_Steps()
    {
        double start = Sec(2026, 11, 2, 12, 17);
        Assert.Equal(Sec(2026, 11, 2, 0), ChartAxisValueFormatter.AlignTickDown(start, 86_400, TimeZoneInfo.Utc));
        Assert.Equal(Sec(2026, 11, 2, 12, 15), ChartAxisValueFormatter.AlignTickDown(start, 300, TimeZoneInfo.Utc));
        Assert.Equal(Sec(2026, 11, 3, 0), ChartAxisValueFormatter.NextTick(Sec(2026, 11, 2, 0), 86_400, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Daily_Ticks_Fall_On_Local_Midnight_Across_A_Clock_Change()
    {
        // Midnight in New York, before and after the spring change of 8 March 2026.
        double tick = ChartAxisValueFormatter.AlignTickDown(Sec(2026, 3, 7, 12), 86_400, NewYork);
        Assert.Equal(Sec(2026, 3, 7, 5), tick);
        tick = ChartAxisValueFormatter.NextTick(tick, 86_400, NewYork);
        Assert.Equal(Sec(2026, 3, 8, 5), tick);
        tick = ChartAxisValueFormatter.NextTick(tick, 86_400, NewYork);
        Assert.Equal(Sec(2026, 3, 9, 4), tick);
        Assert.EndsWith(" 00:00", CandleChartControl.FormatXAxisLabel(tick, 86_400, NewYork));
    }

    [Theory]
    [InlineData(2026, 3, 8)]
    [InlineData(2026, 11, 1)]
    public void Hourly_Ticks_Always_Move_Forward_On_Whole_Local_Hours(int year, int month, int day)
    {
        double tick = ChartAxisValueFormatter.AlignTickDown(Sec(year, month, day, 0, 30), 3600, NewYork);
        for (int i = 0; i < 30; i++)
        {
            Assert.EndsWith(":00", CandleChartControl.FormatXAxisLabel(tick, 3600, NewYork));
            double next = ChartAxisValueFormatter.NextTick(tick, 3600, NewYork);
            Assert.InRange(next - tick, 3600, 7200);
            tick = next;
        }
    }

    [Fact]
    public void Viewport_Signals_A_Zone_Change_Once()
    {
        var viewport = new ChartTimeViewport();
        int changes = 0;
        viewport.Changed += (_, _) => changes++;
        viewport.SetTimeZone(TimeZoneInfo.Utc);
        Assert.Equal(0, changes);
        viewport.SetTimeZone(NewYork);
        viewport.SetTimeZone(NewYork);
        Assert.Equal(1, changes);
        Assert.Same(NewYork, viewport.TimeZone);
        Assert.Throws<ArgumentNullException>(() => viewport.SetTimeZone(null!));
    }

    [Fact]
    public void Every_Choice_Resolves_And_Wall_Times_Convert_To_Utc()
    {
        foreach (var choice in ChartTimeZones.Choices)
            Assert.NotNull(ChartTimeZones.Resolve(choice.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChartTimeZones.Resolve("Mars/Olympus"));
        Assert.Equal("UTC", ChartTimeZones.DisplayName(TimeZoneInfo.Utc));
        Assert.Equal("America/New_York", ChartTimeZones.DisplayName(NewYork));

        Assert.Equal(new DateTime(2026, 7, 1, 13, 30, 0, DateTimeKind.Utc),
            ChartTimeZones.ToUtc(new DateTime(2026, 7, 1, 9, 30, 0), NewYork));
        // 02:30 does not exist on 8 March 2026 in New York: it is read as 03:30 EDT.
        Assert.Equal(new DateTime(2026, 3, 8, 7, 30, 0, DateTimeKind.Utc),
            ChartTimeZones.ToUtc(new DateTime(2026, 3, 8, 2, 30, 0), NewYork));
        Assert.Equal(new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Utc),
            ChartTimeZones.ToUtc(new DateTime(2026, 3, 8, 2, 30, 0), TimeZoneInfo.Utc));
    }

    [AvaloniaFact]
    public async Task Settings_Zone_Drives_The_Chart_Labels_And_Jump_To_Date()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(
            fileCount: 2,
            candlesPerFile: 7_000,
            firstDateOverride: new DateOnly(2010, 7, 4));
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = Assert.IsType<CandleChartControl>(window.AttachedChart);
            Assert.Same(TimeZoneInfo.Utc, chart.DisplayTimeZone);

            ComboBox selector = window.FindControl<ComboBox>("ChartTimeZoneSelector")!;
            Assert.Equal(ChartTimeZones.UtcId, Assert.IsType<ChartTimeZoneChoice>(selector.SelectedItem).Id);
            selector.SelectedItem = ChartTimeZones.Choices.Single(choice => choice.Id == "America/New_York");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("America/New_York", ChartTimeZones.DisplayName(chart.DisplayTimeZone));
            Assert.Same(chart.TimeViewport, window.FindControl<CvdChartControl>("CvdChart")!.TimeViewport);

            var jump = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "JumpToDateButton");
            jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, jump));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<JumpToDateWindow>());
            Assert.Equal("TIME (America/New_York)", dialog.FindControl<TextBlock>("TimeLabel")!.Text);
            dialog.FindControl<Calendar>("DateCalendar")!.SelectedDate = new DateTime(2010, 7, 6);
            dialog.FindControl<TimePicker>("JumpTimePicker")!.SelectedTime = TimeSpan.FromHours(12);
            var validate = dialog.FindControl<Button>("ValidateButton")!;
            validate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, validate));
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();

            // 12:00 in New York in July is 16:00 UTC: the data read is the UTC candle of that instant.
            long targetNs = Ns(2010, 7, 6, 16);
            var ring = chart.Test_GetRingCandles().ToArray();
            Assert.Contains(ring, candle => candle.Ts == targetNs);
            Assert.Contains(expected, candle => candle.Ts == targetNs);
            Assert.Equal("Jumped to 06/07/2010 12:00 America/New_York.",
                window.FindControl<TextBlock>("DatasetStatusText")!.Text);
            Assert.Equal("mar. 6 Jul. 2010 12:00", CandleChartControl.FormatCrosshairDate(targetNs, chart.DisplayTimeZone));

            selector.SelectedItem = ChartTimeZones.Default;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(TimeZoneInfo.Utc, chart.DisplayTimeZone);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
