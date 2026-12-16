using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using static DatasetToolTest.DatasetTool.TradesDatasetImporterTests;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>
/// End-to-end path of a dataset imported from Databento <c>trades</c>: the chart reads the
/// 1-second candles across the day files, timeframes and the CVD are derived from it, and the
/// import window and dataset selector expose it like the other sources.
/// </summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class TradesDatasetChartTests
{
    private const long Second = MarketDataFormat.NanosecondsPerSecond;

    [AvaloniaFact]
    public void Chart_Reads_Every_Candle_Across_Day_Files_Forward_And_Backward()
    {
        using var data = new TemporaryBinaryDataset();
        // Four days of ~2 000 one-second candles: more than the 7 168-candle window, so the chart
        // must unload and load day files while it moves.
        var trades = WriteDays(data.PathFor("source"), new DateOnly(2026, 11, 2), days: 4, tradesPerDay: 2_900);
        JsonDatasetImportResult imported = TradesDatasetImporter.ImportDirectory(
            data.PathFor("source"), data.PathFor("datasets"), "chart");
        var expected = ExpectedCandles(trades, "NQZ6");
        Assert.Equal(expected, imported.BinaryFilePaths.SelectMany(ReadCandles));
        Assert.True(expected.Length > 7_168);

        using var chart = new CandleChartControl();
        Assert.True(chart.SwitchTimeframe(imported.DatasetDirectory, "1s", preserveReplayState: false));

        var visited = new List<CandleChartControl.CandleIndex.CandleItem>(chart.Test_GetRingCandles());
        AssertRingMatches(chart, expected);
        int moves = 0;
        while (chart.Test_AdvanceCandlesNext())
        {
            Assert.True(++moves < 50, "Next must not loop.");
            visited.AddRange(chart.Test_GetLastAddedCandles());
            AssertRingMatches(chart, expected);
        }

        Assert.Equal(3, chart.Test_GetUiLoadedFileIdx());
        Assert.Equal(expected.Select(c => c.Ts), visited.Select(c => c.Ts));

        moves = 0;
        while (chart.Test_AdvanceCandlesPrevious())
        {
            Assert.True(++moves < 50, "Previous must not loop.");
            AssertRingMatches(chart, expected);
        }
        Assert.Equal(0, chart.Test_GetUiLoadedFileIdx());
        Assert.Equal(expected[0].Ts, chart.Test_GetRingCandles()[0].Ts);
    }

    [AvaloniaFact]
    public void Jumping_To_A_Day_Boundary_Reads_The_Last_And_First_Candles_Of_Both_Files()
    {
        using var data = new TemporaryBinaryDataset();
        var trades = WriteDays(data.PathFor("source"), new DateOnly(2026, 11, 2), days: 3, tradesPerDay: 50);
        JsonDatasetImportResult imported = TradesDatasetImporter.ImportDirectory(
            data.PathFor("source"), data.PathFor("datasets"), "boundary");
        var expected = ExpectedCandles(trades, "NQZ6");
        long boundary = Timestamp(new DateOnly(2026, 11, 3));
        var lastOfFirstDay = expected.Last(c => c.Ts < boundary);
        var firstOfSecondDay = expected.First(c => c.Ts >= boundary);

        using var chart = new CandleChartControl();
        Assert.True(chart.SwitchTimeframe(imported.DatasetDirectory, "1s", preserveReplayState: false));
        Assert.True(chart.JumpToTimestamp(firstOfSecondDay.Ts));

        // Day files are loaded on demand: the jump opens the second day file from its first candle.
        AssertRingMatches(chart, expected);
        Assert.Equal(1, chart.Test_GetUiLoadedFileIdx());
        var secondDay = chart.Test_GetRingCandles();
        Assert.Equal(firstOfSecondDay.Ts, secondDay[0].Ts);
        Assert.Equal(
            expected.Where(c => c.Ts >= boundary && c.Ts < boundary + 86_400 * Second).Select(c => c.Ts),
            secondDay.Select(c => c.Ts));

        // Previous switches to the first day file and ends exactly on the candle before the boundary.
        Assert.True(chart.Test_AdvanceCandlesPrevious());
        AssertRingMatches(chart, expected);
        Assert.Equal(0, chart.Test_GetUiLoadedFileIdx());
        var firstDay = chart.Test_GetRingCandles();
        Assert.Equal(lastOfFirstDay.Ts, firstDay[^1].Ts);
        Assert.Equal(expected.Where(c => c.Ts < boundary).Select(c => c.Ts), firstDay.Select(c => c.Ts));
        Assert.Equal(
            Array.IndexOf(expected, lastOfFirstDay) + 1,
            Array.IndexOf(expected, firstOfSecondDay));

        // From there, Next crosses both boundaries without losing or repeating a candle.
        var forward = ReadEverythingForward(chart);
        Assert.Equal(expected.Select(c => c.Ts), forward.Select(c => c.Ts));
        Assert.Equal(2, chart.Test_GetUiLoadedFileIdx());
    }

    [AvaloniaFact]
    public void Timeframe_Conversion_From_Trades_Candles_Matches_The_Trades_And_Is_Read_By_The_Chart()
    {
        using var data = new TemporaryBinaryDataset();
        var trades = WriteDays(data.PathFor("source"), new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 400);
        JsonDatasetImportResult imported = TradesDatasetImporter.ImportDirectory(
            data.PathFor("source"), data.PathFor("datasets"), "timeframes");

        var results = BinaryTimeframeConverter.ConvertFromSource(
            imported.DatasetDirectory, data.PathFor("tf"), CandleIntervalSpec.Create(1), [1, 5]);

        foreach (TimeframeConversionResult result in results)
        {
            long bucket = result.Timeframe.Minutes * 60L * Second;
            var expected = trades.Where(t => t.Symbol == "NQZ6")
                .GroupBy(t => t.TsNs / bucket * bucket)
                .OrderBy(g => g.Key)
                .Select(g => (g.Key, g.First().Price, g.Max(t => t.Price), g.Min(t => t.Price), g.Last().Price,
                    (uint)g.Sum(t => t.Size)))
                .ToArray();
            var converted = Directory.EnumerateFiles(result.OutputDirectory, $"*.ohlcv-{result.Timeframe.Slug}.bin")
                .Order(StringComparer.OrdinalIgnoreCase)
                .SelectMany(ReadCandles)
                .Select(c => (c.Ts, c.O, c.H, c.L, c.C, c.V))
                .ToArray();
            Assert.Equal(expected, converted);
            Assert.Equal(expected.Length, result.CandleCount);

            using var chart = new CandleChartControl();
            Assert.True(chart.SwitchTimeframe(result.OutputDirectory, result.Timeframe.Slug, preserveReplayState: false));
            Assert.Equal(
                expected.Select(c => (c.Key, c.Item2, c.Item3, c.Item4, c.Item5, c.Item6)),
                ReadEverythingForward(chart).Select(c => (c.Ts, c.O, c.H, c.L, c.C, (uint)c.V)));
        }
    }

    [Fact]
    public void Cvd_Of_A_Trades_Dataset_Classifies_Volume_By_Aggressor_Side()
    {
        using var data = new TemporaryBinaryDataset();
        var trades = WriteDays(data.PathFor("source"), new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 300);
        JsonDatasetImportResult imported = TradesDatasetImporter.ImportDirectory(
            data.PathFor("source"), data.PathFor("datasets"), "cvd");
        var progress = new List<int>();

        IReadOnlyList<CvdCandle> cvd = CvdDatasetLoader.Load(
            imported.DatasetDirectory, "trades", 60, imported.Manifest.PrimarySymbol, progress: progress.Add);

        var expected = trades.Where(t => t.Symbol == "NQZ6")
            .GroupBy(t => t.TsNs / (60 * Second) * (60 * Second))
            .OrderBy(g => g.Key)
            .Select(g => (g.Key,
                (ulong)g.Where(t => t.Side == 'B').Sum(t => t.Size),
                (ulong)g.Where(t => t.Side == 'A').Sum(t => t.Size),
                (ulong)g.Where(t => t.Side == 'N').Sum(t => t.Size)))
            .ToArray();
        // Minutes without trades (the night between the two days) are emitted empty and keep the cumulative value.
        Assert.Equal(expected, cvd.Where(c => c.Volume > 0)
            .Select(c => (c.TimestampNs, c.BuyVolume, c.SellVolume, c.UnknownVolume)));
        Assert.All(cvd.Where(c => c.Volume == 0), c => Assert.Equal(0, c.Delta));
        Assert.All(cvd, c => Assert.Equal(CvdSourceSchema.Trades, c.SourceSchema));
        long cumulative = 0;
        foreach (CvdCandle candle in cvd)
        {
            candle.Validate();
            cumulative += candle.Delta;
            Assert.Equal(cumulative, candle.Close);
        }
        Assert.Equal(100, progress[^1]);
    }

    [Fact]
    public void Identical_Fills_Of_One_Packet_Count_The_Same_In_Candles_Trade_Tape_And_Cvd()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("fills");
        Directory.CreateDirectory(source);
        long day = Timestamp(new DateOnly(2026, 11, 2));
        // An aggressor filling three resting orders of one lot: Databento writes three identical records.
        var fill = new SourceTrade(day + 10 * Second, 'A', "NQZ6", 28_285_750_000_000, 1, 127_989_075);
        var other = new SourceTrade(day + 10 * Second + 1, 'B', "NQZ6", 28_286_000_000_000, 2, 127_989_076);
        File.WriteAllLines(Path.Combine(source, "glbx-mdp3-20261102.trades.json"),
            [Line(fill), Line(fill), Line(fill), Line(other)]);

        JsonDatasetImportResult imported = TradesDatasetImporter.ImportDirectory(
            source, data.PathFor("datasets"), "fills");

        Assert.Equal(4, imported.Manifest.TradesEventCount);
        Assert.Equal(5u, Assert.Single(ReadCandles(imported.BinaryFilePaths[0])).V);
        TradeTape tape = TradeTapeCache.Load(imported.TradesBinaryFilePaths[0], "trades");
        Assert.Equal(4, tape.Count);
        Assert.Equal(5ul, tape.Sizes.Aggregate(0ul, (sum, size) => sum + size));
        CvdCandle cvd = Assert.Single(CvdDatasetLoader.Load(imported.DatasetDirectory, "trades", 60, "NQZ6"));
        Assert.Equal((5ul, 2ul, 3ul, -1L), (cvd.Volume, cvd.BuyVolume, cvd.SellVolume, cvd.Delta));
    }

    [AvaloniaFact]
    public async Task Import_Button_Detects_Trades_And_The_Dataset_Selector_Opens_It_On_The_Chart()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        string source = data.PathFor("trades-folder");
        var trades = WriteDays(source, new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 30);
        File.WriteAllText(Path.Combine(source, "condition.json"),
            "[{\"date\":\"2026-11-02\",\"condition\":\"degraded\"}]");
        string datasetsRoot = data.PathFor("datasets");
        var importWindow = new JsonImportWindow(datasetsRoot, source);

        try
        {
            importWindow.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(importWindow.FindControl<NumericUpDown>("IntervalValueInput")!.IsEnabled);
            string detected = importWindow.FindControl<TextBlock>("StatusText")!.Text!;
            Assert.Contains("Trades detected: 2 complete file(s)", detected);
            Assert.Contains("2026-11-02", detected);
            Button import = importWindow.FindControl<Button>("ImportButton")!;
            Assert.True(import.IsEnabled);
            import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, import));
            for (int attempt = 0; attempt < 200 && LocalDatasetCatalog.List(datasetsRoot).Count == 0; attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }
            for (int attempt = 0; attempt < 200 &&
                 !importWindow.FindControl<TextBlock>("StatusText")!.Text!.StartsWith("Imported"); attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.StartsWith($"Imported {trades.Count:N0} trades", importWindow.FindControl<TextBlock>("StatusText")!.Text);
        }
        finally
        {
            importWindow.Close();
        }

        LocalDatasetInfo dataset = Assert.Single(LocalDatasetCatalog.List(datasetsRoot));
        Assert.Equal("trades", dataset.Manifest.SourceSchema);
        Assert.Equal(2, dataset.TradesBinaryFilePaths.Count);

        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, datasetsRoot);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button settings = window.FindControl<Button>("SettingsButton")!;
            settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, settings));
            Dispatcher.UIThread.RunJobs();
            ComboBox selector = Assert.Single(
                window.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "DatasetSelector");

            selector.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            var expected = ExpectedCandles(trades, "NQZ6");
            Assert.Equal(
                expected.Select(c => (c.Ts, c.O, c.H, c.L, c.C, c.V)),
                ReadEverythingForward(window.AttachedChart!).Select(c => (c.Ts, c.O, c.H, c.L, c.C, (uint)c.V)));
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    /// <summary>The candles of the ring, then those added by Next until the last day file is reached.</summary>
    private static List<CandleChartControl.CandleIndex.CandleItem> ReadEverythingForward(CandleChartControl chart)
    {
        var visited = new List<CandleChartControl.CandleIndex.CandleItem>(chart.Test_GetRingCandles());
        int moves = 0;
        while (chart.Test_AdvanceCandlesNext())
        {
            Assert.True(++moves < 50, "Next must not loop.");
            visited.AddRange(chart.Test_GetLastAddedCandles());
        }
        return visited;
    }

    private static void AssertRingMatches(
        CandleChartControl chart,
        IReadOnlyList<(long Ts, long O, long H, long L, long C, uint V, byte Sym)> source)
    {
        var byTimestamp = source.ToDictionary(c => c.Ts);
        var ring = chart.Test_GetRingCandles();
        Assert.NotEmpty(ring);
        Assert.True(ring.Count <= chart.Test_WindowCount);
        for (int i = 0; i < ring.Count; i++)
        {
            if (i > 0) Assert.True(ring[i].Ts > ring[i - 1].Ts, "The ring must be strictly ordered.");
            var expected = byTimestamp[ring[i].Ts];
            Assert.Equal(expected.O, ring[i].O);
            Assert.Equal(expected.H, ring[i].H);
            Assert.Equal(expected.L, ring[i].L);
            Assert.Equal(expected.C, ring[i].C);
            Assert.Equal(expected.V, (uint)ring[i].V);
            Assert.Equal(expected.Sym, ring[i].Sym);
        }
    }
}
