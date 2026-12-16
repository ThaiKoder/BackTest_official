using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class DrawingToolsBarTests
{
    [AvaloniaFact]
    public void Replay_Bar_Hosts_Line_Rectangle_Rr_And_Fibonacci_On_The_Right_All_Enabled()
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
            var bar = window.FindControl<Border>("ReplayControlBar")!;
            var tools = window.FindControl<StackPanel>("DrawingToolsBar")!;
            var line = window.FindControl<Button>("LineToolButton")!;
            var rectangle = window.FindControl<Button>("RectangleToolButton")!;
            var rr = window.FindControl<Button>("RiskRewardToolButton")!;
            var fibonacci = window.FindControl<Button>("FibonacciToolButton")!;

            Assert.Same(bar, tools.FindAncestorOfType<Border>());
            Assert.Equal([line, rectangle, rr, fibonacci], tools.Children.Cast<Button>());
            Assert.Equal(Avalonia.Controls.Dock.Right, DockPanel.GetDock(tools));
            Assert.True(line.IsEnabled);
            Assert.True(rectangle.IsEnabled);
            Assert.True(rr.IsEnabled);
            Assert.True(fibonacci.IsEnabled);
            Assert.All([line, rectangle, rr, fibonacci], b => Assert.NotNull(ToolTip.GetTip(b)));
            // À droite des commandes de Replay existantes.
            var replay = window.FindControl<Button>("PlayButton")!;
            Assert.True(
                Avalonia.VisualExtensions.TranslatePoint(line, new Avalonia.Point(), window)!.Value.X >
                Avalonia.VisualExtensions.TranslatePoint(replay, new Avalonia.Point(), window)!.Value.X);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Line_Button_Toggles_The_Tool_And_Its_Active_Appearance_Without_Pausing_Replay()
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
            var line = window.FindControl<Button>("LineToolButton")!;
            CandleChartControl chart = window.AttachedChart!;

            line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(chart.IsLineToolActive);
            Assert.Contains("active", line.Classes);

            chart.Test_Manual.CancelInteraction();   // équivalent d'un clic droit ou d'Échap
            Dispatcher.UIThread.RunJobs();
            Assert.False(chart.IsLineToolActive);
            Assert.DoesNotContain("active", line.Classes);

            line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(chart.IsLineToolActive);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Rectangle_Button_Activates_Its_Tool_And_Only_One_Tool_Is_Active_At_A_Time()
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
            var line = window.FindControl<Button>("LineToolButton")!;
            var rectangle = window.FindControl<Button>("RectangleToolButton")!;
            CandleChartControl chart = window.AttachedChart!;

            rectangle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(chart.IsRectangleToolActive);
            Assert.Contains("active", rectangle.Classes);
            Assert.DoesNotContain("active", line.Classes);

            line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));   // bascule directe sans clic intermédiaire
            Assert.True(chart.IsLineToolActive);
            Assert.False(chart.IsRectangleToolActive);
            Assert.Contains("active", line.Classes);
            Assert.DoesNotContain("active", rectangle.Classes);

            line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(chart.ActiveDrawingTool);
            Assert.DoesNotContain("active", line.Classes);

            var rr = window.FindControl<Button>("RiskRewardToolButton")!;
            rr.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(chart.IsRiskRewardToolActive);
            Assert.Contains("active", rr.Classes);
            rectangle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(chart.IsRiskRewardToolActive);
            Assert.DoesNotContain("active", rr.Classes);
            Assert.True(chart.IsRectangleToolActive);
            rr.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            rr.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(chart.ActiveDrawingTool);

            var fibonacci = window.FindControl<Button>("FibonacciToolButton")!;
            fibonacci.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(chart.IsFibonacciToolActive);
            Assert.Contains("active", fibonacci.Classes);
            rr.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));   // bascule directe vers un autre outil
            Assert.False(chart.IsFibonacciToolActive);
            Assert.DoesNotContain("active", fibonacci.Classes);
            fibonacci.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            fibonacci.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(chart.ActiveDrawingTool);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
