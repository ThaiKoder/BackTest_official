using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using LucideAvalonia;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionStudioTests
{
    [AvaloniaFact]
    public void Header_Button_Is_Placed_Immediately_After_Indicator_Button()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button indicators = window.FindControl<Button>("IndicatorMenuButton")!;
            Button priceAction = window.FindControl<Button>("PriceActionButton")!;
            StackPanel parent = Assert.IsType<StackPanel>(indicators.Parent);

            Assert.Equal(parent.Children.IndexOf(indicators) + 1,
                parent.Children.IndexOf(priceAction));
            Assert.Equal("Workflow", priceAction.GetVisualDescendants()
                .OfType<Lucide>().Single().Icon.ToString());
            Assert.Equal("Open Price Action Studio",
                Avalonia.Automation.AutomationProperties.GetName(priceAction));
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Price_Action_Button_Opens_A_Single_Resizable_Manager_With_Only_PatternBuilder()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button button = window.FindControl<Button>("PriceActionButton")!;

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            PriceActionManagerWindow manager = Assert.IsType<PriceActionManagerWindow>(
                Assert.Single(window.OwnedWindows));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Single(window.OwnedWindows);
            Assert.True(manager.CanResize);
            Assert.Equal("Price Action Studio", manager.Title);
            var builder = Assert.IsType<PriceActionPatternBuilderCanvas>(manager.Content);
            Assert.True(builder.IsEffectivelyVisible);
            Assert.Same(window.AttachedChart, builder.MarketChart!());
            Assert.Empty(manager.GetVisualDescendants().OfType<TabControl>());
            Assert.Single(builder.Sequence.Candles);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
