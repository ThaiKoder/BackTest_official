using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class StrategyReplayIntegrationTests
{
    private static void Click(Control root, string name)
    {
        var button = root.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == name);
        Assert.True(button.IsEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void VisualBacktest_FollowsReplayStepsForwardAndBack_AndDrawsOnTheChart()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = window.AttachedChart!;
            chart.Test_SetReplayCutoff(chart.Test_GetRingCandles()[9].Ts + 60L * MarketDataFormat.NanosecondsPerSecond - 1);
            var view = (StrategyBuilderView)window.FindControl<TabItem>("StrategyBuilderTab")!.Content!;

            Click(view, "NewStrategyButton");
            Click(view, "AddStepButton");
            Click(view, "AddValidationComparisonButton");
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");
            Assert.Null(chart.StrategyLayer);
            Click(view, "StartRunButton");
            var runner = view.Session!.Runner;
            Assert.Equal(10, runner.BarCount);
            Assert.NotNull(chart.StrategyLayer);

            Click(window, "NextButton");
            Click(window, "NextButton");
            Assert.Equal(12, runner.BarCount);
            Assert.Contains("12 bougie", view.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "RunStatus").Text);
            Click(window, "PreviousButton");
            Assert.Equal(11, runner.BarCount);

            Click(view, "StopRunButton");
            Assert.Null(view.Session);
            Assert.Null(chart.StrategyLayer);

            // Fast backtest: the contract file read up to the cursor, same bars as the window here.
            var file = chart.CaptureClosedFileHistory();
            Assert.Equal(chart.CaptureClosedHistory(), file);
            Assert.Equal(11, file.Length);
            Click(view, "FastRunButton");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (view.IsFastRunning && clock.Elapsed < TimeSpan.FromSeconds(30)) Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(11, view.DisplayedRunner!.BarCount);
            Assert.NotNull(chart.StrategyLayer);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
