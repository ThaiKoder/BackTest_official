using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using BacktestApp.IndicatorPresets;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using global::DatasetTool;
using MarketData.Core.Trades;
using static DatasetToolTest.BackTestApp.IndicatorPresets.IndicatorTestMarket;

namespace DatasetToolTest.BackTestApp.IndicatorPresets;

public sealed class IndicatorPresetWindowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "indicator-window-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private (IndicatorPresetWindow Window, IndicatorPresetLibrary Library, IndicatorPresetStore Store) Host(
        IndicatorTestMarket market, string? datasetDirectory = null)
    {
        var store = new IndicatorPresetStore(_root);
        var library = store.Load();
        var window = new IndicatorPresetWindow(library, store,
            () => new IndicatorPreviewSource("Test", market.Candles, Minute, datasetDirectory, datasetDirectory == null ? null : "mbp-10"));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, library, store);
    }

    [AvaloniaFact]
    public void Window_previews_the_preset_with_its_panel_and_keeps_the_last_valid_result_while_the_formula_is_invalid()
    {
        var market = Create(minutes: 200);
        var (window, library, _) = Host(market);
        try
        {
            Assert.Equal("RSI", window.Draft.Name);
            window.Recompute(synchronous: true);
            var result = window.Chart.Result!;
            Assert.Equal(market.Candles.Length, window.Chart.Candles.Count);
            Assert.Contains("RSI", window.Chart.PaneNames);
            AssertSeries(Run(library, library.Find("RSI")!, market)["RSI"].Values, result["RSI"].Values, 0);
            Assert.False(window.Chart.IsStale);

            window.Editor.Load(window.Editor.Text + "\nbroken = SUM(Close,");
            window.Recompute(synchronous: true);
            Assert.NotNull(window.Editor.Problem);
            Assert.Same(result, window.Chart.Result);
            Assert.True(window.Chart.IsStale);
            Assert.True(window.IsDirty);

            window.Editor.Load(library.Find("RSI")!.Script);
            window.Recompute(synchronous: true);
            Assert.Null(window.Editor.Problem);
            Assert.False(window.Chart.IsStale);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Catalogue_lists_primitives_presets_and_math_presets_and_inserts_at_the_caret()
    {
        var (window, _, _) = Host(Create(minutes: 60));
        try
        {
            var gallery = window.Gallery;
            Assert.Contains(gallery.Items, e => e.Name == "SUM" && e.Kind == IndicatorCatalogKind.Function);
            Assert.Contains(gallery.Items, e => e.Name == "Stochastic RSI" && e.Kind == IndicatorCatalogKind.Preset);
            Assert.Contains(gallery.Items, e => e.Kind == IndicatorCatalogKind.MathPreset);
            Assert.Contains(IndicatorCatalog.MathPresets, gallery.Categories);

            gallery.Category = IndicatorCatalog.Aggregation;
            Assert.All(gallery.VisibleItems, e => Assert.Equal(IndicatorCatalog.Aggregation, e.Category));
            gallery.Category = IndicatorCatalogGallery.AllCategories;
            gallery.Search = "vwap";
            Assert.Contains(gallery.VisibleItems, e => e.Name == "VWAP");

            // The edited preset (RSI) and its consumers cannot be inserted into it.
            Assert.NotNull(IndicatorCatalogGallery.Unavailable(gallery.Tile("RSI")));
            Assert.NotNull(IndicatorCatalogGallery.Unavailable(gallery.Tile("Stochastic RSI")));
            Assert.Null(IndicatorCatalogGallery.Unavailable(gallery.Tile("SMA")));
            Assert.False(gallery.Invoke(gallery.Items.First(e => e.Name == "Stochastic RSI")));

            window.Editor.Load("x = ");
            var sum = gallery.Items.First(e => e.Name == "SUM");
            Assert.True(gallery.Invoke(sum));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("x = SUM()", window.Editor.Text);
            Assert.Equal("x = SUM(".Length, window.Editor.TextBox.CaretIndex);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Built_in_presets_can_be_deleted_from_the_window_and_added_back_with_their_results()
    {
        var market = Create(minutes: 200);
        var (window, library, store) = Host(market);
        try
        {
            var expected = Run(library, library.Find("Stochastic RSI")!, market);
            int count = library.Items.Count();

            // RSI is used by Stochastic RSI: refused with an explanation.
            Assert.False(window.Delete(library.Find("RSI")!.Id));
            Assert.Contains("Stochastic RSI", window.Error);

            while (library.Items.Any())
            {
                var removable = library.Items.First(p => !library.Consumers(p.Id).Any());
                Assert.True(window.Delete(removable.Id));
            }
            Assert.True(window.IsDirty); // a new empty draft is open
            Assert.Empty(store.Load().Items);

            window.RestoreMissingDefaults();
            Assert.Null(window.Error);
            Assert.Equal(count, library.Items.Count());
            Assert.Equal(count, store.Load().Items.Count());
            AssertSeries(expected["K"].Values, Run(library, library.Find("Stochastic RSI")!, market)["K"].Values, 0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void A_custom_indicator_is_created_with_a_parameter_and_a_panel_then_saved_and_reloaded()
    {
        var market = Create(minutes: 120);
        var (window, library, store) = Host(market);
        try
        {
            window.Open(IndicatorPresetDefinition.CreateEmpty("Momentum test") with
            {
                Parameters = [new IndicatorParameter("Length", IndicatorParameterType.Integer, "5", "", 1, 100, 1)],
                Script = "momentum = Close - PREV(Close, Length)",
                Outputs = [new IndicatorOutput("Momentum", "momentum", IndicatorPlotKind.Histogram, Pane: "Momentum", ColorCondition: "momentum < 0", AlternateColor: "#E05555")]
            }, isNew: true);
            window.Recompute(synchronous: true);
            Assert.Null(window.Editor.Problem);
            Assert.Contains("Momentum", window.Chart.PaneNames);
            var values = window.Chart.Result!["Momentum"].Values;
            Assert.True(double.IsNaN(values[4]));
            Assert.Equal(market.Candles[5].Close - market.Candles[0].Close, values[5], 9);

            Assert.True(window.Save());
            Assert.False(window.IsDirty);
            var saved = Assert.Single(store.Load().Items, p => p.Name == "Momentum test");
            Assert.Equal("5", saved.Parameters[0].Default);
            Assert.Equal("Momentum", saved.Outputs[0].Pane);

            // A reserved or duplicate name is refused without changing the library.
            window.Open(IndicatorPresetDefinition.CreateEmpty("SUM"), isNew: true);
            Assert.False(window.Save());
            Assert.NotNull(window.Error);
            Assert.Null(library.Find("SUM"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Trades_are_read_from_the_mbp10_store_of_the_dataset_and_feed_the_cvd()
    {
        var market = Create(minutes: 120); // 21:30 → 23:30 UTC, one source day
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("glbx-mdp3-20261102.mbp-10.bin");
        var levels = Enumerable.Repeat(new Mbp10Level(20_000, 20_001, 1, 1, 1, 1), 10).ToArray();
        using (var writer = new Mbp10BinaryWriter(path))
        {
            for (int i = 0; i < market.Trades.Count; i++)
            {
                var trade = market.Trades[i];
                char side = trade.Side switch { TradeSide.Buy => 'B', TradeSide.Sell => 'A', _ => 'N' };
                writer.Write(new Mbp10Event(trade.TimestampNs, trade.TimestampNs, 10, 1, 42, 'T', side, 0, trade.Price, trade.Size,
                    0, 0, (uint)i + 1, "NQZ6", levels));
            }
            writer.Complete();
        }
        var (window, library, _) = Host(market, data.DirectoryPath);
        try
        {
            window.Open("CVD");
            window.Recompute(synchronous: true);
            Assert.Contains("indisponibles", window.Warnings);

            Assert.Equal([path], window.TradeFilesToLoad());
            var loading = window.LoadTradesAsync();
            while (!loading.IsCompleted) Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs();
            Assert.True(TradeTapeCache.IsCached(path));

            window.Recompute(synchronous: true);
            var expected = Run(library, library.Find("CVD")!, market);
            AssertSeries(expected["CVD"].Values, window.Chart.Result!["CVD"].Values, 0);
            Assert.DoesNotContain("indisponibles", window.Warnings);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Preview_chart_draws_every_plot_kind_in_overlay_and_panels_with_one_shared_axis()
    {
        var market = Create(minutes: 150);
        var library = new IndicatorPresetLibrary();
        var preset = Script("mid = (High + Low) / 2\nspread = High - Low\nflag = Close > Open",
            new IndicatorOutput("Line", "mid", LineStyle: IndicatorLineStyle.Dashed),
            new IndicatorOutput("Dots", "mid", IndicatorPlotKind.Scatter),
            new IndicatorOutput("Band", "mid + 1", IndicatorPlotKind.FillBetween, FillTo: "mid - 1", Opacity: 0.4),
            new IndicatorOutput("Bars", "spread", IndicatorPlotKind.Histogram, Pane: "Spread", ColorCondition: "flag", AlternateColor: "#00FF00"),
            new IndicatorOutput("Area", "spread", IndicatorPlotKind.Area, Pane: "Spread"),
            new IndicatorOutput("Level", "1", IndicatorPlotKind.HorizontalLine, Pane: "Spread", LineStyle: IndicatorLineStyle.Dotted),
            new IndicatorOutput("Ohlc", "AGG_OHLC(Price)", IndicatorPlotKind.Candlestick, Pane: "Trades", ScaleMinimum: 19_000, ScaleMaximum: 21_000),
            new IndicatorOutput("Hidden", "mid", Visible: false, Pane: "Hidden"));
        var result = Run(library, preset, market);

        var chart = new global::BacktestApp.Controls.IndicatorPreviewChart { Width = 900, Height = 600 };
        var window = new Window { Width = 900, Height = 600, Content = chart };
        window.Show();
        try
        {
            chart.SetCandles(market.Candles);
            chart.SetResult(result);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Spread", "Trades"], chart.PaneNames);
            Assert.True(chart.FirstVisibleBar >= 0);
            Assert.NotNull(result["Ohlc"].Open);
            Assert.Contains(result["Bars"].Alternate!, flag => flag);

            var drawing = new Avalonia.Media.DrawingGroup();
            using (var context = drawing.Open()) chart.Render(context);
            Assert.NotEmpty(drawing.Children);

            chart.IsStale = true;
            using (var context = drawing.Open()) chart.Render(context);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Toolbar_button_opens_a_single_indicator_preset_window_fed_by_the_main_chart()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        global::BacktestApp.Controls.CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? main = null;
        try
        {
            main = new MainWindow(data.DirectoryPath);
            main.Show();
            Dispatcher.UIThread.RunJobs();
            var button = main.FindControl<Button>("IndicatorPresetButton")!;
            Assert.Equal("Open Indicator Preset", Avalonia.Automation.AutomationProperties.GetName(button));
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var window = Assert.IsType<IndicatorPresetWindow>(Assert.Single(main.OwnedWindows));
            Assert.NotEmpty(window.Chart.Candles);
        }
        finally
        {
            main?.Close();
            global::BacktestApp.Controls.CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
