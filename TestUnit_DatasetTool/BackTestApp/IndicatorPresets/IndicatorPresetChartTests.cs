using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.IndicatorPresets;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using static DatasetToolTest.BackTestApp.IndicatorPresets.IndicatorTestMarket;

namespace DatasetToolTest.BackTestApp.IndicatorPresets;

/// <summary>Indicator Presets on the main chart: overlay on the candles, panels synchronised with the chart, trades.</summary>
public sealed class IndicatorPresetChartTests
{
    private static IndicatorPresetChartIndicator Instance(IndicatorPresetLibrary library, string name) =>
        new(Guid.NewGuid(), library.Find(name)!, () => library.Compile(library.Find(name)!), IndicatorSessionCalendar.CmeEquityFutures, () => Minute);

    private static void Feed(IndicatorPresetChartIndicator indicator, IEnumerable<IndicatorCandle> candles)
    {
        indicator.Reset();
        const double scale = MarketDataFormat.FixedPointScale;
        foreach (var c in candles)
            indicator.OnCandle(c.TimestampNs, (long)(c.Open * scale), (long)(c.High * scale), (long)(c.Low * scale), (long)(c.Close * scale),
                (uint)c.Volume, 1, scale);
    }

    [Fact]
    public void Chart_instance_fed_by_the_chart_gives_the_engine_result_and_can_be_fed_again()
    {
        var library = new IndicatorPresetLibrary();
        var market = Create(minutes: 200);
        var rsi = Instance(library, "RSI");
        Feed(rsi, market.Candles);
        AssertSeries(Run(library, library.Find("RSI")!, market, withTrades: false)["RSI"].Values, rsi.Result["RSI"].Values, 1e-9);

        // The chart resets and feeds again after each change: no accumulation from the previous feed.
        Feed(rsi, market.Candles.Take(100));
        Assert.Equal(100, rsi.Result.Timestamps.Count);
        Feed(rsi, market.Candles);
        AssertSeries(Run(library, library.Find("RSI")!, market, withTrades: false)["RSI"].Values, rsi.Result["RSI"].Values, 1e-9);
    }

    [AvaloniaFact]
    public void Trades_are_used_only_on_covered_days_and_missing_days_are_requested_once()
    {
        var library = new IndicatorPresetLibrary();
        // 21:30 → 02:10 UTC: two UTC days.
        var market = Create(minutes: 280);
        var cvd = Instance(library, "CVD");
        var requests = new List<IReadOnlyList<DateOnly>>();
        cvd.TradesNeeded += (_, days) => requests.Add(days);
        Feed(cvd, market.Candles);
        var drawing = new Avalonia.Media.DrawingGroup();
        Assert.True(cvd.Program.ReadsTrades);
        cvd.Render(drawing.Open(), new Avalonia.Rect(0, 0, 800, 400), ts => ts / 1e9, v => v);
        cvd.Render(drawing.Open(), new Avalonia.Rect(0, 0, 800, 400), ts => ts / 1e9, v => v);
        var requested = Assert.Single(requests);
        Assert.Equal([new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 3)], requested);

        // Only the first day is loaded: the second one has invalid trade data, not a flat CVD.
        var firstDay = IndicatorPresetChartIndicator.DayRange(new DateOnly(2026, 11, 2));
        cvd.SetTrades(market.Trades.Select("NQZ6", firstDay.From, firstDay.To), [firstDay]);
        Feed(cvd, market.Candles);
        var expected = Run(library, library.Find("CVD")!, market)["CVD"].Values;
        var values = cvd.Result["CVD"].Values;
        for (int i = 0; i < market.Candles.Length; i++)
        {
            if (market.Candles[i].TimestampNs < firstDay.To) Assert.Equal(expected[i], values[i], 9);
            else Assert.True(double.IsNaN(values[i]));
        }
        Assert.True(cvd.Result.TradesAvailable);
    }

    [AvaloniaFact]
    public void Main_window_adds_presets_on_the_chart_and_in_a_synchronised_panel_then_removes_them()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 80);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? main = null;
        try
        {
            main = new MainWindow(data.DirectoryPath);
            var library = new IndicatorPresetLibrary();
            main.Test_SetIndicatorPresets(library);
            main.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = main.AttachedChart!;

            string sma = main.AddIndicatorPreset(library.Find("SMA")!.Id)!;
            string rsi = main.AddIndicatorPreset(library.Find("RSI")!.Id)!;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("SMA", chart.Test_ActiveIndicatorNames);
            Assert.Contains("RSI", chart.Test_ActiveIndicatorNames);

            var instance = main.Test_PresetInstances[rsi];
            var candles = chart.CaptureClosedHistory()
                .Select(c => new IndicatorCandle(c.TimestampNanoseconds, (double)c.Open, (double)c.High, (double)c.Low, (double)c.Close, (double)c.Volume))
                .ToArray();
            Assert.Equal(candles.Length, instance.Result.Timestamps.Count);
            var expected = IndicatorRuntime.Run(library.Compile(instance.Preset), IndicatorSessionCalendar.CmeEquityFutures, candles, null, Minute);
            AssertSeries(expected["RSI"].Values, instance.Result["RSI"].Values, 1e-9);

            // The panel shares the chart's horizontal viewport and only shows panel outputs (RSI, not SMA).
            var panel = main.Test_IndicatorPresetPanel;
            Assert.Same(chart.TimeViewport, panel.TimeViewport);
            Assert.Equal(["RSI"], panel.PaneNames);
            Assert.True(main.FindControl<TabItem>("IndicatorPresetTab")!.IsVisible);
            Assert.True(main.FindControl<DockableWorkspacePanel>("ChartIndicatorPanel")!.IsVisible);

            // A library change follows on the chart.
            library.Save(library.Find("RSI")! with { Parameters = [.. library.Find("RSI")!.Parameters.Select(p => p.Name == "Length" ? p with { Default = "7" } : p)] });
            main.RefreshIndicatorPresetInstances();
            Assert.Equal("7", main.Test_PresetInstances[rsi].Preset.Parameters.First(p => p.Name == "Length").Default);

            main.Test_RemoveIndicator(rsi);
            main.Test_RemoveIndicator(sma);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(main.Test_PresetInstances);
            Assert.DoesNotContain("RSI", chart.Test_ActiveIndicatorNames);
            Assert.False(main.FindControl<TabItem>("IndicatorPresetTab")!.IsVisible);
        }
        finally
        {
            main?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Editor_window_adds_the_saved_preset_to_the_main_chart()
    {
        var library = new IndicatorPresetLibrary();
        var market = Create(minutes: 60);
        var window = new IndicatorPresetWindow(library, null, () => new IndicatorPreviewSource("Test", market.Candles, Minute));
        var added = new List<string>();
        window.AddToChartRequested += preset => added.Add(preset.Name);
        window.Show();
        try
        {
            Assert.True(window.AddToChart());
            Assert.Equal(["RSI"], added);

            window.Editor.Load(window.Editor.Text + "\nextra = 1");
            Assert.False(window.AddToChart());
            Assert.NotNull(window.Error);
            Assert.Single(added);
        }
        finally
        {
            window.Close();
        }
    }
}
