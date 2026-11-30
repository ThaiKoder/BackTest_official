using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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
    public void Bottom_Dock_Removes_Obsolete_Text_And_Toggles_Rewind_Between_Navigation_Buttons()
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
                .Where(button => button.Name is "PreviousButton" or "RewindButton" or "NextButton")
                .ToArray();
            Assert.Equal(
                ["PreviousButton", "RewindButton", "NextButton"],
                navigationButtons.Select(button => button.Name));

            CandleChartControl chart = window.AttachedChart!;
            Button rewind = navigationButtons[1];
            Assert.False(chart.IsRewindMode);
            rewind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, rewind));
            Assert.True(chart.IsRewindMode);
            Assert.Contains("active", rewind.Classes);
            rewind.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, rewind));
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

            Assert.Equal("One-second source · 1s", datasetSelector.SelectedItem?.ToString());
            Assert.Equal(2, window.AttachedChart!.Test_GetRingCandles().Count);
            ComboBox timeframeSelector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "TimeframeSelector");
            Assert.Equal("1s", timeframeSelector.SelectedItem?.ToString());
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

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
            OpenSettingsPanel(window);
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

            ComboBox selector = window.FindControl<ComboBox>("TimeframeSelector")!;
            Assert.Equal(2, selector.ItemCount);
            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("3m", selector.SelectedItem?.ToString());
            Assert.Equal(4, window.AttachedChart!.Test_GetRingCandles().Count);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Timeframe_Selector_Remains_Available_In_Settings_Panel()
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
            OpenSettingsPanel(window);
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "TimeframeSelector");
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
    public async Task Navigation_Buttons_Drive_The_Real_Chart_Control()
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

    private static void OpenSettingsPanel(MainWindow window)
    {
        Button settingsButton = window.FindControl<Button>("SettingsButton")!;
        settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, settingsButton));
        Dispatcher.UIThread.RunJobs();
    }
}
