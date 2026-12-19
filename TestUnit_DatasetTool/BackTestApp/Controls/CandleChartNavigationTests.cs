using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class CandleChartNavigationTests
{
    [AvaloniaFact]
    public async Task PriceActionHistoryDialogFiltersClosedBarsAtTheReplayBoundary()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        var all = chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(all[0].Ts);
        Assert.Empty(chart.CaptureClosedHistory());
        chart.Test_SetReplayCutoff(all[5].Ts + MarketDataFormat.NanosecondsPerSecond);
        var builder = new PriceActionPatternBuilderCanvas { MarketChart = () => chart };
        var window = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(1);
            var current = builder.Sequence.Candles.Last();
            var comparison = new PatternRule(Guid.NewGuid(), new(current.Id,
                new(PatternTermKind.Low), ">", new(PatternTermKind.High, Offset: 1)), []);
            builder.ApplySettings(current, PatternRule.Group([comparison]));
            var preview = builder.Sequence;
            var button = builder.FindControl<Button>("PatternHistoryButton")!;
            Assert.True(button.IsEffectivelyVisible);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<PatternHistoryWindow>(Assert.Single(window.OwnedWindows));
            var filter = dialog.GetLogicalDescendants().OfType<ComboBox>().Single();
            var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
            for (int i = 0; i < 200 && !filter.IsEnabled; i++) await Task.Delay(10);
            Assert.True(filter.IsEnabled);
            Assert.Equal(4, list.ItemCount);
            Assert.Contains("00:04:00 UTC", Assert.IsType<string>(list.Items[0]));
            chart.Test_SetReplayCutoff(CandleEnd(all[6].Ts, 60));
            filter.SelectedIndex = 1;
            Assert.Equal(5, list.ItemCount);
            filter.SelectedIndex = 3;
            Assert.Contains("Indisponible", Assert.IsType<string>(Assert.Single(list.Items)));
            filter.SelectedIndex = 2;
            Assert.Empty(list.Items);
            dialog.Close();
            Assert.Same(preview, builder.Sequence);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task StrategyBuilderMarketTest_ShowsDetections_FollowsThePatternAndTheReplay()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        var all = chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[5].Ts, 60));
        string root = Path.Combine(Path.GetTempPath(), "market-test-" + Guid.NewGuid().ToString("N"));
        var view = new StrategyBuilderView(new(root), new(root)) { MarketChart = () => chart };
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        T Find<T>(string name) where T : Control => view.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);
        async Task Settle()
        {
            for (int i = 0; i < 3; i++)
            {
                await view.MarketScan;
                Dispatcher.UIThread.RunJobs();
            }
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>("ScenarioMarketTestButton");
            tool.IsChecked = true;                                         // Nothing to test yet: explained, not an error.
            Assert.True(view.MarketTestBar.IsVisible);
            Assert.Null(view.MarketTest);
            view.NewConstruction();
            await Settle();
            // N alone, Both: every closed bar under the Replay cursor is a detection.
            Assert.Equal(6, view.MarketTest!.Count(PatternMarketOutcome.Detected));
            Assert.Contains("✓", Find<TextBlock>("MarketTestCurrent").Text);

            // ◀ starts from the latest detection, then goes back; ▶ from the latest one links to the first.
            view.StepMarketTest(-1);
            Assert.Equal((5, "6 / 6"), (view.MarketTest!.Focus!.Value, Find<TextBlock>("MarketTestRank").Text));
            view.StepMarketTest(-1);
            Assert.Equal(4, view.MarketTest!.Focus);

            // The Replay advances: the new bar is tested and the bar in focus is kept.
            chart.Test_SetReplayCutoff(CandleEnd(all[6].Ts, 60));
            view.SyncReplay();
            await Settle();
            Assert.Equal((7, 4), (view.MarketTest!.Count(PatternMarketOutcome.Detected), view.MarketTest.Focus!.Value));

            // Each change of the pattern is tested at once: two previous candles are missing for the first two bars.
            var id = Assert.Single(view.Current!.Space.ObjectList);
            view.ResizeLocalPattern(id, 2);
            await Settle();
            Assert.Equal((5, 2), (view.MarketTest!.Count(PatternMarketOutcome.Detected), view.MarketTest.Count(PatternMarketOutcome.Missing)));
            Assert.Null(view.MarketTest.Focus);
            var bearish = all.Take(7).Skip(2).Count(c => c.C < c.O);
            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bearish);
            await Settle();
            Assert.Equal(bearish, view.MarketTest!.Count(PatternMarketOutcome.Detected));

            // A temporal constraint: the candles are those of the market at these instants, not the neighbouring bars.
            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Both);
            view.ResizeLocalPattern(id, 1);
            CandleTiming At(int bar)
            {
                var instant = DateTime.UnixEpoch.AddTicks(all[bar].Ts / 100);
                return new(CandleTimingMode.DateTime, StrategyTime.Utc, TimeOnly.FromDateTime(instant), DateOnly.FromDateTime(instant));
            }
            var local = view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            view.Test_Change(view.Current.WithLocalPattern(local with
            {
                Sequence = local.Sequence with { Candles = [local.Sequence.Candles[0] with { Timing = At(1) }, local.Sequence.Candles[1] with { Timing = At(5) }] }
            }));
            await Settle();
            Assert.Equal(1, view.MarketTest!.Count(PatternMarketOutcome.Detected));
            view.StepMarketTest(-1);
            Assert.Equal([1, 5], view.MarketTest!.FocusBars());

            tool.IsChecked = false;
            Assert.Null(view.MarketTest);
            Assert.False(view.MarketTestBar.IsVisible);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public void ATimedObject_SavedAsAPattern_IsDetectedByTheIndicator_AtTheTimesOfTheChartAxis()
    {
        using var data = CreateReplayDataset();                              // 15 bars of one minute from 00:00 UTC.
        using var chart = CreateChart(data);
        string root = Path.Combine(Path.GetTempPath(), "timed-indicator-" + Guid.NewGuid().ToString("N"));
        var store = new PatternDefinitionStore(root);
        var view = new StrategyBuilderView(new(root), store);
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        try
        {
            window.Show();
            view.AddFreeCandles();
            var id = Assert.Single(view.Current!.Space.ObjectList);
            view.ResizeLocalPattern(id, 1);
            string SetTime(int barsAgo, string time, string? zone = null)
            {
                view.OpenCandleSettings(id, view.Scenario!.Step(id)!.Candle(barsAgo)!.Candle.Id);
                Dispatcher.UIThread.RunJobs();
                var settings = Assert.IsType<CandlePreviewSettingsWindow>(Assert.Single(window.OwnedWindows));
                T Input<T>(string name) where T : Control => settings.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);
                string proposed = (string)Input<ComboBox>("TimingZoneInput").SelectedItem!;
                Input<ComboBox>("TimingModeInput").SelectedIndex = 1;
                Input<TextBox>("TimingTimeInput").Text = time;
                if (zone != null) Input<ComboBox>("TimingZoneInput").SelectedItem = zone;
                settings.CloseWith(settings.CreateResult()!);
                Dispatcher.UIThread.RunJobs();
                return proposed;
            }
            Assert.Equal("UTC", SetTime(1, "00:03"));
            Assert.Equal("UTC", SetTime(0, "00:07"));
            view.SelectElement(id, false);
            Assert.Empty(view.CreatePatternFromSelection(new("Heures", Regroup: true, SaveAsPreset: true)));

            using var indicators = new PatternChartIndicators(chart, store);
            var runtime = indicators.Add(Assert.Single(store.LoadAll()).Id);
            int n = Assert.Single(runtime.Occurrences.Ranks);
            static string Time(PriceActionCandle bar) => DateTime.UnixEpoch.AddTicks(bar.TimestampNanoseconds / 100).ToString("HH:mm");
            Assert.Equal(("00:07", "00:03"), (Time(runtime.Bar(n)), Time(runtime.Bar(n - runtime.Placement(n)![1]))));

            // Another zone chosen for one candle is proposed for the next ones: no pattern mixes zones unknowingly.
            view.AddFreeCandles();
            id = view.Current!.Space.ObjectList[^1];
            view.ResizeLocalPattern(id, 1);
            SetTime(1, "09:00", StrategyTime.NewYork);
            Assert.Equal(StrategyTime.NewYork, SetTime(0, "10:00"));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public void PatternMarketTest_StepsThroughTheShownOutcome_AndRenders()
    {
        var bars = Enumerable.Range(0, 5).Select(i => new PriceActionCandle(i * 60L, 10, 12, 9, 11, 1, true)).ToArray();
        const PatternMarketOutcome yes = PatternMarketOutcome.Detected, no = PatternMarketOutcome.NotDetected;
        var test = new PatternMarketTest([.. bars], [no, yes, no, yes, no], 2);
        Assert.Equal(3, test.Step(1).Focus);
        Assert.Equal(3, test.Step(-1).Focus);
        Assert.Equal(1, test.Step(-1).Step(-1).Focus);
        Assert.Equal((1, 1), (test.Step(1).Step(1).Focus!.Value, test.Step(1).Step(1).FocusRank));
        Assert.Null((test with { Shown = PatternMarketOutcome.Invalid }).Step(1).Focus);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(100, 100));
        using var context = bitmap.CreateDrawingContext();
        test.Step(-1).Step(-1).Render(context, new Rect(0, 0, 100, 100), t => t / 3d, p => 100 - (double)p * 5, 60);
    }

    [AvaloniaFact]
    public void PriceActionMarketButtonUsesReplayBoundaryAndKeepsPreviewUnchanged()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        var all = chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[4].Ts, 60));
        var library = new PatternPresetLibrary();
        var sequence = CandleSequencePreview.Create(4);
        var (current, result) = chart.EvaluateDisplayedPattern(sequence, library);
        Assert.True(result.Value);
        Assert.Equal(all[4].Ts, current!.Value.TimestampNanoseconds);
        Assert.Equal(all[4].C / (decimal)MarketDataFormat.FixedPointScale, current.Value.Close);
        Assert.True(chart.EvaluateDisplayedPattern(CandleSequencePreview.Create(5), library).Result.Missing);

        var builder = new PriceActionPatternBuilderCanvas { MarketChart = () => chart };
        var window = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var preview = builder.Sequence;
            var button = builder.FindControl<Button>("EvaluateMarketButton")!;
            var status = builder.FindControl<TextBlock>("MarketStatus")!;
            void TestMarket() => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.True(button.IsEffectivelyVisible);
            TestMarket();
            Assert.Contains("00:04:00 UTC · Vrai", status.Text);
            Assert.Same(preview, builder.Sequence);
            builder.Test_SetPreviousCandleCount(5);
            Assert.Empty(status.Text!);
            TestMarket();
            Assert.Contains("Indisponible", status.Text);
            chart.Test_SetReplayCutoff(CandleEnd(all[5].Ts, 60));
            TestMarket();
            Assert.Contains("00:05:00 UTC · Vrai", status.Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PriceActionMarketNeverFallsBackToTheFullCandleInsideReplay()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        var all = chart.Test_GetRingCandles();
        chart.Test_SetReplayCutoff(all[4].Ts + MarketDataFormat.NanosecondsPerSecond);
        var (current, result) = chart.EvaluateDisplayedPattern(CandleSequencePreview.Create(0), new());
        Assert.Null(current);
        Assert.True(result.Missing);
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        Assert.True(chart.EvaluateDisplayedPattern(CandleSequencePreview.Create(0), new()).Result.Missing);
    }

    [Fact]
    public void PriceActionMarketUsesOnlyCompletedMinutesOfTheFormingFiveMinuteBar()
    {
        using var data = CreateReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        var full = chart.Test_GetRingCandles()[1];
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(full.Ts, 60));
        var sequence = CandleSequencePreview.Create(1);
        var rule = new PatternRule(Guid.NewGuid(), new(sequence.Candles.Last().Id,
            new(PatternTermKind.Close), "<", new(PatternTermKind.Constant, Value: 0.0000016m)), []);
        var library = new PatternPresetLibrary { Conditions = PatternRule.Group([rule]) };
        var (partial, result) = chart.EvaluateDisplayedPattern(sequence, library);
        Assert.True(result.Value);
        Assert.False(partial!.Value.IsClosed);
        Assert.Equal(0.00000154m, partial.Value.Close);
        Assert.True(chart.StepReplay(1));
        Assert.False(chart.EvaluateDisplayedPattern(sequence, library).Result.Value);
    }

    [Fact]
    public void ChartReplayState_Hides_Timestamps_After_The_Active_Cutoff()
    {
        var replay = new ChartReplayState();

        Assert.True(replay.Includes(300));
        replay.Activate(200);

        Assert.True(replay.IsActive);
        Assert.True(replay.Includes(199));
        Assert.True(replay.Includes(200));
        Assert.False(replay.Includes(201));
        replay.Clear();
        Assert.False(replay.IsActive);
        Assert.True(replay.Includes(201));
    }

    [Fact]
    public void ChartCrosshair_SwitchingToRewind_PreservesPointerAndHoveredCandleState()
    {
        var crosshair = new ChartCrosshair();
        var pointer = new Point(320, 180);
        var plot = new Rect(50, 20, 700, 400);

        crosshair.UpdatePointer(pointer, isVisible: true, hoveredCandleIndex: 27);
        Assert.False(crosshair.Style.ShadeRight);
        Assert.Null(crosshair.GetShadeRect(plot, pointer.X));
        crosshair.Mode = ChartCrosshairMode.Rewind;

        Assert.True(crosshair.IsVisible);
        Assert.Equal(pointer, crosshair.PointerPosition);
        Assert.Equal(27, crosshair.HoveredCandleIndex);
        Assert.True(crosshair.Style.DrawVertical);
        Assert.False(crosshair.Style.DrawHorizontal);
        Assert.False(crosshair.Style.IsDashed);
        Assert.Equal(Avalonia.Media.Color.FromRgb(0x13, 0x4E, 0xC3), crosshair.Style.Color);
        Assert.Equal(Avalonia.Media.Color.FromRgb(0x13, 0x4E, 0xC3), crosshair.Style.LabelBackground);
        Assert.Equal(Avalonia.Media.Colors.White, crosshair.Style.LabelForeground);
        Assert.True(crosshair.Style.ShadeRight);
        Assert.Equal(Avalonia.Media.Color.FromArgb(0xA8, 0, 0, 0), crosshair.Style.ShadeColor);
        Assert.Equal(new Rect(pointer.X, plot.Top, plot.Right - pointer.X, plot.Height),
            crosshair.GetShadeRect(plot, pointer.X));
    }

    [AvaloniaFact]
    public void Rewind_Mode_Uses_A_Solid_Blue_Vertical_Guide_With_The_Existing_X_Label()
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> candles =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                candles[30].Ts / 1_000_000_000.0,
                10,
                candles[30].Close / 1_000_000_000.0,
                0.00000001);
            chart.IsRewindMode = true;
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(plot.Center.X + 2, plot.Center.Y),
                window)!.Value;

            window.MouseMove(pointer, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var guide = chart.Test_GetPointerGuideStyle();
            Assert.True(guide.DrawVertical);
            Assert.False(guide.DrawHorizontal);
            Assert.False(guide.IsDashed);
            Assert.Equal(Avalonia.Media.Color.FromRgb(0x13, 0x4E, 0xC3), guide.Color);
            Assert.Equal(30, chart.Test_HoverLocalIndex);
            Assert.Equal("lun. 1 Jan. 2024 00:30", CandleChartControl.FormatCrosshairDate(candles[30].Ts));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Rewind_Click_Jumps_To_The_End_Of_The_Previous_Candle()
    {
        using var data = new TemporaryBinaryDataset();
        long firstTimestamp = new DateTimeOffset(
            2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        var candles = new[]
        {
            new TemporaryBinaryDataset.Candle(firstTimestamp, 100, 110, 90, 105, 10, 1),
            new TemporaryBinaryDataset.Candle(firstTimestamp + 120_000_000_000L, 105, 115, 95, 110, 11, 1),
            new TemporaryBinaryDataset.Candle(firstTimestamp + 240_000_000_000L, 110, 120, 100, 115, 12, 1)
        };
        data.WriteCandles("glbx-mdp3-20240101-20240101.ohlcv-1m.bin", candles);
        File.Move(data.WriteIndex((20240101, 20240101)), data.PathFor("_index.bin"));
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                candles[1].Ts / 1_000_000_000.0,
                0.1,
                candles[1].Close / 1_000_000_000.0,
                0.00000001);
            chart.IsRewindMode = true;
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(chart.Test_GetCandleCenterX(1), plot.Center.Y),
                window)!.Value;

            window.MouseMove(pointer, RawInputModifiers.None);
            window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(chart.IsRewindMode);
            Assert.Equal(
                candles[0].Ts / 1_000_000_000.0 + 60,
                chart.Test_GetViewState().CenterTimeSec,
                precision: 6);
            Assert.True(chart.Test_IsReplayCutoffActive);
            Assert.Equal(
                [candles[0].Ts],
                chart.Test_GetDisplayedCandles().Select(candle => candle.Ts));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Rewind_Click_Finds_The_Previous_Candle_Across_A_File_Boundary()
    {
        using var data = new TemporaryBinaryDataset();
        long previousTimestamp = new DateTimeOffset(
            2024, 1, 1, 23, 58, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        long currentTimestamp = new DateTimeOffset(
            2024, 1, 2, 0, 1, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        data.WriteCandles(
            "glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(previousTimestamp, 100, 110, 90, 105, 10, 1));
        data.WriteCandles(
            "glbx-mdp3-20240102-20240102.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(currentTimestamp, 105, 115, 95, 110, 11, 1));
        File.Move(
            data.WriteIndex((20240101, 20240101), (20240102, 20240102)),
            data.PathFor("_index.bin"));
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        Assert.True(chart.JumpToTimestamp(currentTimestamp));
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                currentTimestamp / 1_000_000_000.0,
                0.1,
                0.00000011,
                0.00000001);
            chart.IsRewindMode = true;
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(chart.Test_GetCandleCenterX(0), plot.Center.Y),
                window)!.Value;

            window.MouseMove(pointer, RawInputModifiers.None);
            window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(chart.IsRewindMode);
            Assert.Equal(0, chart.Test_CurrentFileIndex);
            Assert.Equal(
                previousTimestamp / 1_000_000_000.0 + 60,
                chart.Test_GetViewState().CenterTimeSec,
                precision: 6);
            Assert.True(chart.Test_IsReplayCutoffActive);
            Assert.Equal(
                [previousTimestamp],
                chart.Test_GetDisplayedCandles().Select(candle => candle.Ts));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Rewind_Click_On_The_First_Available_Candle_Disables_Mode_Without_Moving()
    {
        using var data = new TemporaryBinaryDataset();
        long timestamp = new DateTimeOffset(
            2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        data.WriteCandles(
            "glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(timestamp, 100, 110, 90, 105, 10, 1));
        File.Move(data.WriteIndex((20240101, 20240101)), data.PathFor("_index.bin"));
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                timestamp / 1_000_000_000.0,
                0.1,
                0.000000105,
                0.00000001);
            chart.IsRewindMode = true;
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(chart.Test_GetCandleCenterX(0), plot.Center.Y),
                window)!.Value;
            double centerBeforeClick = chart.Test_GetViewState().CenterTimeSec;

            window.MouseMove(pointer, RawInputModifiers.None);
            window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.False(chart.IsRewindMode);
            Assert.Equal(centerBeforeClick, chart.Test_GetViewState().CenterTimeSec);
            Assert.Equal(0, chart.Test_CurrentFileIndex);
            Assert.False(chart.Test_IsReplayCutoffActive);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Plot_Reserves_The_Price_Axis_On_The_Left()
    {
        var chart = new CandleChartControl();
        var window = new Window
        {
            Width = 800,
            Height = 500,
            Content = chart
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Rect plot = chart.Test_GetPlotRect();

            Assert.True(plot.Left >= 60);
            Assert.Equal(chart.Bounds.Width, plot.Right, precision: 5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Market_Uses_Last_Close_While_Limit_Uses_The_Right_Click_Price()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Rect plot = chart.Test_GetPlotRect();
            long lastClose = chart.Test_GetDisplayedCandles()[^1].C;
            long limitPrice = lastClose + MarketDataFormat.FixedPointScale;
            chart.Test_SetViewState(
                centerTimeSec: chart.Test_GetViewState().CenterTimeSec,
                secondsPerPixel: chart.Test_GetViewState().SecondsPerPixel,
                centerPrice: limitPrice / (double)MarketDataFormat.FixedPointScale,
                pricePerPixel: 0.25);

            Point pointer = chart.TranslatePoint(plot.Center, window)!.Value;
            window.MouseDown(pointer, MouseButton.Right, RawInputModifiers.None);
            window.MouseUp(pointer, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(limitPrice, chart.Test_ContextMenuPriceFixed);
            Assert.True(chart.PlaceMarketOrderAtLastDisplayedPrice(
                SimulatedOrderSide.Buy));
            Assert.True(chart.PlaceLimitOrderAtContextPrice(
                SimulatedOrderSide.Buy));
            SimulatedOrder[] orders = chart.Test_SimulatedOrders.ToArray();
            Assert.Equal(lastClose, orders[0].PriceFixed);
            Assert.Equal(SimulatedOrderKind.Market, orders[0].Kind);
            Assert.Equal(limitPrice, orders[1].PriceFixed);
            Assert.Equal(SimulatedOrderKind.Limit, orders[1].Kind);
            Assert.Equal(SimulatedOrderSide.Buy, orders[1].Side);

            Dispatcher.UIThread.RunJobs();
            Point closeButton = chart.TranslatePoint(
                chart.Test_GetOrderCloseTargetCenter(orders[1].Id),
                window)!.Value;
            window.MouseDown(closeButton, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(closeButton, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal([orders[0]], chart.Test_SimulatedOrders);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Only_The_Limit_Name_Label_Can_Drag_Its_Price()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(chart.PlaceMarketOrderAtLastDisplayedPrice(
                SimulatedOrderSide.Buy));
            SimulatedOrder market = Assert.Single(chart.Test_SimulatedOrders);
            Dispatcher.UIThread.RunJobs();

            Point localLabelCenter = chart.Test_GetOrderNameTargetCenter(market.Id);
            Assert.True(chart.Test_GetPlotRect().Contains(localLabelCenter));
            Point labelCenter = chart.TranslatePoint(
                localLabelCenter,
                window)!.Value;
            Point moved = new(labelCenter.X, labelCenter.Y - 10);
            window.MouseDown(labelCenter, MouseButton.Left, RawInputModifiers.None);
            Assert.Null(chart.Test_MovingLimitOrderId);
            window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
            window.MouseUp(moved, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(market.PriceFixed,
                Assert.Single(chart.Test_SimulatedOrders).PriceFixed);
            chart.ResetViewport();
            Dispatcher.UIThread.RunJobs();

            var view = chart.Test_GetViewState();
            chart.Test_SetViewState(
                view.CenterTimeSec,
                view.SecondsPerPixel,
                market.PriceFixed / (double)MarketDataFormat.FixedPointScale,
                pricePerPixel: 0.01);
            chart.Test_SetContextMenuPrice(
                market.PriceFixed + MarketDataFormat.FixedPointScale / 10);
            Assert.True(chart.PlaceLimitOrderAtContextPrice(
                SimulatedOrderSide.Buy));
            SimulatedOrder limit = chart.Test_SimulatedOrders[^1];
            Dispatcher.UIThread.RunJobs();
            Point limitLabel = chart.TranslatePoint(
                chart.Test_GetOrderNameTargetCenter(limit.Id),
                window)!.Value;
            Point limitMoved = new(limitLabel.X, limitLabel.Y - 10);
            window.MouseDown(limitLabel, MouseButton.Left, RawInputModifiers.None);
            Assert.Equal(limit.Id, chart.Test_MovingLimitOrderId);
            window.MouseMove(limitMoved, RawInputModifiers.LeftMouseButton);
            window.MouseUp(limitMoved, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            SimulatedOrder movedLimit = chart.Test_SimulatedOrders.Single(
                order => order.Id == limit.Id);
            Assert.True(movedLimit.PriceFixed > limit.PriceFixed);
            Assert.True(chart.Test_GetOrderNameTargetCenter(movedLimit.Id).X <
                        chart.Test_GetPlotRect().Left + 150);

            for (int actionIndex = 0; actionIndex < 2; actionIndex++)
            {
                Point actionLocal = chart.Test_GetOrderActionTargetCenter(
                    movedLimit.Id,
                    actionIndex);
                Point action = chart.TranslatePoint(actionLocal, window)!.Value;
                Point targetLocal = new(
                    actionLocal.X + 80,
                    actionLocal.Y + (actionIndex == 0 ? 40 : -40));
                Point target = chart.TranslatePoint(targetLocal, window)!.Value;
                window.MouseDown(action, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(
                    (movedLimit.Id, actionIndex),
                    chart.Test_DraggedOrderAxis);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                window.MouseUp(target, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Null(chart.Test_DraggedOrderAxis);

                SimulatedOrderAxisKind kind = actionIndex == 0
                    ? SimulatedOrderAxisKind.StopLoss
                    : SimulatedOrderAxisKind.TakeProfit;
                SimulatedOrderAxis axis = Assert.Single(
                    chart.Test_SimulatedOrderAxes,
                    axis => axis.ParentOrderId == movedLimit.Id && axis.Kind == kind);
                Assert.Equal(
                    chart.Test_PriceAtYFixed(targetLocal.Y),
                    axis.PriceFixed);

                Point secondTargetLocal = new(targetLocal.X, targetLocal.Y + 5);
                Point secondTarget = chart.TranslatePoint(
                    secondTargetLocal,
                    window)!.Value;
                window.MouseDown(action, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(secondTarget, RawInputModifiers.LeftMouseButton);
                window.MouseUp(secondTarget, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(
                    chart.Test_SimulatedOrderAxes,
                    existing => existing.ParentOrderId == movedLimit.Id &&
                                existing.Kind == kind);
                Assert.Equal(
                    chart.Test_PriceAtYFixed(secondTargetLocal.Y),
                    chart.Test_SimulatedOrderAxes.Single(
                        existing => existing.ParentOrderId == movedLimit.Id &&
                                    existing.Kind == kind).PriceFixed);
            }

            SimulatedOrderAxis yellow = chart.Test_SimulatedOrderAxes.Single(
                axis => axis.ParentOrderId == movedLimit.Id &&
                        axis.Kind == SimulatedOrderAxisKind.StopLoss);
            Point yellowLabelLocal = chart.Test_GetAxisNameTargetCenter(
                movedLimit.Id,
                SimulatedOrderAxisKind.StopLoss);
            Point yellowLabel = chart.TranslatePoint(yellowLabelLocal, window)!.Value;
            Point yellowMovedLocal = new(yellowLabelLocal.X, yellowLabelLocal.Y - 8);
            Point yellowMoved = chart.TranslatePoint(yellowMovedLocal, window)!.Value;
            window.MouseDown(yellowLabel, MouseButton.Left, RawInputModifiers.None);
            Assert.Equal(
                (movedLimit.Id, SimulatedOrderAxisKind.StopLoss),
                chart.Test_MovingChildAxis);
            window.MouseMove(yellowMoved, RawInputModifiers.LeftMouseButton);
            window.MouseUp(yellowMoved, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(yellow.PriceFixed,
                chart.Test_SimulatedOrderAxes.Single(
                    axis => axis.ParentOrderId == movedLimit.Id &&
                            axis.Kind == SimulatedOrderAxisKind.StopLoss).PriceFixed);

            Point greenClose = chart.TranslatePoint(
                chart.Test_GetAxisCloseTargetCenter(
                    movedLimit.Id,
                    SimulatedOrderAxisKind.TakeProfit),
                window)!.Value;
            window.MouseDown(greenClose, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(greenClose, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(chart.Test_SimulatedOrderAxes,
                axis => axis.ParentOrderId == movedLimit.Id &&
                        axis.Kind == SimulatedOrderAxisKind.TakeProfit);

            Point movedLabelCenter = chart.Test_GetOrderNameTargetCenter(movedLimit.Id);
            Point linePoint = chart.TranslatePoint(
                new Point(chart.Test_GetPlotRect().Center.X, movedLabelCenter.Y),
                window)!.Value;
            Point movedLinePoint = new(linePoint.X, linePoint.Y - 20);
            window.MouseDown(linePoint, MouseButton.Left, RawInputModifiers.None);
            Assert.Null(chart.Test_MovingLimitOrderId);
            window.MouseMove(movedLinePoint, RawInputModifiers.LeftMouseButton);
            window.MouseUp(movedLinePoint, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(movedLimit.PriceFixed,
                chart.Test_SimulatedOrders.Single(
                    order => order.Id == movedLimit.Id).PriceFixed);

            Point parentClose = chart.TranslatePoint(
                chart.Test_GetOrderCloseTargetCenter(movedLimit.Id),
                window)!.Value;
            window.MouseDown(parentClose, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(parentClose, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(chart.Test_SimulatedOrders,
                order => order.Id == movedLimit.Id);
            Assert.DoesNotContain(chart.Test_SimulatedOrderAxes,
                axis => axis.ParentOrderId == movedLimit.Id);

        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Replay_Next_Immediately_Closes_Market_From_The_New_Candle_Wick()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> all =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[4].Ts, 60));
        SimulatedOrderStatistics? publishedStatistics = null;
        chart.SimulatedOrderStatisticsChanged += statistics =>
            publishedStatistics = statistics;
        Assert.True(chart.PlaceMarketOrderAtLastDisplayedPrice(
            SimulatedOrderSide.Buy));
        SimulatedOrder order = Assert.Single(chart.Test_SimulatedOrders);
        Assert.True(chart.Test_SetOrderAxis(
            order.Id,
            SimulatedOrderAxisKind.TakeProfit,
            all[5].H));

        Assert.True(chart.StepReplay(1));

        Assert.Empty(chart.Test_SimulatedOrders);
        CompletedSimulatedOrder completed = Assert.Single(
            chart.Test_CompletedOrders);
        Assert.Equal(SimulatedOrderOutcome.TakeProfit, completed.Outcome);
        Assert.Equal(all[5].H, completed.ExitPriceFixed);
        Assert.NotNull(publishedStatistics);
        Assert.Equal(1, publishedStatistics.Value.TakeProfitCount);
        Assert.Equal(100, publishedStatistics.Value.TakeProfitPercentage);

        chart.ResetSimulatedOrderStatistics();

        Assert.Equal(default, chart.SimulatedOrderStatistics);
        Assert.Equal(default, publishedStatistics.Value);
    }

    [AvaloniaFact]
    public void Replay_Next_Immediately_Activates_Limit_From_The_New_Candle_Wick()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> all =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[4].Ts, 60));
        long limitPrice = all[5].H;
        chart.Test_SetContextMenuPrice(limitPrice);
        Assert.True(chart.PlaceLimitOrderAtContextPrice(
            SimulatedOrderSide.Buy));

        Assert.True(chart.StepReplay(1));

        SimulatedOrder activated = Assert.Single(chart.Test_SimulatedOrders);
        Assert.Equal(SimulatedOrderKind.Limit, activated.Kind);
        Assert.Equal(SimulatedOrderStatus.Active, activated.Status);
        Assert.False(activated.CanMove);
    }

    [Fact]
    public void Replay_Next_Evaluates_Market_Protection_On_Selected_Ltf_Not_Forming_Htf()
    {
        using var data = CreateOrderReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        long minuteSixStart = OrderReplayStart + 5L * 60 *
            MarketDataFormat.NanosecondsPerSecond;
        chart.Test_SetReplayCutoff(CandleEnd(minuteSixStart, 60));
        Assert.True(chart.PlaceMarketOrderAtLastDisplayedPrice(SimulatedOrderSide.Buy));
        SimulatedOrder order = Assert.Single(chart.Test_SimulatedOrders);
        Assert.True(chart.Test_SetOrderAxis(order.Id, SimulatedOrderAxisKind.StopLoss, 90));
        Assert.True(chart.Test_SetOrderAxis(order.Id, SimulatedOrderAxisKind.TakeProfit, 110));

        Assert.True(chart.StepReplay(1));

        Assert.Single(chart.Test_SimulatedOrders);
        Assert.Equal(0, chart.SimulatedOrderStatistics.InvalidCount);

        Assert.True(chart.StepReplay(1));

        CompletedSimulatedOrder completed = Assert.Single(chart.Test_CompletedOrders);
        Assert.Equal(SimulatedOrderOutcome.TakeProfit, completed.Outcome);
        Assert.Equal(0, chart.SimulatedOrderStatistics.InvalidCount);
    }

    [Fact]
    public void Replay_Next_Evaluates_Limit_Activation_On_Selected_Ltf_Not_Forming_Htf()
    {
        using var data = CreateOrderReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        long minuteSixStart = OrderReplayStart + 5L * 60 *
            MarketDataFormat.NanosecondsPerSecond;
        chart.Test_SetReplayCutoff(CandleEnd(minuteSixStart, 60));
        chart.Test_SetContextMenuPrice(100);
        Assert.True(chart.PlaceLimitOrderAtContextPrice(SimulatedOrderSide.Buy));
        SimulatedOrder order = Assert.Single(chart.Test_SimulatedOrders);
        Assert.True(chart.Test_SetOrderAxis(order.Id, SimulatedOrderAxisKind.StopLoss, 90));
        Assert.True(chart.Test_SetOrderAxis(order.Id, SimulatedOrderAxisKind.TakeProfit, 110));

        Assert.True(chart.StepReplay(1));

        SimulatedOrder activated = Assert.Single(chart.Test_SimulatedOrders);
        Assert.Equal(SimulatedOrderStatus.Active, activated.Status);
        Assert.Equal(0, chart.SimulatedOrderStatistics.InvalidCount);

        Assert.True(chart.StepReplay(1));

        CompletedSimulatedOrder completed = Assert.Single(chart.Test_CompletedOrders);
        Assert.Equal(SimulatedOrderOutcome.TakeProfit, completed.Outcome);
        Assert.Equal(0, chart.SimulatedOrderStatistics.InvalidCount);
    }

    [Fact]
    public void Replay_Next_Evaluates_Orders_On_Display_Timeframe_When_Step_Is_Larger()
    {
        using var data = CreateLargeStepOrderReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);

        using (var marketChart = CreateChart(data))
        {
            Assert.True(marketChart.SwitchTimeframe(
                Path.Combine(cacheRoot, "5m"),
                "5m"));
            marketChart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 3_600);
            marketChart.Test_SetReplayCutoff(CandleEnd(LargeStepReplayStart, 5 * 60));
            Assert.True(marketChart.PlaceMarketOrderAtLastDisplayedPrice(
                SimulatedOrderSide.Buy));
            SimulatedOrder market = Assert.Single(marketChart.Test_SimulatedOrders);
            Assert.True(marketChart.Test_SetOrderAxis(
                market.Id,
                SimulatedOrderAxisKind.StopLoss,
                90));
            Assert.True(marketChart.Test_SetOrderAxis(
                market.Id,
                SimulatedOrderAxisKind.TakeProfit,
                110));

            Assert.True(marketChart.StepReplay(1));

            CompletedSimulatedOrder completed = Assert.Single(
                marketChart.Test_CompletedOrders);
            Assert.Equal(SimulatedOrderOutcome.TakeProfit, completed.Outcome);
            Assert.Equal(0, marketChart.SimulatedOrderStatistics.InvalidCount);
        }

        using var limitChart = CreateChart(data);
        Assert.True(limitChart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        limitChart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 3_600);
        limitChart.Test_SetReplayCutoff(CandleEnd(LargeStepReplayStart, 5 * 60));
        limitChart.Test_SetContextMenuPrice(100);
        Assert.True(limitChart.PlaceLimitOrderAtContextPrice(SimulatedOrderSide.Buy));
        SimulatedOrder limit = Assert.Single(limitChart.Test_SimulatedOrders);
        Assert.True(limitChart.Test_SetOrderAxis(
            limit.Id,
            SimulatedOrderAxisKind.StopLoss,
            90));
        Assert.True(limitChart.Test_SetOrderAxis(
            limit.Id,
            SimulatedOrderAxisKind.TakeProfit,
            110));

        Assert.True(limitChart.StepReplay(1));

        CompletedSimulatedOrder completedLimit = Assert.Single(
            limitChart.Test_CompletedOrders);
        Assert.Equal(SimulatedOrderOutcome.TakeProfit, completedLimit.Outcome);
        Assert.Equal(0, limitChart.SimulatedOrderStatistics.InvalidCount);
    }

    [AvaloniaFact]
    public void Initial_Viewport_Shows_1024_Candles_With_Ten_Percent_Right_And_Fifteen_Percent_Price_Margins()
    {
        using var data = new TemporaryBinaryDataset();
        long firstTimestamp = new DateTimeOffset(
            2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        var candles = Enumerable.Range(0, 1_400)
            .Select(index => new TemporaryBinaryDataset.Candle(
                firstTimestamp + index * 60_000_000_000L,
                Open: 1_200,
                High: index < 300 ? 1_000_000 : 2_000,
                Low: index < 300 ? 500 : 1_000,
                Close: 1_800,
                Volume: 100,
                Symbol: 1))
            .ToArray();
        data.WriteCandles("glbx-mdp3-20240101-20240101.ohlcv-1m.bin", candles);
        File.Move(data.WriteIndex((20240101, 20240101)), data.PathFor("_index.bin"));
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 1_440, Height = 810, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Rect plot = chart.Test_GetPlotRect();
            var view = chart.Test_GetViewState();
            IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> loaded =
                chart.Test_GetRingCandles();
            double lastX = chart.Test_GetCandleCenterX(loaded.Count - 1);
            int visibleCount = Enumerable.Range(0, loaded.Count).Count(index =>
            {
                double x = chart.Test_GetCandleCenterX(index);
                return x >= plot.Left - 0.01 && x <= plot.Right + 0.01;
            });

            Assert.Equal(plot.Left + plot.Width * 0.9, lastX, precision: 5);
            Assert.Equal(1_024, visibleCount);
            Assert.Equal(plot.Width * 0.9 / 1_023, chart.Test_GetCandlePitchPixels(), precision: 5);

            double visibleSpan = view.PricePerPixel * plot.Height;
            double visibleMin = view.CenterPrice - visibleSpan / 2;
            double visibleMax = view.CenterPrice + visibleSpan / 2;
            double candleMin = 1_000d / MarketData.Core.MarketDataFormat.FixedPointScale;
            double candleMax = 2_000d / MarketData.Core.MarketDataFormat.FixedPointScale;
            Assert.Equal(0.15, (candleMin - visibleMin) / visibleSpan, precision: 6);
            Assert.Equal(0.15, (visibleMax - candleMax) / visibleSpan, precision: 6);

            var initialView = chart.Test_GetViewState();
            chart.Test_SetViewState(
                centerTimeSec: initialView.CenterTimeSec - 1_000,
                secondsPerPixel: initialView.SecondsPerPixel * 2,
                centerPrice: initialView.CenterPrice + 500,
                pricePerPixel: initialView.PricePerPixel * 3);

            chart.ResetViewport();

            Assert.Equal(initialView, chart.Test_GetViewState());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Crosshair_Snaps_To_The_Nearest_Candle_And_Updates_Ohlcv_Readout()
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> candles =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window
        {
            Width = 800,
            Height = 500,
            Content = chart
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                centerTimeSec: candles[30].Ts / 1_000_000_000.0,
                secondsPerPixel: 10,
                centerPrice: candles[30].Close / 1_000_000_000.0,
                pricePerPixel: 0.00000001);
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(
                new Point(plot.Center.X + 2, plot.Center.Y),
                window)!.Value;

            window.MouseMove(pointer, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(30, chart.Test_HoverLocalIndex);
            Assert.Equal(
                chart.Test_GetCandleCenterX(30),
                chart.Test_GetCrosshairX(),
                precision: 5);
            Assert.Contains("O0.00001003", chart.CandleReadoutText);
            Assert.Contains("H0.00001004", chart.CandleReadoutText);
            Assert.Contains("L0.00001002", chart.CandleReadoutText);
            Assert.Contains("C0.00001004", chart.CandleReadoutText);
            Assert.Contains("V130", chart.CandleReadoutText);
            Assert.Equal("0.00001003", chart.CandleOpenText);
            Assert.Equal("0.00001004", chart.CandleHighText);
            Assert.Equal("0.00001002", chart.CandleLowText);
            Assert.Equal("0.00001004", chart.CandleCloseText);
            Assert.Equal("130", chart.CandleVolumeText);
            Assert.Equal("0 (+0.05%)", chart.CandleChangeText);
            Assert.Equal("lun. 1 Jan. 2024 00:30", CandleChartControl.FormatCrosshairDate(candles[30].Ts));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Standard_Crosshair_Exposes_A_Shared_Axis_Price_Label_Without_Changing_Its_Line_Style()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window { Width = 800, Height = 500, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(
                chart.Test_GetViewState().CenterTimeSec,
                chart.Test_GetViewState().SecondsPerPixel,
                centerPrice: 29_675.25,
                pricePerPixel: 1);
            Rect plot = chart.Test_GetPlotRect();
            Point pointer = chart.TranslatePoint(plot.Center, window)!.Value;

            window.MouseMove(pointer, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var label = chart.Test_GetCrosshairPriceAxisLabel();
            var style = chart.Test_GetPointerGuideStyle();
            Assert.NotNull(label);
            Assert.Equal("29 675,25", label.Value.Text);
            Assert.Equal(plot.Left - 2, label.Value.Bounds.Right, precision: 5);
            Assert.True(style.DrawHorizontal);
            Assert.True(style.IsDashed);
            Assert.Equal(ChartPalette.Text, style.Color);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dragging_XAxis_Stretches_Time_Around_The_Anchor_Without_Panning()
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> candles =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        var window = new Window
        {
            Width = 800,
            Height = 500,
            Content = chart
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            double centerTimeSec = candles[30].Ts / 1_000_000_000.0;
            chart.Test_SetViewState(
                centerTimeSec,
                secondsPerPixel: 1,
                centerPrice: 29_675.25,
                pricePerPixel: 1.75);
            var before = chart.Test_GetViewState();
            Rect plot = chart.Test_GetPlotRect();
            Point localAxisPoint = new(plot.Center.X, plot.Bottom + 12);
            Point axisPoint = chart.TranslatePoint(localAxisPoint, window)!.Value;
            Point stretchedPoint = new(axisPoint.X + 50, axisPoint.Y);

            window.MouseDown(axisPoint, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(stretchedPoint, RawInputModifiers.LeftMouseButton);
            window.MouseUp(stretchedPoint, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var stretched = chart.Test_GetViewState();
            Assert.True(stretched.SecondsPerPixel < before.SecondsPerPixel);
            Assert.Equal(before.CenterTimeSec, stretched.CenterTimeSec, precision: 8);
            Assert.Equal(before.CenterPrice, stretched.CenterPrice);
            Assert.Equal(before.PricePerPixel, stretched.PricePerPixel);

            window.MouseDown(stretchedPoint, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(axisPoint, RawInputModifiers.LeftMouseButton);
            window.MouseUp(axisPoint, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(before.SecondsPerPixel, chart.Test_GetViewState().SecondsPerPixel, precision: 8);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void DisplayValidation_Accepts_Realistic_FixedPoint_Futures_Prices()
    {
        Assert.True(CandleChartControl.IsValidRecord(
            1_793_232_000_000_000_000L,
            29_675_000_000_000L,
            29_682_000_000_000L,
            29_669_000_000_000L,
            29_680_250_000_000L));
        Assert.False(CandleChartControl.IsValidRecord(
            1_793_232_000_000_000_000L,
            29_675_000_000_000L,
            29_670_000_000_000L,
            29_669_000_000_000L,
            29_680_250_000_000L));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(3_600)]
    [InlineData(86_400)]
    public void XAxis_Formats_Unix_Time_As_Readable_Utc_Labels(int stepSeconds)
    {
        double timestamp = new DateTimeOffset(
            2026, 12, 1, 15, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.Equal("mar. 1 Dec. 2026 15:30", CandleChartControl.FormatXAxisLabel(
            timestamp,
            stepSeconds));
    }

    [Theory]
    [InlineData(28325.12, "28 325,12")]
    [InlineData(12, "12,00")]
    [InlineData(-1234.5, "-1 234,50")]
    public void YAxis_Formats_FixedPoint_Prices_With_Grouping_And_Cents(
        double price,
        string expected)
    {
        Assert.Equal(expected, CandleChartControl.FormatYAxisLabel(price));
    }

    [Fact]
    public void SwitchTimeframe_Loads_Precomputed_Candles_With_Exact_Ohlcv()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [3]);
        using var chart = CreateChart(data);

        bool switched = chart.SwitchTimeframe(Path.Combine(cacheRoot, "3m"), "3m");

        Assert.True(switched);
        var candles = chart.Test_GetRingCandles();
        Assert.Equal(4, candles.Count);
        Assert.Equal(10_000, candles[0].O);
        Assert.Equal(10_012, candles[0].H);
        Assert.Equal(9_990, candles[0].L);
        Assert.Equal(10_007, candles[0].C);
        Assert.Equal((uint)303, candles[0].V);
        Assert.Equal((byte)1, candles[0].Sym);
        Assert.Equal(candles.Count, candles.Select(candle => candle.Ts).Distinct().Count());
    }

    [Fact]
    public void SwitchTimeframe_Preserves_Viewport_And_Uses_Nested_Time_Widths()
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> source =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 60);
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        double centerTimeSec = source[30].Ts / 1_000_000_000.0;
        chart.Test_SetViewState(
            centerTimeSec,
            secondsPerPixel: 10,
            centerPrice: 29_675.25,
            pricePerPixel: 1.75);
        var originalView = chart.Test_GetViewState();
        double oneMinutePitch = chart.Test_GetCandlePitchPixels();

        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));

        var fiveMinuteView = chart.Test_GetViewState();
        Assert.Equal(originalView, fiveMinuteView);
        Assert.Equal(oneMinutePitch * 5, chart.Test_GetCandlePitchPixels(), precision: 10);
        Assert.Contains(
            chart.Test_GetRingCandles(),
            candle => candle.Ts <= source[30].Ts &&
                      source[30].Ts < candle.Ts + 5L * 60 * 1_000_000_000L);

        Assert.True(chart.SwitchTimeframe(data.DirectoryPath, "1m"));
        Assert.Equal(originalView, chart.Test_GetViewState());
        Assert.Equal(oneMinutePitch, chart.Test_GetCandlePitchPixels(), precision: 10);
    }

    [AvaloniaTheory]
    [InlineData(1_024, 5_116)]
    [InlineData(2_048, 1_024)]
    public void Switching_To_A_Finer_Timeframe_Uses_The_Normal_Or_Exceptional_Viewport_Rule(
        int previousVisibleCount,
        int expectedVisibleCount)
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> source =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 20_000);
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        var window = new Window { Width = 1_440, Height = 810, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Rect plot = chart.Test_GetPlotRect();
            chart.Test_SetViewState(
                source[10_000].Ts / 1_000_000_000.0,
                ChartCandleWindowPolicy.Default.SecondsPerPixelForVisibleCount(
                    plot.Width,
                    candleDurationSeconds: 300,
                    previousVisibleCount),
                centerPrice: 29_675.25,
                pricePerPixel: 1.75);

            Assert.True(chart.SwitchTimeframe(data.DirectoryPath, "1m"));

            double actualVisibleCount = ChartCandleWindowPolicy.Default.GetVisibleCandleCount(
                plot.Width,
                candleDurationSeconds: 60,
                chart.Test_GetViewState().SecondsPerPixel);
            Assert.Equal(expectedVisibleCount, actualVisibleCount, precision: 8);
        }
        finally
        {
            window.Close();
            chart.Dispose();
        }
    }

    [AvaloniaFact]
    public void Switching_To_A_Much_Finer_Timeframe_Clamps_The_Viewport_To_The_Exceptional_Limit()
    {
        using var data = new TemporaryBinaryDataset();
        IReadOnlyList<TemporaryBinaryDataset.Candle> source =
            data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 20_000);
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [15]);
        var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "15m"), "15m"));
        var window = new Window { Width = 1_440, Height = 810, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Rect plot = chart.Test_GetPlotRect();
            chart.Test_SetViewState(
                source[10_000].Ts / 1_000_000_000.0,
                ChartCandleWindowPolicy.Default.SecondsPerPixelForVisibleCount(
                    plot.Width,
                    candleDurationSeconds: 900,
                    visibleCandleCount: 1_024),
                centerPrice: 29_675.25,
                pricePerPixel: 1.75);

            Assert.True(chart.SwitchTimeframe(data.DirectoryPath, "1m"));

            double actualVisibleCount = ChartCandleWindowPolicy.Default.GetVisibleCandleCount(
                plot.Width,
                candleDurationSeconds: 60,
                chart.Test_GetViewState().SecondsPerPixel);
            Assert.Equal(6_144, actualVisibleCount, precision: 8);
        }
        finally
        {
            window.Close();
            chart.Dispose();
        }
    }

    [Fact]
    public void SwitchTimeframe_Preserves_The_Exact_Replay_Cutoff()
    {
        using var data = CreateReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        long cutoff = CandleEnd(chart.Test_GetRingCandles()[6].Ts, 60);
        chart.Test_SetReplayCutoff(cutoff);

        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);

        Assert.True(chart.Test_IsReplayCutoffActive);
        Assert.Equal(cutoff, chart.Test_ReplayCutoffTimestampNs);
        Assert.All(
            chart.Test_GetDisplayedCandles(),
            candle => Assert.True(candle.Ts <= cutoff));

        Assert.True(chart.SwitchTimeframe(
            data.DirectoryPath,
            "1m",
            preserveReplayState: false));
        Assert.False(chart.Test_IsReplayCutoffActive);
    }

    [Fact]
    public void Replay_Next_With_The_Display_Timeframe_Reveals_Exactly_One_Candle()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> all =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[4].Ts, 60));
        var view = chart.Test_GetViewState();

        Assert.True(chart.StepReplay(1));

        Assert.Equal(6, chart.Test_GetDisplayedCandles().Count);
        Assert.Equal(all[5], chart.Test_GetDisplayedCandles()[5]);
        Assert.Equal(view, chart.Test_GetViewState());
    }

    [Fact]
    public void Replay_Next_With_A_Larger_Step_Reveals_All_Required_Display_Candles()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> all =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 5 * 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[4].Ts, 60));

        Assert.True(chart.StepReplay(1));

        Assert.Equal(10, chart.Test_GetDisplayedCandles().Count);
        Assert.Equal(all[9], chart.Test_GetDisplayedCandles()[9]);
    }

    [Fact]
    public void Replay_Next_With_A_Smaller_Step_Evolves_The_Forming_Display_Candle()
    {
        using var data = CreateReplayDataset();
        string cacheRoot = data.PathFor("timeframes");
        BinaryTimeframeConverter.Convert(data.DirectoryPath, cacheRoot, [5]);
        using var chart = CreateChart(data);
        Assert.True(chart.SwitchTimeframe(Path.Combine(cacheRoot, "5m"), "5m"));
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> complete =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(complete[0].Ts, 5 * 60));
        chart.Test_SetContextMenuPrice(1_520);
        Assert.True(chart.PlaceLimitOrderAtContextPrice(
            SimulatedOrderSide.Buy));

        Assert.True(chart.StepReplay(1));

        CandleChartControl.CandleIndex.CandleItem firstPartial =
            chart.Test_GetDisplayedCandles()[1];
        Assert.Equal(2, chart.Test_GetDisplayedCandles().Count);
        Assert.Equal(1_500, firstPartial.O);
        Assert.Equal(1_550, firstPartial.H);
        Assert.Equal(1_490, firstPartial.L);
        Assert.Equal(1_540, firstPartial.C);
        Assert.Equal(15U, firstPartial.V);
        Assert.NotEqual(complete[1], firstPartial);
        Assert.Equal(
            SimulatedOrderStatus.Active,
            Assert.Single(chart.Test_SimulatedOrders).Status);

        Assert.True(chart.StepReplay(1));

        CandleChartControl.CandleIndex.CandleItem secondPartial =
            chart.Test_GetDisplayedCandles()[1];
        Assert.Equal(1_500, secondPartial.O);
        Assert.Equal(1_650, secondPartial.H);
        Assert.Equal(1_490, secondPartial.L);
        Assert.Equal(1_640, secondPartial.C);
        Assert.Equal(31U, secondPartial.V);
        Assert.NotEqual(complete[1], secondPartial);
    }

    [Fact]
    public void Replay_Previous_Reverses_The_Selected_Step_Without_Recentering()
    {
        using var data = CreateReplayDataset();
        using var chart = CreateChart(data);
        IReadOnlyList<CandleChartControl.CandleIndex.CandleItem> all =
            chart.Test_GetRingCandles();
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 5 * 60);
        chart.Test_SetReplayCutoff(CandleEnd(all[9].Ts, 60));
        var view = chart.Test_GetViewState();

        Assert.True(chart.StepReplay(-1));

        Assert.Equal(5, chart.Test_GetDisplayedCandles().Count);
        Assert.Equal(all[4], chart.Test_GetDisplayedCandles()[4]);
        Assert.Equal(view, chart.Test_GetViewState());
    }

    [Fact]
    public void Replay_Next_And_Previous_Cross_File_Boundaries_Without_Data_Loss()
    {
        using var data = new TemporaryBinaryDataset();
        long minute = 60L * MarketData.Core.MarketDataFormat.NanosecondsPerSecond;
        long firstTimestamp = new DateTimeOffset(
            2024, 1, 1, 23, 59, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            MarketData.Core.MarketDataFormat.NanosecondsPerSecond;
        long secondTimestamp = firstTimestamp + minute;
        data.WriteCandles(
            "glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(
                firstTimestamp, 1_000, 1_050, 990, 1_040, 10, 1));
        data.WriteCandles(
            "glbx-mdp3-20240102-20240102.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(
                secondTimestamp, 1_100, 1_150, 1_090, 1_140, 11, 1));
        File.Move(
            data.WriteIndex((20240101, 20240101), (20240102, 20240102)),
            data.PathFor("_index.bin"));
        using var chart = CreateChart(data);
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(firstTimestamp, 60));

        Assert.True(chart.StepReplay(1));
        Assert.Equal(secondTimestamp, Assert.Single(chart.Test_GetDisplayedCandles()).Ts);

        Assert.True(chart.StepReplay(-1));
        Assert.Equal(firstTimestamp, Assert.Single(chart.Test_GetDisplayedCandles()).Ts);
    }

    [Fact]
    public void JumpToDate_Rejects_A_Gap_Without_Moving_The_Chart()
    {
        using var data = new TemporaryBinaryDataset();
        long firstTimestamp = new DateTimeOffset(
            2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
        long secondTimestamp = new DateTimeOffset(
            2024, 1, 15, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
        data.WriteCandles(
            "glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(
                firstTimestamp, 10_000, 10_010, 9_990, 10_005, 100, 1));
        data.WriteCandles(
            "glbx-mdp3-20240115-20240115.ohlcv-1m.bin",
            new TemporaryBinaryDataset.Candle(
                secondTimestamp, 10_100, 10_110, 10_090, 10_105, 100, 1));
        string index = data.WriteIndex((20240101, 20240101), (20240115, 20240115));
        File.Move(index, data.PathFor("_index.bin"));
        using var chart = CreateChart(data);
        var beforeCandles = chart.Test_GetRingCandles().ToArray();

        Assert.True(chart.TryGetAvailableDateRange(
            out DateOnly firstDate,
            out DateOnly lastDate,
            out _,
            out _));
        Assert.Equal(new DateOnly(2024, 1, 1), firstDate);
        Assert.Equal(new DateOnly(2024, 1, 15), lastDate);
        Assert.False(chart.JumpToDate(20240110));
        Assert.Equal(beforeCandles, chart.Test_GetRingCandles());
        Assert.Equal(0, chart.Test_CurrentFileIndex);
    }

    [Fact]
    public void JumpToTimestamp_Uses_The_First_Candle_At_Or_After_The_Selected_Time()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(
            fileCount: 1,
            candlesPerFile: 2_000,
            firstDateOverride: new DateOnly(2024, 1, 1));
        using var chart = CreateChart(data);
        long requestedTimestamp = new DateTimeOffset(
            2024, 1, 1, 12, 34, 30, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;
        long expectedTimestamp = new DateTimeOffset(
            2024, 1, 1, 12, 35, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            1_000_000_000L;

        Assert.True(chart.JumpToTimestamp(requestedTimestamp));

        var afterJump = chart.Test_GetRingCandles();
        Assert.Contains(afterJump, candle => candle.Ts == expectedTimestamp);
        Assert.DoesNotContain(afterJump, candle => candle.Ts == requestedTimestamp);
        Assert.Contains(expected, candle => candle.Ts == expectedTimestamp);
        Assert.Equal(
            expectedTimestamp / 1_000_000_000.0,
            chart.Test_GetViewState().CenterTimeSec,
            precision: 8);
    }

    [Fact]
    public void Next_Traverses_All_Files_Without_Loss_Duplicate_Or_Field_Corruption()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 3, candlesPerFile: 2_500);
        using var chart = CreateChart(data);
        var visited = new List<CandleChartControl.CandleIndex.CandleItem>();

        Assert.Equal(7_168, chart.Test_WindowCount);

        visited.AddRange(chart.Test_GetRingCandles());
        AssertRingMatchesSource(chart, expected);

        int moves = 0;
        while (chart.Test_AdvanceCandlesNext())
        {
            moves++;
            Assert.True(moves < 20, "La navigation Next ne doit pas boucler.");
            visited.AddRange(chart.Test_GetLastAddedCandles());
            AssertRingMatchesSource(chart, expected);
        }

        Assert.Equal(7_500, visited.Count);
        Assert.Equal(visited.Count, visited.Select(x => x.Ts).Distinct().Count());
        Assert.Equal(expected.Select(x => x.Ts), visited.Select(x => x.Ts));
        Assert.Equal(2, chart.Test_GetUiLoadedFileIdx());

    }

    [Fact]
    public void Previous_Returns_From_End_To_The_First_File_Without_Duplicating_The_Ring()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 3, candlesPerFile: 2_500);
        using var chart = CreateChart(data);

        while (chart.Test_AdvanceCandlesNext())
        {
        }

        int moves = 0;
        while (chart.Test_AdvanceCandlesPrevious())
        {
            moves++;
            Assert.True(moves < 20, "La navigation Previous ne doit pas boucler.");
            AssertRingMatchesSource(chart, expected);
        }

        Assert.Equal(0, chart.Test_GetUiLoadedFileIdx());
        var finalRing = chart.Test_GetRingCandles();
        Assert.Equal(
            expected.Take(finalRing.Count).Select(x => x.Ts),
            finalRing.Select(x => x.Ts));

    }

    [Fact]
    public void Alternating_Public_Next_And_Previous_Restores_The_Initial_Window()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 2, candlesPerFile: 2_500);
        using var chart = CreateChart(data);
        var initial = chart.Test_GetRingCandles().ToArray();

        chart.LoadNext();
        Assert.NotEqual(initial.Select(x => x.Ts), chart.Test_GetRingCandles().Select(x => x.Ts));
        AssertRingMatchesSource(chart, expected);

        chart.LoadPrevious();

        Assert.Equal(initial, chart.Test_GetRingCandles());
    }

    [Fact]
    public void Jump_To_Date_Then_Next_And_Previous_Restores_The_Jumped_Window()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(
            fileCount: 3,
            candlesPerFile: 7_000,
            firstDateOverride: new DateOnly(2010, 6, 20));
        using var chart = CreateChart(data);

        Assert.True(chart.JumpToDate(20100627));
        Assert.Equal(1, chart.Test_GetUiLoadedFileIdx());

        var jumped = chart.Test_GetRingCandles().ToArray();
        int jumpedStart = expected
            .Select((candle, index) => (candle, index))
            .First(item => item.candle.Ts == jumped[0].Ts)
            .index;
        Assert.True(jumpedStart >= 0);
        Assert.Equal(
            expected.Skip(jumpedStart).Take(jumped.Length).Select(candle => candle.Ts),
            jumped.Select(candle => candle.Ts));
        long targetDayStart = new DateTimeOffset(
            2010, 6, 27, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
        Assert.Contains(jumped, candle => candle.Ts == targetDayStart);
        AssertRingMatchesSource(chart, expected);

        chart.LoadNext();
        Assert.True(chart.Test_GetRingCandles()[0].Ts > jumped[0].Ts);

        chart.LoadPrevious();
        Assert.Equal(jumped, chart.Test_GetRingCandles());

        chart.LoadPrevious();
        Assert.True(chart.Test_GetRingCandles()[0].Ts < jumped[0].Ts);

        chart.LoadNext();
        Assert.Equal(jumped, chart.Test_GetRingCandles());
    }

    [Fact]
    public void Jump_Then_Traverses_Every_File_Boundary_In_Both_Directions_Without_Recentering()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(
            fileCount: 3,
            candlesPerFile: 7_000,
            firstDateOverride: new DateOnly(2010, 6, 20));
        using var chart = CreateChart(data);

        Assert.True(chart.JumpToDate(20100627));
        SetStableViewState(chart);

        var visitedNext = chart.Test_GetRingCandles().ToList();
        int jumpedStart = expected
            .Select((candle, index) => (candle, index))
            .First(item => item.candle.Ts == visitedNext[0].Ts)
            .index;
        Assert.True(jumpedStart >= 0);
        int jumpedEndExclusive = jumpedStart + visitedNext.Count;
        int nextMoves = 0;
        while (AdvanceAndAssertViewPreserved(chart, forward: true))
        {
            nextMoves++;
            Assert.True(nextMoves < 30, "La navigation après Jump ne doit pas boucler.");
            visitedNext.AddRange(chart.Test_GetLastAddedCandles());
            AssertRingMatchesSource(chart, expected);
        }

        Assert.Equal(2, chart.Test_GetUiLoadedFileIdx());
        Assert.Equal(
            expected.Skip(jumpedStart).Select(candle => candle.Ts),
            visitedNext.Select(candle => candle.Ts));
        Assert.Equal(
            visitedNext.Count,
            visitedNext.Select(candle => candle.Ts).Distinct().Count());

        Assert.True(chart.JumpToDate(20100627));
        SetStableViewState(chart);

        var visitedPrevious = chart.Test_GetRingCandles().ToList();
        int previousMoves = 0;
        while (AdvanceAndAssertViewPreserved(chart, forward: false))
        {
            previousMoves++;
            Assert.True(previousMoves < 30, "La navigation après Jump ne doit pas boucler.");
            visitedPrevious.AddRange(chart.Test_GetLastAddedPreviousCandles());
            AssertRingMatchesSource(chart, expected);
        }

        Assert.Equal(0, chart.Test_GetUiLoadedFileIdx());
        var previousTimestamps = visitedPrevious
            .Select(candle => candle.Ts)
            .OrderBy(timestamp => timestamp)
            .ToArray();
        Assert.Equal(
            expected.Take(jumpedEndExclusive).Select(candle => candle.Ts),
            previousTimestamps);
        Assert.Equal(previousTimestamps.Length, previousTimestamps.Distinct().Count());
    }

    [Fact]
    public void Ring_Buffer_Wraps_While_Preserving_Logical_Order_And_All_Fields()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 15_000);
        using var chart = CreateChart(data);

        Assert.Equal(0, chart.Test_GetRingHead());
        Assert.True(chart.Test_AdvanceCandlesNext());
        Assert.True(chart.Test_AdvanceCandlesNext());

        Assert.NotEqual(0, chart.Test_GetRingHead());
        AssertRingMatchesSource(chart, expected);
        Assert.Equal(7_168, chart.Test_GetRingCandles().Count);
        Assert.Equal(
            chart.Test_GetRingCandles().Count,
            chart.Test_GetRingCandles().Select(x => x.Ts).Distinct().Count());

    }

    [Fact]
    public void Repeated_Open_Navigate_Dispose_Releases_All_Mapped_Files()
    {
        string directory;
        using (var data = new TemporaryBinaryDataset())
        {
            directory = data.DirectoryPath;
            data.WriteNavigationDataset(fileCount: 2, candlesPerFile: 2_500);

            for (int iteration = 0; iteration < 50; iteration++)
            {
                using var chart = CreateChart(data);
                chart.LoadNext();
                chart.LoadPrevious();
            }
        }

        Assert.False(Directory.Exists(directory));
    }

    [AvaloniaFact]
    public void CenterOnTimestamp_Loads_History_Outside_The_Window_And_Keeps_The_Replay_Cursor()
    {
        using var data = CreateLongDataset(20_000, out var candles);
        using var chart = CreateChart(data);
        Assert.True(chart.JumpToTimestamp(candles[^1].Ts));
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        long cutoff = CandleEnd(candles[^1].Ts, 60);
        chart.Test_SetReplayCutoff(cutoff);
        var target = candles[100];
        Assert.DoesNotContain(chart.Test_GetRingCandles(), item => item.Ts == target.Ts);
        var window = new Window { Width = 900, Height = 500, Content = chart };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(chart.CenterOnTimestamp(target.Ts));

            Assert.Contains(chart.Test_GetRingCandles(), item => item.Ts == target.Ts);
            Assert.Equal(cutoff, chart.Test_ReplayCutoffTimestampNs);
            Assert.False(chart.IsReplayCursorLoaded);
            var view = chart.Test_GetViewState();
            Assert.Equal(target.Ts / 1_000_000_000.0, view.CenterTimeSec, 6);
            // The price axis follows the bars: the target close is on screen.
            double halfRange = chart.Test_GetPlotRect().Height * view.PricePerPixel / 2;
            double close = target.Close / (double)MarketDataFormat.FixedPointScale;
            Assert.InRange(close, view.CenterPrice - halfRange, view.CenterPrice + halfRange);

            // The next replay step reloads the window around the untouched cursor.
            Assert.True(chart.StepReplay(-1));
            Assert.True(chart.IsReplayCursorLoaded);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CenterOnTimestamp_Refuses_An_Instant_After_The_Replay_Cursor()
    {
        using var data = CreateLongDataset(200, out var candles);
        using var chart = CreateChart(data);
        chart.ConfigureReplay(data.DirectoryPath, "1m", stepSeconds: 60);
        chart.Test_SetReplayCutoff(CandleEnd(candles[50].Ts, 60));
        var before = chart.Test_GetViewState();

        Assert.False(chart.CenterOnTimestamp(candles[60].Ts));
        Assert.Equal(before, chart.Test_GetViewState());
        Assert.True(chart.CenterOnTimestamp(candles[40].Ts));
    }

    // One contract file of 1 minute bars whose price rises steadily (far apart regions differ in price).
    private static TemporaryBinaryDataset CreateLongDataset(
        int count, out TemporaryBinaryDataset.Candle[] candles)
    {
        var data = new TemporaryBinaryDataset();
        long first = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            MarketDataFormat.NanosecondsPerSecond;
        const long scale = MarketDataFormat.FixedPointScale;
        candles = Enumerable.Range(0, count)
            .Select(index =>
            {
                long open = (10_000 + index) * scale;
                return new TemporaryBinaryDataset.Candle(
                    first + index * 60L * MarketDataFormat.NanosecondsPerSecond,
                    open, open + scale / 2, open - scale / 2, open + scale / 4, 10, 1);
            })
            .ToArray();
        DateTimeOffset last = DateTimeOffset.FromUnixTimeSeconds(
            candles[^1].Ts / MarketDataFormat.NanosecondsPerSecond);
        uint endYmd = checked((uint)(last.Year * 10_000 + last.Month * 100 + last.Day));
        data.WriteCandles($"glbx-mdp3-20240101-{endYmd}.ohlcv-1m.bin", candles);
        File.Move(data.WriteIndex((20240101, endYmd)), data.PathFor("_index.bin"));
        return data;
    }

    private static CandleChartControl CreateChart(TemporaryBinaryDataset data)
    {
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        return chart;
    }

    private static TemporaryBinaryDataset CreateReplayDataset()
    {
        var data = new TemporaryBinaryDataset();
        long firstTimestamp = new DateTimeOffset(
            2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
            MarketData.Core.MarketDataFormat.NanosecondsPerSecond;
        var candles = Enumerable.Range(0, 15)
            .Select(index =>
            {
                long open = 1_000 + index * 100;
                return new TemporaryBinaryDataset.Candle(
                    firstTimestamp + index * 60L *
                    MarketData.Core.MarketDataFormat.NanosecondsPerSecond,
                    open,
                    open + 50,
                    open - 10,
                    open + 40,
                    checked((uint)(10 + index)),
                    1);
            })
            .ToArray();
        data.WriteCandles(
            "glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
            candles);
        File.Move(
            data.WriteIndex((20240101, 20240101)),
            data.PathFor("_index.bin"));
        return data;
    }

    private static readonly long OrderReplayStart = new DateTimeOffset(
        2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
        MarketDataFormat.NanosecondsPerSecond;

    private static TemporaryBinaryDataset CreateOrderReplayDataset()
    {
        var data = new TemporaryBinaryDataset();
        long minute = 60L * MarketDataFormat.NanosecondsPerSecond;
        var candles = new[]
        {
            new TemporaryBinaryDataset.Candle(OrderReplayStart, 100, 101, 99, 100, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + minute, 100, 101, 99, 100, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 2 * minute, 100, 101, 99, 100, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 3 * minute, 100, 101, 99, 100, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 4 * minute, 100, 101, 99, 100, 1, 1),
            // These extremes belong to the forming HTF candle before the order exists.
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 5 * minute, 100, 120, 80, 105, 1, 1),
            // The selected 1m replay candle triggers the limit without touching an exit.
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 6 * minute, 105, 106, 99, 101, 1, 1),
            // The following selected 1m candle reaches only the take profit.
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 7 * minute, 101, 112, 100, 111, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 8 * minute, 111, 112, 109, 110, 1, 1),
            new TemporaryBinaryDataset.Candle(OrderReplayStart + 9 * minute, 110, 111, 109, 110, 1, 1)
        };
        data.WriteCandles("glbx-mdp3-20240101-20240101.ohlcv-1m.bin", candles);
        File.Move(
            data.WriteIndex((20240101, 20240101)),
            data.PathFor("_index.bin"));
        return data;
    }

    private static readonly long LargeStepReplayStart = new DateTimeOffset(
        2024, 1, 2, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() *
        MarketDataFormat.NanosecondsPerSecond;

    private static TemporaryBinaryDataset CreateLargeStepOrderReplayDataset()
    {
        var data = new TemporaryBinaryDataset();
        long minute = 60L * MarketDataFormat.NanosecondsPerSecond;
        var candles = Enumerable.Range(0, 70)
            .Select(index =>
            {
                (long high, long low, long close) = index switch
                {
                    >= 5 and <= 9 => (106, 99, 101),
                    >= 10 and <= 14 => (112, 99, 111),
                    >= 15 and <= 19 => (106, 80, 95),
                    _ => (106, 99, 105)
                };
                return new TemporaryBinaryDataset.Candle(
                    LargeStepReplayStart + index * minute,
                    105,
                    high,
                    low,
                    close,
                    1,
                    1);
            })
            .ToArray();
        data.WriteCandles("glbx-mdp3-20240102-20240102.ohlcv-1m.bin", candles);
        File.Move(
            data.WriteIndex((20240102, 20240102)),
            data.PathFor("_index.bin"));
        return data;
    }

    private static long CandleEnd(long timestampNs, int durationSeconds)
        => checked(
            timestampNs +
            (long)durationSeconds *
            MarketData.Core.MarketDataFormat.NanosecondsPerSecond -
            1);

    private static void SetStableViewState(CandleChartControl chart)
    {
        double firstTimeSec = chart.Test_GetRingCandles()[0].Ts / 1_000_000_000.0;
        chart.Test_SetViewState(
            centerTimeSec: firstTimeSec + 12_345,
            secondsPerPixel: 17.5,
            centerPrice: 42_000.25,
            pricePerPixel: 3.75);
    }

    private static bool AdvanceAndAssertViewPreserved(
        CandleChartControl chart,
        bool forward)
    {
        var beforeRing = chart.Test_GetRingCandles();
        var beforeView = chart.Test_GetViewState();

        bool moved = forward
            ? chart.Test_AdvanceCandlesNext()
            : chart.Test_AdvanceCandlesPrevious();
        if (!moved)
        {
            Assert.Equal(beforeRing, chart.Test_GetRingCandles());
            Assert.Equal(beforeView, chart.Test_GetViewState());
            return false;
        }

        var afterView = chart.Test_GetViewState();
        Assert.True(afterView.XInited);
        Assert.True(afterView.YInited);
        Assert.Equal(beforeView.SecondsPerPixel, afterView.SecondsPerPixel);
        Assert.Equal(beforeView.CenterPrice, afterView.CenterPrice);
        Assert.Equal(beforeView.PricePerPixel, afterView.PricePerPixel);
        Assert.Equal(beforeView.CenterTimeSec, afterView.CenterTimeSec);

        return true;
    }

    private static void AssertRingMatchesSource(
        CandleChartControl chart,
        IReadOnlyList<TemporaryBinaryDataset.Candle> source)
    {
        var byTimestamp = source.ToDictionary(x => x.Ts);
        var ring = chart.Test_GetRingCandles();

        Assert.NotEmpty(ring);
        Assert.True(ring.Count <= chart.Test_WindowCount);
        Assert.Equal(ring.Count, ring.Select(x => x.Ts).Distinct().Count());

        for (int i = 0; i < ring.Count; i++)
        {
            if (i > 0)
                Assert.True(ring[i].Ts > ring[i - 1].Ts);

            var expected = byTimestamp[ring[i].Ts];
            Assert.Equal(expected.Open, ring[i].O);
            Assert.Equal(expected.High, ring[i].H);
            Assert.Equal(expected.Low, ring[i].L);
            Assert.Equal(expected.Close, ring[i].C);
            Assert.Equal(expected.Volume, ring[i].V);
            Assert.Equal(expected.Symbol, ring[i].Sym);
        }
    }
}
