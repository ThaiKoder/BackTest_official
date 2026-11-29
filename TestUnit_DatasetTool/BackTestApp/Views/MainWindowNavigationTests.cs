using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class MainWindowNavigationTests
{
    [AvaloniaFact]
    public void Timeframe_Selector_Switches_Chart_And_Visible_Label()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        BinaryTimeframeConverter.Convert(
            data.DirectoryPath,
            data.PathFor("timeframes"),
            [3]);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "TimeframeSelector");

            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("3m", selector.SelectedItem?.ToString());
            Assert.Equal(4, window.AttachedChart!.Test_GetRingCandles().Count);
            TextBlock label = Assert.Single(
                window.GetVisualDescendants().OfType<TextBlock>(),
                textBlock => textBlock.Name == "ChartTimeframeText");
            Assert.Equal("3 minutes", label.Text);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Timeframe_Selector_Opens_When_Clicked_In_Custom_Header()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 10);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "TimeframeSelector");
            Point clickPoint = selector.TranslatePoint(
                new Point(selector.Bounds.Width - 8, selector.Bounds.Height / 2),
                window)!.Value;

            window.MouseDown(clickPoint, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(clickPoint, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.True(selector.IsDropDownOpen);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Navigation_Buttons_Drive_The_Real_Chart_Control()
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
            var initial = chart.Test_GetRingCandles().Select(x => x.Ts).ToArray();
            Assert.NotEmpty(initial);

            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            var next = Assert.Single(buttons, button => button.Name == "NextButton");
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, next));
            var afterNext = chart.Test_GetRingCandles().Select(x => x.Ts).ToArray();
            Assert.NotEqual(initial, afterNext);

            var previous = Assert.Single(buttons, button => button.Name == "PreviousButton");
            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, previous));
            Assert.Equal(initial, chart.Test_GetRingCandles().Select(x => x.Ts));

            var jumpToDate = Assert.Single(
                buttons,
                button => button.Name == "JumpToDateButton");
            jumpToDate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, jumpToDate));

            Assert.Equal(0, chart.Test_CurrentFileIndex);
            Assert.Equal(2_000, chart.Test_WindowStart);

            var afterJump = chart.Test_GetRingCandles().ToArray();
            Assert.Equal(
                expected.Skip(2_000).Take(afterJump.Length).Select(candle => candle.Ts),
                afterJump.Select(candle => candle.Ts));
            Assert.Equal(afterJump.Length, afterJump.Select(candle => candle.Ts).Distinct().Count());

            Dispatcher.UIThread.RunJobs();
            var viewAfterJump = chart.Test_GetViewState();
            Assert.True(viewAfterJump.XInited);
            Assert.True(viewAfterJump.YInited);

            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, next));
            Dispatcher.UIThread.RunJobs();
            var afterNextFromJump = chart.Test_GetRingCandles().ToArray();
            Assert.True(afterNextFromJump[0].Ts > afterJump[0].Ts);
            var viewAfterNext = chart.Test_GetViewState();
            Assert.Equal(viewAfterJump.CenterTimeSec, viewAfterNext.CenterTimeSec);
            Assert.Equal(viewAfterJump.SecondsPerPixel, viewAfterNext.SecondsPerPixel);
            Assert.Equal(viewAfterJump.PricePerPixel, viewAfterNext.PricePerPixel);
            Assert.True(viewAfterNext.XInited);
            Assert.True(viewAfterNext.YInited);

            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, previous));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(afterJump, chart.Test_GetRingCandles());
            var viewAfterPrevious = chart.Test_GetViewState();
            Assert.Equal(viewAfterJump.CenterTimeSec, viewAfterPrevious.CenterTimeSec);
            Assert.Equal(viewAfterJump.SecondsPerPixel, viewAfterPrevious.SecondsPerPixel);
            Assert.Equal(viewAfterJump.PricePerPixel, viewAfterPrevious.PricePerPixel);
            Assert.True(viewAfterPrevious.XInited);
            Assert.True(viewAfterPrevious.YInited);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
