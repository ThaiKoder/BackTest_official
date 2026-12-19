using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using LucideAvalonia;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class IndicatorManagementTests
{
    [Fact]
    public void Catalog_Has_Unique_Keys_And_A_Factory_For_Each_Chart_Indicator()
    {
        Assert.Equal(
            ChartIndicatorCatalog.Definitions.Count,
            ChartIndicatorCatalog.Definitions
                .Select(definition => definition.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count());
        Assert.All(
            ChartIndicatorCatalog.Definitions.Where(definition =>
                definition.Placement == ChartIndicatorPlacement.Chart),
            definition => Assert.NotNull(definition.CreateGraphIndicator));

        string[] legacySessionKeys =
        [
            "session-asian",
            "session-london",
            "session-ny-am",
            "session-london-ny",
            "session-overnight"
        ];
        Assert.DoesNotContain(
            ChartIndicatorCatalog.Definitions,
            definition => legacySessionKeys.Contains(definition.Key));
    }

    [AvaloniaFact]
    public void Active_Indicator_List_Scrolls_And_Can_Be_Minimized()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            foreach (ChartIndicatorDefinition definition in
                     ChartIndicatorCatalog.Definitions.Where(definition =>
                         definition.Placement == ChartIndicatorPlacement.Chart))
            {
                window.Test_ActivateIndicator(definition.Key);
            }
            Dispatcher.UIThread.RunJobs();
            ActiveIndicatorListControl list = window.FindControl<
                ActiveIndicatorListControl>("ChartActiveIndicators")!;
            ScrollViewer scroller = list.FindControl<ScrollViewer>("ItemsScroller")!;

            Assert.Equal(4, list.Test_ItemCount);
            Assert.Contains("Footprint", window.AttachedChart!.Test_ActiveIndicatorNames);
            Assert.Equal(120, scroller.MaxHeight);
            Assert.Equal(
                Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                scroller.VerticalScrollBarVisibility);

            list.FindControl<Button>("ToggleListButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Assert.True(list.Test_IsMinimized);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Indicators_Start_Empty_And_Can_Be_Added_Then_Removed_By_Placement()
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

            Assert.Empty(window.Test_ActiveIndicatorKeys);
            Assert.Empty(window.AttachedChart!.Test_ActiveIndicatorNames);
            Assert.Equal(
                "ChartNoAxesCombined",
                window.FindControl<Button>("IndicatorMenuButton")!
                    .GetVisualDescendants()
                    .OfType<Lucide>()
                    .Single()
                    .Icon.ToString());
            Assert.False(window.FindControl<DockableWorkspacePanel>(
                "ChartIndicatorPanel")!.IsVisible);

            window.Test_ActivateIndicator("fvg");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("fvg", window.Test_ActiveIndicatorKeys);
            Assert.Equal(["FVG"], window.AttachedChart.Test_ActiveIndicatorNames);
            Assert.Equal(1, window.FindControl<ActiveIndicatorListControl>(
                "ChartActiveIndicators")!.Test_ItemCount);

            window.Test_ActivateIndicator("cvd");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<DockableWorkspacePanel>(
                "ChartIndicatorPanel")!.IsVisible);
            Assert.Equal(1, window.FindControl<ActiveIndicatorListControl>(
                "PanelActiveIndicators")!.Test_ItemCount);

            window.Test_RemoveIndicator("fvg");
            window.Test_RemoveIndicator("cvd");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.Test_ActiveIndicatorKeys);
            Assert.Empty(window.AttachedChart.Test_ActiveIndicatorNames);
            Assert.False(window.FindControl<DockableWorkspacePanel>(
                "ChartIndicatorPanel")!.IsVisible);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Indicator_Panel_Can_Be_Collapsed_And_Floating_Window_Is_Resizable()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            window.Test_ActivateIndicator("cvd");
            Dispatcher.UIThread.RunJobs();
            DockableWorkspacePanel panel = window.FindControl<DockableWorkspacePanel>(
                "ChartIndicatorPanel")!;

            panel.FindControl<Button>("ToggleCollapseButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsChartIndicatorWorkspaceCollapsed);
            Assert.True(panel.IsVisible);
            Assert.False(panel.FindControl<ContentPresenter>(
                "PanelContentPresenter")!.IsVisible);

            panel.FindControl<Button>("ToggleCollapseButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsChartIndicatorWorkspaceCollapsed);
            Assert.True(window.FindControl<Grid>("ChartAndAxesGroup")!
                .RowDefinitions[2].Height.Value > 32);
            panel.FindControl<Button>("ToggleDetachButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Window floating = Assert.Single(window.OwnedWindows);
            Assert.True(floating.CanResize);
            Assert.Equal(SystemDecorations.Full, floating.SystemDecorations);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
