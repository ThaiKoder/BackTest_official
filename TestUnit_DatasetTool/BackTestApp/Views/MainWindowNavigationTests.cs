using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using LucideAvalonia;
using MarketData.Core;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class MainWindowNavigationTests
{
    [AvaloniaFact]
    public void Existing_Interactive_Controls_Use_Global_Borderless_Rounded_Style()
    {
        var button = new Button { Content = "Action" };
        var comboBox = new ComboBox { ItemsSource = new[] { "Choice" }, SelectedIndex = 0 };
        var textBox = new TextBox { Text = "Value" };
        var numericInput = new NumericUpDown { Value = 1 };
        var content = new StackPanel
        {
            Children = { button, comboBox, textBox, numericInput }
        };
        var window = new Window { Content = content };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(new Thickness(0), button.BorderThickness);
            Assert.Equal(new CornerRadius(5), button.CornerRadius);
            Assert.Equal(new Thickness(0), comboBox.BorderThickness);
            Assert.Equal(new CornerRadius(5), comboBox.CornerRadius);
            Assert.Equal(new Thickness(0), textBox.BorderThickness);
            Assert.Equal(new CornerRadius(5), textBox.CornerRadius);
            Assert.Equal(new Thickness(0), numericInput.BorderThickness);
            Assert.Equal(new CornerRadius(5), numericInput.CornerRadius);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Chart_Header_Exposes_Dataset_And_Timeframe_Buttons_With_Vertical_Ohlcv()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        string source = data.PathFor("mbo-source.json");
        string datasetsRoot = data.PathFor("datasets");
        File.WriteAllText(source,
            "{\"hd\":{\"ts_event\":\"2026-12-01T00:00:00Z\"},\"open\":100,\"high\":110,\"low\":90,\"close\":105,\"volume\":10}");
        JsonDatasetImportResult imported = JsonDatasetImporter.Import(
            source, datasetsRoot, "mbo", CandleIntervalSpec.Create(1));
        LocalDatasetManifest manifest = imported.Manifest with
        {
            SourceSchema = "mbo",
            PrimarySymbol = "NQZ26"
        };
        File.WriteAllText(
            Path.Combine(imported.DatasetDirectory, JsonDatasetImporter.ManifestFileName),
            System.Text.Json.JsonSerializer.Serialize(manifest));
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath, datasetsRoot);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            ComboBox datasetSelector = window.FindControl<ComboBox>("DatasetSelector")!;
            Assert.True(datasetSelector.IsVisible);
            Assert.Contains("chart-selector", datasetSelector.Classes);
            Assert.Equal(new Thickness(0), datasetSelector.BorderThickness);
            Assert.Equal(new CornerRadius(5), datasetSelector.CornerRadius);

            datasetSelector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("NQ / NQZ26 (mbo 1s)", datasetSelector.SelectedItem?.ToString());
            StackPanel quickChoices = window.FindControl<StackPanel>("TimeframeQuickButtons")!;
            Assert.True(quickChoices.IsVisible);
            Assert.Same(datasetSelector.Parent, quickChoices.Parent);
            Assert.Equal(["1s"], quickChoices.Children.OfType<Button>()
                .Select(button => button.Content?.ToString()));

            StackPanel readout = window.FindControl<StackPanel>("CandleReadoutColumn")!;
            CandleChartControl chart = window.FindControl<CandleChartControl>("SkiaChart")!;
            Assert.False(readout.IsVisible);

            Rect plot = chart.Test_GetPlotRect();
            window.MouseMove(chart.TranslatePoint(plot.Center, window)!.Value, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.NotEmpty(chart.CandleReadoutText);
            Assert.True(readout.IsVisible);
            Assert.Equal(Orientation.Vertical, readout.Orientation);
            Assert.Equal(HorizontalAlignment.Left, readout.HorizontalAlignment);
            Assert.Equal(6, readout.Children.Count);

            Point axis = new(plot.Right + 1, plot.Center.Y);
            window.MouseMove(chart.TranslatePoint(axis, window)!.Value, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(chart.CandleReadoutText);
            Assert.False(readout.IsVisible);
            Assert.False(window.FindControl<Border>("SettingsPanel")!.IsVisible);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Header_Timeframe_Buttons_List_Available_Choices_And_Switch_The_Chart()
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

            StackPanel quickChoices = window.FindControl<StackPanel>("TimeframeQuickButtons")!;
            StackPanel headerControls = Assert.IsType<StackPanel>(quickChoices.Parent);
            ComboBox dataset = window.FindControl<ComboBox>("DatasetSelector")!;
            Assert.True(
                headerControls.Children.IndexOf(quickChoices) >
                headerControls.Children.IndexOf(dataset));
            Button[] buttons = quickChoices.Children.OfType<Button>().ToArray();
            Assert.Equal(
                ["1m", "3m"],
                buttons.Select(button => button.Content?.ToString()));
            Assert.Contains("active", buttons[0].Classes);
            Assert.DoesNotContain("active", buttons[1].Classes);
            Assert.Equal(dataset.Background, buttons[0].Background);
            Assert.Equal(dataset.BorderThickness, buttons[0].BorderThickness);
            Assert.Equal(dataset.CornerRadius, buttons[0].CornerRadius);
            Assert.Equal(dataset.Bounds.Height, buttons[0].Bounds.Height, precision: 3);

            buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buttons[1]));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(4, window.AttachedChart!.Test_GetRingCandles().Count);
            buttons = quickChoices.Children.OfType<Button>().ToArray();
            Assert.DoesNotContain("active", buttons[0].Classes);
            Assert.Contains("active", buttons[1].Classes);
            Assert.Equal("3 minutes", window.AttachedChart.TimeframeDisplayName);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Header_Buy_And_Sell_Open_The_Same_Drawn_Order_Ticket()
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

            Button sell = window.FindControl<Button>("SellOrderTicketButton")!;
            Button buy = window.FindControl<Button>("BuyOrderTicketButton")!;
            StackPanel timeframes = window.FindControl<StackPanel>(
                "TimeframeQuickButtons")!;
            StackPanel group = Assert.IsType<StackPanel>(timeframes.Parent);
            Assert.True(group.Children.IndexOf(sell) < group.Children.IndexOf(timeframes));
            Assert.True(group.Children.IndexOf(buy) < group.Children.IndexOf(timeframes));
            OrderTicketControl ticket = window.FindControl<OrderTicketControl>(
                "OrderTicket")!;
            Assert.False(ticket.IsVisible);

            sell.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, sell));
            Dispatcher.UIThread.RunJobs();
            Assert.True(ticket.IsVisible);
            Assert.Equal(SimulatedOrderSide.Sell, ticket.SelectedSide);

            buy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buy));
            Dispatcher.UIThread.RunJobs();
            Assert.True(ticket.IsVisible);
            Assert.Equal(SimulatedOrderSide.Buy, ticket.SelectedSide);
            Assert.Equal("BUY 1 MARKET", ticket.ActionLabel);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Order_Ticket_Submits_The_Existing_Market_Order_With_Optional_Exits()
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

            Button buy = window.FindControl<Button>("BuyOrderTicketButton")!;
            OrderTicketControl ticket = window.FindControl<OrderTicketControl>(
                "OrderTicket")!;
            buy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buy));
            Dispatcher.UIThread.RunJobs();
            Click(window, ticket, ticket.Test_TakeProfitTarget);
            Click(window, ticket, ticket.Test_StopLossTarget);
            Assert.True(ticket.IsTakeProfitEnabled);
            Assert.True(ticket.IsStopLossEnabled);
            Click(window, ticket, ticket.Test_ActionTarget);

            CandleChartControl chart = window.AttachedChart!;
            SimulatedOrder order = Assert.Single(chart.Test_SimulatedOrders);
            Assert.Equal(SimulatedOrderSide.Buy, order.Side);
            Assert.Equal(SimulatedOrderKind.Market, order.Kind);
            Assert.Equal(2, chart.Test_SimulatedOrderAxes.Count);
            Assert.False(ticket.IsVisible);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Limit_Ticket_Synchronizes_Input_And_Draft_Before_Confirmation()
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

            Button buy = window.FindControl<Button>("BuyOrderTicketButton")!;
            OrderTicketControl ticket = window.FindControl<OrderTicketControl>(
                "OrderTicket")!;
            CandleChartControl chart = window.AttachedChart!;
            buy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buy));
            Dispatcher.UIThread.RunJobs();
            Click(window, ticket, ticket.Test_LimitTarget);
            Assert.Equal(OrderTicketType.Limit, ticket.SelectedType);

            SimulatedOrder draft = Assert.Single(chart.Test_SimulatedOrders);
            Assert.Equal(SimulatedOrderStatus.Draft, draft.Status);
            Assert.Equal(chart.GetCurrentOrderPriceFixed(), draft.PriceFixed);
            Click(window, ticket, ticket.Test_TakeProfitTarget);
            Click(window, ticket, ticket.Test_StopLossTarget);
            Assert.Equal(2, chart.Test_SimulatedOrderAxes.Count);

            Point ticketHeader = ticket.TranslatePoint(
                ticket.Test_HeaderTarget,
                window)!.Value;
            Point movedTicketHeader = new(ticketHeader.X + 550, ticketHeader.Y);
            window.MouseDown(ticketHeader, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(movedTicketHeader, RawInputModifiers.LeftMouseButton);
            window.MouseUp(movedTicketHeader, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            SimulatedOrderAxis takeProfitAxis = chart.Test_SimulatedOrderAxes.Single(
                axis => axis.Kind == SimulatedOrderAxisKind.TakeProfit);
            var draftView = chart.Test_GetViewState();
            chart.Test_SetViewState(
                draftView.CenterTimeSec,
                draftView.SecondsPerPixel,
                takeProfitAxis.PriceFixed /
                (double)MarketDataFormat.FixedPointScale,
                pricePerPixel: 0.1);
            Dispatcher.UIThread.RunJobs();
            Point takeProfitClose = chart.TranslatePoint(
                chart.Test_GetAxisCloseTargetCenter(
                    draft.Id,
                    SimulatedOrderAxisKind.TakeProfit),
                window)!.Value;
            window.MouseDown(
                takeProfitClose,
                MouseButton.Left,
                RawInputModifiers.None);
            window.MouseUp(
                takeProfitClose,
                MouseButton.Left,
                RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(ticket.IsTakeProfitEnabled);
            Assert.Single(chart.Test_SimulatedOrderAxes);
            Click(window, ticket, ticket.Test_TakeProfitTarget);
            Assert.True(ticket.IsTakeProfitEnabled);
            Assert.Equal(2, chart.Test_SimulatedOrderAxes.Count);

            Point takeProfitName = chart.TranslatePoint(
                chart.Test_GetAxisNameTargetCenter(
                    draft.Id,
                    SimulatedOrderAxisKind.TakeProfit),
                window)!.Value;
            Point movedTakeProfitName = new(
                takeProfitName.X,
                takeProfitName.Y - 10);
            window.MouseDown(
                takeProfitName,
                MouseButton.Left,
                RawInputModifiers.None);
            window.MouseMove(
                movedTakeProfitName,
                RawInputModifiers.LeftMouseButton);
            window.MouseUp(
                movedTakeProfitName,
                MouseButton.Left,
                RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            int draggedTakeProfitTicks = ticket.TakeProfitTicks;
            Assert.NotEqual(75, draggedTakeProfitTicks);

            Point draftLabel = chart.TranslatePoint(
                chart.Test_GetOrderNameTargetCenter(draft.Id),
                window)!.Value;
            Point movedDraftLabel = new(draftLabel.X, draftLabel.Y - 20);
            window.MouseDown(draftLabel, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(movedDraftLabel, RawInputModifiers.LeftMouseButton);
            window.MouseUp(movedDraftLabel, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            long draggedPrice = Assert.Single(chart.Test_SimulatedOrders).PriceFixed;
            Assert.NotEqual(draft.PriceFixed, draggedPrice);
            Assert.Equal(draggedPrice, ticket.EntryPriceFixed);
            Assert.Contains(chart.Test_SimulatedOrderAxes, axis =>
                axis.Kind == SimulatedOrderAxisKind.StopLoss &&
                axis.PriceFixed == draggedPrice - 32 * 250_000_000L);
            Assert.Contains(chart.Test_SimulatedOrderAxes, axis =>
                axis.Kind == SimulatedOrderAxisKind.TakeProfit &&
                axis.PriceFixed ==
                draggedPrice + draggedTakeProfitTicks * 250_000_000L);

            Assert.True(chart.Test_MoveLimitDraftAxis(
                SimulatedOrderAxisKind.TakeProfit,
                ticks: 20));
            Assert.Equal(20, ticket.TakeProfitTicks);

            Click(window, ticket, ticket.Test_EntryPriceTarget);
            window.KeyTextInput("1.25");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1_250_000_000L, ticket.EntryPriceFixed);
            Assert.Equal(
                ticket.EntryPriceFixed,
                Assert.Single(chart.Test_SimulatedOrders).PriceFixed);
            Assert.Contains(chart.Test_SimulatedOrderAxes, axis =>
                axis.Kind == SimulatedOrderAxisKind.StopLoss &&
                axis.PriceFixed == 1_250_000_000L - 32 * 250_000_000L);
            Assert.Contains(chart.Test_SimulatedOrderAxes, axis =>
                axis.Kind == SimulatedOrderAxisKind.TakeProfit &&
                axis.PriceFixed == 1_250_000_000L + 20 * 250_000_000L);

            Click(window, ticket, ticket.Test_ActionTarget);
            SimulatedOrder confirmed = Assert.Single(chart.Test_SimulatedOrders);
            Assert.Equal(SimulatedOrderKind.Limit, confirmed.Kind);
            Assert.NotEqual(SimulatedOrderStatus.Draft, confirmed.Status);
            Assert.Equal(1_250_000_000L, confirmed.PriceFixed);
            Assert.Equal(2, chart.Test_SimulatedOrderAxes.Count);
            Assert.Equal(
                2,
                chart.Test_SimulatedOrderAxes
                    .Select(axis => (axis.ParentOrderId, axis.Kind))
                    .Distinct()
                    .Count());
            Assert.False(ticket.IsVisible);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Window_Chrome_Uses_The_Official_Lucide_Icons()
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

            AssertLucideIcon(window, "MinimizeButton", "Minus");
            AssertLucideIcon(window, "MaximizeButton", "Square");
            AssertLucideIcon(window, "CloseWindowButton", "X");
            AssertLucideIcon(window, "DebugButton", "Bug");
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Bottom_Workspace_Panel_Is_FullWidth_Resizable_And_Detachable()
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

            DockableWorkspacePanel panel = window.FindControl<DockableWorkspacePanel>(
                "BottomWorkspacePanel")!;
            GridSplitter splitter = window.FindControl<GridSplitter>(
                "BottomWorkspaceSplitter")!;
            Button toggle = panel.FindControl<Button>("ToggleDetachButton")!;
            Assert.Equal(HorizontalAlignment.Stretch, panel.HorizontalAlignment);
            Assert.Equal(HorizontalAlignment.Stretch, splitter.HorizontalAlignment);
            Assert.False(window.IsBottomWorkspaceDetached);
            Border replayBar = window.FindControl<Border>("ReplayControlBar")!;
            Grid chartWorkspace = window.FindControl<Grid>("ChartWorkspaceRegion")!;
            Assert.Same(chartWorkspace, replayBar.Parent);
            Assert.Contains(
                chartWorkspace,
                window.FindControl<CandleChartControl>("SkiaChart")!
                    .GetVisualAncestors());
            Assert.Equal(31, chartWorkspace.RowDefinitions[1].Height.Value);
            Grid chartAndAxes = window.FindControl<Grid>("ChartAndAxesGroup")!;
            DockableWorkspacePanel indicatorPanel =
                window.FindControl<DockableWorkspacePanel>("ChartIndicatorPanel")!;
            GridSplitter indicatorSplitter = window.FindControl<GridSplitter>(
                "ChartIndicatorSplitter")!;
            Assert.Same(chartWorkspace, chartAndAxes.Parent);
            Assert.Same(chartAndAxes, indicatorPanel.Parent);
            Assert.Same(chartAndAxes, indicatorSplitter.Parent);
            Assert.Contains(
                chartAndAxes,
                window.FindControl<CandleChartControl>("SkiaChart")!
                    .GetVisualAncestors());
            CvdChartControl cvdChart = window.FindControl<CvdChartControl>("CvdChart")!;
            Assert.NotNull(cvdChart);
            Assert.Same(
                window.FindControl<CandleChartControl>("SkiaChart")!.TimeViewport,
                cvdChart.TimeViewport);
            Assert.False(window.IsChartIndicatorWorkspaceDetached);
            Assert.Equal(4, window.FindControl<Grid>("MainLayout")!
                .RowDefinitions.Count);
            TabControl tabs = window.FindControl<TabControl>(
                "BottomWorkspaceTabs")!;
            TabItem summaryTab = window.FindControl<TabItem>(
                "OrderSummaryTab")!;
            Assert.Same(summaryTab, tabs.SelectedItem);
            Assert.Equal("Résumé", summaryTab.Header);
            Assert.NotNull(window.FindControl<Button>("ResetOrderStatisticsButton"));
            TabItem strategyTab = window.FindControl<TabItem>("StrategyBuilderTab")!;
            Assert.Equal("Stratégie", strategyTab.Header);
            Assert.NotNull(window.FindControl<StrategyBuilderControl>(
                "WorkspaceStrategyBuilder"));
            Assert.Equal("0", window.FindControl<TextBlock>("StopLossCountText")!.Text);
            Assert.Equal("0", window.FindControl<TextBlock>("TakeProfitCountText")!.Text);
            Assert.Equal("0", window.FindControl<TextBlock>("InvalidTradeCountText")!.Text);
            Assert.Equal("0.00", window.FindControl<TextBlock>("NetOutcomeValueText")!.Text);

            Button buy = window.FindControl<Button>("BuyOrderTicketButton")!;
            OrderTicketControl ticket = window.FindControl<OrderTicketControl>(
                "OrderTicket")!;
            buy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, buy));
            Dispatcher.UIThread.RunJobs();
            Assert.False(panel.IsVisible);
            Assert.False(splitter.IsVisible);
            Assert.False(indicatorPanel.IsVisible);
            Assert.False(indicatorSplitter.IsVisible);
            ticket.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(panel.IsVisible);
            Assert.True(splitter.IsVisible);
            Assert.False(indicatorPanel.IsVisible);
            Assert.False(indicatorSplitter.IsVisible);

            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, toggle));
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.IsBottomWorkspaceDetached);
            Window floating = Assert.Single(window.OwnedWindows);
            Assert.Same(panel, floating.Content);
            Assert.False(splitter.IsVisible);

            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, toggle));
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.IsBottomWorkspaceDetached);
            Assert.Empty(window.OwnedWindows);
            Assert.True(splitter.IsVisible);
            Assert.Same(window.FindControl<Grid>("MainLayout"), panel.Parent);

            window.Test_ActivateIndicator("cvd");
            Dispatcher.UIThread.RunJobs();
            Button indicatorToggle = indicatorPanel.FindControl<Button>(
                "ToggleDetachButton")!;
            indicatorToggle.RaiseEvent(new RoutedEventArgs(
                Button.ClickEvent,
                indicatorToggle));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsChartIndicatorWorkspaceDetached);
            Assert.Same(indicatorPanel, Assert.Single(window.OwnedWindows).Content);

            indicatorToggle.RaiseEvent(new RoutedEventArgs(
                Button.ClickEvent,
                indicatorToggle));
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsChartIndicatorWorkspaceDetached);
            Assert.Same(chartAndAxes, indicatorPanel.Parent);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Bottom_Dock_Exposes_Replay_Controls_And_Toggles_Rewind()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            DockPanel dock = window.FindControl<DockPanel>("BottomDock")!;
            Assert.NotNull(dock);
            string[] visibleTexts = window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(text => text.IsVisible)
                .Select(text => text.Text ?? string.Empty)
                .ToArray();
            Assert.DoesNotContain("TIMEFRAME", visibleTexts);
            Assert.DoesNotContain(
                visibleTexts,
                text => text.Contains(
                    "Open controls from the settings button",
                    StringComparison.OrdinalIgnoreCase));

            Button[] navigationButtons = dock.GetVisualDescendants()
                .OfType<Button>()
                .Where(button => button.Name is "RewindButton" or "PreviousButton" or "PlayButton" or "NextButton")
                .ToArray();
            Assert.Equal(
                ["RewindButton", "PreviousButton", "PlayButton", "NextButton"],
                navigationButtons.Select(button => button.Name));
            Assert.True(navigationButtons[1].IsEnabled);
            Assert.True(navigationButtons[2].IsEnabled);
            Assert.True(navigationButtons[3].IsEnabled);
            AssertLucideIcon(window, "RewindButton", "SquareCenterlineDashedHorizontal");
            Button play = navigationButtons[2];
            Lucide playIcon = window.FindControl<Lucide>("PlayIcon")!;
            Lucide pauseIcon = window.FindControl<Lucide>("PauseIcon")!;
            Assert.True(playIcon.IsVisible);
            Assert.False(pauseIcon.IsVisible);
            Assert.True(navigationButtons[3].IsEnabled);

            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, play));

            Assert.False(playIcon.IsVisible);
            Assert.True(pauseIcon.IsVisible);
            Assert.Contains("active", play.Classes);
            Assert.False(navigationButtons[3].IsEnabled);

            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, play));

            Assert.True(playIcon.IsVisible);
            Assert.False(pauseIcon.IsVisible);
            Assert.DoesNotContain("active", play.Classes);
            Assert.True(navigationButtons[3].IsEnabled);
            Button calendarButton = window.FindControl<Button>("JumpToDateButton")!;
            Assert.Equal(
                ["Calendar", "ArrowRight"],
                Assert.IsType<Grid>(calendarButton.Content)
                    .Children
                    .OfType<Lucide>()
                    .Select(icon => icon.Icon.ToString()));
            Assert.DoesNotContain(
                dock.GetVisualDescendants().OfType<Button>(),
                button => button.Name is "DebugPreviousButton" or "DebugNextButton");

            CandleChartControl chart = window.AttachedChart!;
            int initiallyDisplayed = chart.Test_GetDisplayedCandles().Count;
            navigationButtons[1].RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent, navigationButtons[1]));
            Assert.Equal(initiallyDisplayed - 1, chart.Test_GetDisplayedCandles().Count);
            navigationButtons[3].RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent, navigationButtons[3]));
            Assert.Equal(initiallyDisplayed, chart.Test_GetDisplayedCandles().Count);
            Button rewind = navigationButtons[0];
            Assert.False(chart.IsRewindMode);
            rewind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, rewind));
            Assert.True(chart.IsRewindMode);
            Assert.Contains("active", rewind.Classes);
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(plot.Center.X, plot.Center.Y),
                window)!.Value;
            window.MouseMove(pointer, RawInputModifiers.None);
            window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(chart.IsRewindMode);
            Assert.DoesNotContain("active", rewind.Classes);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Bottom_Replay_Selectors_Are_Independent_From_The_Chart_Timeframe()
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

            ComboBox speed = window.FindControl<ComboBox>("ReplaySpeedSelector")!;
            ComboBox timeframe = window.FindControl<ComboBox>("ReplayTimeframeSelector")!;
            Assert.Equal(
                ["x0.2", "x0.5", "x1", "x2", "x5", "x10", "x20", "x50", "x100"],
                speed.Items.Cast<object>().Select(item => item.ToString()));
            Assert.Equal(["1 minute", "3 minutes"],
                timeframe.Items.Cast<object>().Select(item => item.ToString()));
            Assert.True(speed.Bounds.Left < timeframe.Bounds.Left);
            ComboBox dataset = window.FindControl<ComboBox>("DatasetSelector")!;
            foreach (ComboBox selector in new[] { speed, timeframe })
            {
                Assert.Contains("chart-selector", selector.Classes);
                Assert.Equal(dataset.Background, selector.Background);
                Assert.Equal(dataset.BorderThickness, selector.BorderThickness);
                Assert.Equal(dataset.CornerRadius, selector.CornerRadius);
                Assert.Equal(dataset.Bounds.Height, selector.Bounds.Height, precision: 3);
            }

            timeframe.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(12, window.AttachedChart!.Test_GetRingCandles().Count);
            Assert.Equal("1 minute", window.AttachedChart.TimeframeDisplayName);

            IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> candles =
                window.AttachedChart.Test_GetRingCandles();
            window.AttachedChart.Test_SetReplayCutoff(
                candles[0].Ts + 60L * 1_000_000_000L - 1);
            Button next = window.FindControl<Button>("NextButton")!;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, next));

            Assert.Equal(4, window.AttachedChart.Test_GetDisplayedCandles().Count);
            Assert.Equal("1 minute", window.AttachedChart.TimeframeDisplayName);

            window.AttachedChart.Test_SetReplayCutoff(
                candles[0].Ts + 60L * 1_000_000_000L - 1);
            Button play = window.FindControl<Button>("PlayButton")!;
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, play));
            Assert.False(next.IsEnabled);

            window.Test_AdvanceReplayPlayback();
            window.Test_AdvanceReplayPlayback();

            Assert.Equal(7, window.AttachedChart.Test_GetDisplayedCandles().Count);
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, play));
            Assert.True(next.IsEnabled);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Display_Timeframe_Change_Preserves_Cutoff_And_Play_State()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        BinaryTimeframeConverter.Convert(
            data.DirectoryPath,
            data.PathFor("timeframes"),
            [5]);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            CandleChartControl chart = window.AttachedChart!;
            long cutoff = chart.Test_GetRingCandles()[4].Ts +
                60L * MarketDataFormat.NanosecondsPerSecond - 1;
            chart.Test_SetReplayCutoff(cutoff);
            Button play = window.FindControl<Button>("PlayButton")!;
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, play));
            Assert.True(window.IsReplayPlaying);

            Button fiveMinutes = window.FindControl<StackPanel>(
                    "TimeframeQuickButtons")!
                .Children
                .OfType<Button>()
                .Single(button => string.Equals(
                    button.Content?.ToString(),
                    "5m",
                    StringComparison.Ordinal));
            fiveMinutes.RaiseEvent(new RoutedEventArgs(
                Button.ClickEvent,
                fiveMinutes));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("5 minutes", chart.TimeframeDisplayName);
            Assert.True(window.IsReplayPlaying);
            Assert.True(chart.Test_IsReplayCutoffActive);
            Assert.Equal(cutoff, chart.Test_ReplayCutoffTimestampNs);
            Assert.False(window.FindControl<Button>("NextButton")!.IsEnabled);

            window.Test_AdvanceReplayPlayback();

            long firstAdvance = cutoff +
                60L * MarketDataFormat.NanosecondsPerSecond;
            Assert.Equal(firstAdvance, chart.Test_ReplayCutoffTimestampNs);

            ComboBox replayTimeframe = window.FindControl<ComboBox>(
                "ReplayTimeframeSelector")!;
            replayTimeframe.SelectedItem = replayTimeframe.Items
                .Cast<object>()
                .Single(item => item.ToString() == "5 minutes");
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.IsReplayPlaying);
            Assert.Equal(firstAdvance, chart.Test_ReplayCutoffTimestampNs);

            window.Test_AdvanceReplayPlayback();

            Assert.Equal(
                firstAdvance + 5L * 60 * MarketDataFormat.NanosecondsPerSecond,
                chart.Test_ReplayCutoffTimestampNs);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Chart_Context_Menu_First_Action_Restores_The_Initial_Viewport()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 400);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            CandleChartControl chart = window.AttachedChart!;
            var initialView = chart.Test_GetViewState();
            chart.Test_SetViewState(
                initialView.CenterTimeSec - 500,
                initialView.SecondsPerPixel * 2,
                initialView.CenterPrice + 100,
                initialView.PricePerPixel * 2);

            ContextMenu menu = Assert.IsType<ContextMenu>(chart.ContextMenu);
            MenuItem reset = Assert.IsType<MenuItem>(menu.Items[0]);
            Assert.Equal("Reset chart view", reset.Header);
            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, reset));

            Assert.Equal(initialView, chart.Test_GetViewState());
            MenuItem buyMarketOrder = Assert.IsType<MenuItem>(menu.Items[1]);
            MenuItem sellMarketOrder = Assert.IsType<MenuItem>(menu.Items[2]);
            MenuItem buyLimitOrder = Assert.IsType<MenuItem>(menu.Items[3]);
            MenuItem sellLimitOrder = Assert.IsType<MenuItem>(menu.Items[4]);
            MenuItem closeAllOrders = Assert.IsType<MenuItem>(menu.Items[5]);
            Assert.Equal("Buy market", buyMarketOrder.Header);
            Assert.Equal("Sell market", sellMarketOrder.Header);
            Assert.Equal("Buy limit", buyLimitOrder.Header);
            Assert.Equal("Sell limit", sellLimitOrder.Header);
            Assert.Equal("Close all orders", closeAllOrders.Header);

            long currentPrice = chart.Test_GetDisplayedCandles()[^1].C;
            buyMarketOrder.RaiseEvent(
                new RoutedEventArgs(MenuItem.ClickEvent, buyMarketOrder));
            sellMarketOrder.RaiseEvent(
                new RoutedEventArgs(MenuItem.ClickEvent, sellMarketOrder));
            chart.Test_SetContextMenuPrice(
                currentPrice + MarketDataFormat.FixedPointScale);
            buyLimitOrder.RaiseEvent(
                new RoutedEventArgs(MenuItem.ClickEvent, buyLimitOrder));
            chart.Test_SetContextMenuPrice(
                currentPrice - MarketDataFormat.FixedPointScale);
            sellLimitOrder.RaiseEvent(
                new RoutedEventArgs(MenuItem.ClickEvent, sellLimitOrder));
            Assert.Equal(SimulatedOrderKind.Market,
                chart.Test_SimulatedOrders[0].Kind);
            Assert.Equal(SimulatedOrderSide.Buy,
                chart.Test_SimulatedOrders[0].Side);
            Assert.Equal(chart.Test_GetDisplayedCandles()[^1].C,
                chart.Test_SimulatedOrders[0].PriceFixed);
            Assert.Equal(SimulatedOrderSide.Sell,
                chart.Test_SimulatedOrders[1].Side);
            Assert.Equal(SimulatedOrderKind.Limit,
                chart.Test_SimulatedOrders[2].Kind);
            Assert.Equal(SimulatedOrderSide.Buy,
                chart.Test_SimulatedOrders[2].Side);
            Assert.Equal(currentPrice + MarketDataFormat.FixedPointScale,
                chart.Test_SimulatedOrders[2].PriceFixed);
            Assert.Equal(SimulatedOrderKind.Limit,
                chart.Test_SimulatedOrders[3].Kind);
            Assert.Equal(SimulatedOrderSide.Sell,
                chart.Test_SimulatedOrders[3].Side);
            Assert.Equal(currentPrice - MarketDataFormat.FixedPointScale,
                chart.Test_SimulatedOrders[3].PriceFixed);

            closeAllOrders.RaiseEvent(
                new RoutedEventArgs(MenuItem.ClickEvent, closeAllOrders));
            Assert.Empty(chart.Test_SimulatedOrders);
            Assert.Contains("chart-context", menu.Classes);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Context_Menu_Buy_Limit_Works_Above_And_Below_Current_Price()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 400);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            CandleChartControl chart = window.AttachedChart!;
            Rect plot = chart.Test_GetPlotRect();
            long currentPrice = chart.Test_GetDisplayedCandles()[^1].C;
            Point aboveLocal = new(plot.Center.X, plot.Top + 4);
            Point above = chart.TranslatePoint(aboveLocal, window)!.Value;

            window.MouseDown(above, MouseButton.Right, RawInputModifiers.None);
            window.MouseUp(above, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            long abovePrice = Assert.IsType<long>(
                chart.Test_ContextMenuPriceFixed);
            Assert.True(abovePrice > currentPrice);
            ContextMenu menu = Assert.IsType<ContextMenu>(chart.ContextMenu);
            MenuItem buyLimit = Assert.IsType<MenuItem>(menu.Items[3]);
            buyLimit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, buyLimit));

            Point belowLocal = new(plot.Center.X, plot.Bottom - 4);
            Point below = chart.TranslatePoint(belowLocal, window)!.Value;
            window.MouseDown(below, MouseButton.Right, RawInputModifiers.None);
            window.MouseUp(below, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            long belowPrice = Assert.IsType<long>(chart.Test_ContextMenuPriceFixed);
            Assert.True(belowPrice < currentPrice);
            buyLimit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, buyLimit));

            SimulatedOrder[] orders = chart.Test_SimulatedOrders.ToArray();
            Assert.Equal(2, orders.Length);
            Assert.All(orders, order =>
            {
                Assert.Equal(SimulatedOrderKind.Limit, order.Kind);
                Assert.Equal(SimulatedOrderSide.Buy, order.Side);
                Assert.Equal(SimulatedOrderStatus.Pending, order.Status);
            });
            Assert.Equal(abovePrice, orders[0].PriceFixed);
            Assert.Equal(SimulatedOrderTriggerDirection.Above,
                orders[0].TriggerDirection);
            Assert.Equal(belowPrice, orders[1].PriceFixed);
            Assert.Equal(SimulatedOrderTriggerDirection.Below,
                orders[1].TriggerDirection);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    private static void AssertLucideIcon(MainWindow window, string buttonName, string iconName)
    {
        Button button = window.FindControl<Button>(buttonName)!;
        Assert.NotNull(button);
        Lucide icon = Assert.IsType<Lucide>(button.Content);
        Assert.Equal(iconName, icon.Icon.ToString());
    }

    [AvaloniaFact]
    public void Delete_Local_Dataset_Requires_Confirmation_And_Returns_To_Default_Data()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        string source = data.PathFor("delete-me.json");
        string datasetsRoot = data.PathFor("datasets");
        File.WriteAllText(source,
            "{\"hd\":{\"ts_event\":\"2024-01-01T00:00:00Z\"},\"open\":100,\"high\":110,\"low\":90,\"close\":105,\"volume\":10}");
        JsonDatasetImportResult imported = JsonDatasetImporter.Import(
            source, datasetsRoot, "Delete me", CandleIntervalSpec.Create(1));
        Directory.CreateDirectory(Path.Combine(imported.DatasetDirectory, "timeframes", "5m"));
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath, datasetsRoot);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            OpenSettingsPanel(window);
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "DatasetSelector");
            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Button delete = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "DeleteDatasetButton");

            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, delete));
            Assert.True(Directory.Exists(imported.DatasetDirectory));
            Assert.Equal("Confirm delete", window.FindControl<TextBlock>("DeleteDatasetButtonText")!.Text);

            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, delete));
            Dispatcher.UIThread.RunJobs();

            Assert.False(Directory.Exists(imported.DatasetDirectory));
            Assert.StartsWith("NQ", selector.SelectedItem?.ToString());
            Assert.False(delete.IsEnabled);
            Assert.Equal(12, window.AttachedChart!.Test_GetRingCandles().Count);
            Assert.True(File.Exists(source));
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Dataset_Selector_Uses_An_Imported_Json_Dataset_As_The_Chart_Base()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        string source = data.PathFor("external.json");
        string datasetsRoot = data.PathFor("datasets");
        File.WriteAllText(source,
            "{\"hd\":{\"ts_event\":\"2024-01-01T00:00:00Z\"},\"open\":100,\"high\":110,\"low\":90,\"close\":105,\"volume\":10}\n" +
            "{\"hd\":{\"ts_event\":\"2024-01-01T00:00:01Z\"},\"open\":105,\"high\":115,\"low\":95,\"close\":110,\"volume\":11}");
        JsonDatasetImporter.Import(
            source, datasetsRoot, "One-second source", CandleIntervalSpec.Create(1));
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath, datasetsRoot);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            OpenSettingsPanel(window);
            ComboBox datasetSelector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "DatasetSelector");

            datasetSelector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(
                "NQ / NQ (One-second source 1s)",
                datasetSelector.SelectedItem?.ToString());
            Assert.Equal(2, window.AttachedChart!.Test_GetRingCandles().Count);
            ComboBox timeframeSelector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "ReplayTimeframeSelector");
            Assert.Equal("1 second", timeframeSelector.SelectedItem?.ToString());
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Replay_Timeframe_Selector_Does_Not_Switch_The_Chart()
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
                comboBox => comboBox.Name == "ReplayTimeframeSelector");

            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("3 minutes", selector.SelectedItem?.ToString());
            Assert.Equal(12, window.AttachedChart!.Test_GetRingCandles().Count);
            Assert.Equal("1 minute", window.AttachedChart.TimeframeDisplayName);
            Assert.True(selector.IsVisible);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Settings_Panel_Centralizes_Controls_And_Switches_Timeframe()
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

            Border settingsPanel = window.FindControl<Border>("SettingsPanel")!;
            Assert.False(settingsPanel.IsVisible);

            Button settingsButton = window.FindControl<Button>("SettingsButton")!;
            settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, settingsButton));
            Assert.True(settingsPanel.IsVisible);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(
                settingsPanel.GetVisualDescendants().OfType<TimeframeManagerControl>());
            Assert.Contains(
                settingsPanel.GetVisualDescendants().OfType<NumericUpDown>(),
                control => control.Name == "MinutesInput");
            Assert.Contains(
                settingsPanel.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "DeleteCachesButton");

            ComboBox selector = window.FindControl<ComboBox>("ReplayTimeframeSelector")!;
            Assert.Equal(2, selector.ItemCount);
            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("3 minutes", selector.SelectedItem?.ToString());
            Assert.Equal(12, window.AttachedChart!.Test_GetRingCandles().Count);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Replay_Timeframe_Selector_Remains_Available_When_Settings_Are_Closed()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 10);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "ReplayTimeframeSelector");
            Assert.False(window.FindControl<Border>("SettingsPanel")!.IsVisible);
            Assert.True(selector.IsVisible);
            Assert.True(selector.IsEnabled);
            Assert.NotNull(selector.SelectedItem);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public async Task Debug_Navigation_Buttons_Drive_The_Real_Chart_Control()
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
            OpenSettingsPanel(window);
            Assert.True(window.FindControl<Border>("SettingsPanel")!.IsVisible);
            OpenDebugPanel(window);
            Assert.True(window.FindControl<Border>("DebugPanel")!.IsVisible);
            Assert.False(window.FindControl<Border>("SettingsPanel")!.IsVisible);

            var chart = Assert.IsType<CandleChartControl>(window.AttachedChart);
            var initial = chart.Test_GetRingCandles().Select(x => x.Ts).ToArray();
            Assert.NotEmpty(initial);

            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            var next = Assert.Single(buttons, button => button.Name == "DebugNextButton");
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, next));
            var afterNext = chart.Test_GetRingCandles().Select(x => x.Ts).ToArray();
            Assert.NotEqual(initial, afterNext);

            var previous = Assert.Single(buttons, button => button.Name == "DebugPreviousButton");
            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, previous));
            Assert.Equal(initial, chart.Test_GetRingCandles().Select(x => x.Ts));

            var jumpToDate = Assert.Single(
                buttons,
                button => button.Name == "JumpToDateButton");
            jumpToDate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, jumpToDate));
            Dispatcher.UIThread.RunJobs();
            JumpToDateWindow jumpWindow = Assert.Single(
                window.OwnedWindows.OfType<JumpToDateWindow>());
            Calendar calendar = jumpWindow.FindControl<Calendar>("DateCalendar")!;
            TimePicker timePicker = jumpWindow.FindControl<TimePicker>("JumpTimePicker")!;
            calendar.SelectedDate = new DateTime(2010, 7, 6);
            timePicker.SelectedTime = TimeSpan.FromHours(12);
            Button validateJump = jumpWindow.FindControl<Button>("ValidateButton")!;
            validateJump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, validateJump));
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, chart.Test_CurrentFileIndex);

            var afterJump = chart.Test_GetRingCandles().ToArray();
            int jumpStart = expected
                .Select((candle, index) => (candle, index))
                .First(item => item.candle.Ts == afterJump[0].Ts)
                .index;
            Assert.Equal(jumpStart, chart.Test_WindowStart);
            Assert.Equal(
                expected.Skip(jumpStart).Take(afterJump.Length).Select(candle => candle.Ts),
                afterJump.Select(candle => candle.Ts));
            long selectedTimestamp = new DateTimeOffset(
                2010, 7, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
            Assert.Contains(afterJump, candle => candle.Ts == selectedTimestamp);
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
            Assert.Equal(viewAfterJump.SecondsPerPixel, viewAfterNext.SecondsPerPixel);
            Assert.Equal(viewAfterJump.PricePerPixel, viewAfterNext.PricePerPixel);
            Assert.True(viewAfterNext.XInited);
            Assert.True(viewAfterNext.YInited);

            previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, previous));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(afterJump, chart.Test_GetRingCandles());
            var viewAfterPrevious = chart.Test_GetViewState();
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

    [AvaloniaFact]
    public void Strategy_Result_Is_Evaluated_Against_The_Last_Displayed_Candle_In_Debug()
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
            StrategyBuilderControl builder = window.FindControl<StrategyBuilderControl>(
                "WorkspaceStrategyBuilder")!;
            builder.FindControl<TextBox>("StrategyNameInput")!.Text = "Signal debug";
            builder.FindControl<NumericUpDown>("ConditionValueInput")!.Value = 0;
            Button add = builder.FindControl<Button>("AddStrategyConditionButton")!;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            Button create = builder.FindControl<Button>("CreateStrategyButton")!;
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, create));
            Dispatcher.UIThread.RunJobs();

            string message = window.FindControl<TextBlock>(
                "DebugStrategyResultText")!.Text!;
            Assert.Contains("Signal debug", message);
            Assert.Contains("TRUE", message);

            Button reset = builder.FindControl<Button>("ResetStrategyButton")!;
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, reset));
            Assert.Equal(
                "Aucune stratégie active.",
                window.FindControl<TextBlock>("DebugStrategyResultText")!.Text);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    private static void OpenSettingsPanel(MainWindow window)
    {
        Button settingsButton = window.FindControl<Button>("SettingsButton")!;
        settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, settingsButton));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control, Point localPoint)
    {
        Point point = control.TranslatePoint(localPoint, window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void OpenDebugPanel(MainWindow window)
    {
        Button debugButton = window.FindControl<Button>("DebugButton")!;
        debugButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, debugButton));
        Dispatcher.UIThread.RunJobs();
    }
}
