using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using BacktestApp.Windowing;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class StrategyReplayIntegrationTests
{
    private static void Click(Control root, string name)
    {
        // The commands of the Strategy Builder's top bar live in its window's title bar.
        var controls = root.GetLogicalDescendants().Concat(root is StrategyBuilderView view ? view.TopBar.GetLogicalDescendants() : []);
        var button = controls.OfType<Button>().Single(b => b.Name == name);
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
            Click(window, "StrategyBuilderButton");
            var builder = Assert.Single(WindowManager.GetChildren(window).OfType<StrategyBuilderWindow>());
            var view = window.StrategyBuilder;
            Assert.Same(view, builder.Content);

            Click(view, "NewConstructionButton");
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
            Assert.Contains("12 bougie", view.TopBar.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "RunStatus").Text);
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

    [AvaloniaFact]
    public void SavedStrategy_IsAddedAsChartIndicatorDuplicatedAndRemoved()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        string storage = Path.Combine(data.DirectoryPath, "studio");
        var strategy = global::BacktestApp.Strategy.StrategyDocument.New("Indicateur") with
        {
            Steps = [TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.When("A",
                TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.CloseAbove(0))]
        };
        new global::BacktestApp.Strategy.StrategyDefinitionStore(storage).Save(strategy);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, null, storage);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = window.AttachedChart!;
            chart.Test_SetReplayCutoff(chart.Test_GetRingCandles()[9].Ts + 60L * MarketDataFormat.NanosecondsPerSecond - 1);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(chart.StrategyLayer);

            var indicators = window.Test_StrategyIndicators!;
            Guid instance = window.AddStrategyIndicator(strategy.Id)!.Value;
            Dispatcher.UIThread.RunJobs();
            string key = MainWindow.StrategyKeyPrefix + instance;
            var list = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            Assert.Contains(key, list.Test_ItemKeys);
            Assert.Contains("Indicateur [stratégie]", list.Test_ItemNames);
            Assert.NotNull(chart.StrategyLayer);
            var runner = indicators.Runner(instance)!;
            Assert.NotEmpty(runner.Attempts);
            Assert.Null(indicators.Problem(instance));

            window.Test_DuplicateIndicator(key);
            Assert.Equal(2, indicators.All.Count);
            foreach (var item in indicators.All.ToArray())
                window.Test_RemoveIndicator(MainWindow.StrategyKeyPrefix + item.InstanceId);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(indicators.All);
            Assert.DoesNotContain(list.Test_ItemKeys, k => k.StartsWith(MainWindow.StrategyKeyPrefix));
            Assert.Null(chart.StrategyLayer);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void AConstructionDefinedAsAPattern_IsAddedToTheMainChartsIndicators()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        string storage = Path.Combine(data.DirectoryPath, "studio");
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, null, storage);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = window.AttachedChart!;
            var view = window.StrategyBuilder;
            view.NewConstruction();
            view.SelectElement(Assert.Single(view.Current!.Space.ObjectList), false);
            Assert.Empty(view.CreateStepFromSelection("N"));
            view.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "StrategyNameInput").Text = "Construction graphique";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(view.PublishStrategy());
            Assert.Null(view.AddToIndicators());
            Assert.Contains(window.Test_StrategyIndicators!.All, i => i.StrategyId == view.Current!.Id);
            var list = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            Assert.Contains(list.Test_ItemNames, name => name.StartsWith("Construction graphique", StringComparison.Ordinal));
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
