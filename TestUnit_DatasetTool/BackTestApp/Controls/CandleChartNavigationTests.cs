using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class CandleChartNavigationTests
{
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
    [InlineData(60, "00:00")]
    [InlineData(3_600, "29/10 00:00")]
    [InlineData(86_400, "29/10/2026")]
    public void XAxis_Formats_Unix_Time_As_Readable_Utc_Labels(
        int stepSeconds,
        string expected)
    {
        Assert.Equal(expected, CandleChartControl.FormatXAxisLabel(
            1_793_232_000.999,
            stepSeconds));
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

    [Fact]
    public void Next_Traverses_All_Files_Without_Loss_Duplicate_Or_Field_Corruption()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 3, candlesPerFile: 2_500);
        using var chart = CreateChart(data);
        var visited = new List<CandleChartControl.CandleIndex.CandleItem>();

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
        Assert.Equal(
            expected.Skip(9_000).Take(jumped.Length).Select(candle => candle.Ts),
            jumped.Select(candle => candle.Ts));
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
            expected.Skip(9_000).Select(candle => candle.Ts),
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
            expected.Take(10_999).Select(candle => candle.Ts),
            previousTimestamps);
        Assert.Equal(previousTimestamps.Length, previousTimestamps.Distinct().Count());
    }

    [Fact]
    public void Ring_Buffer_Wraps_While_Preserving_Logical_Order_And_All_Fields()
    {
        using var data = new TemporaryBinaryDataset();
        var expected = data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 5_000);
        using var chart = CreateChart(data);

        Assert.Equal(0, chart.Test_GetRingHead());
        Assert.True(chart.Test_AdvanceCandlesNext());
        Assert.True(chart.Test_AdvanceCandlesNext());

        Assert.NotEqual(0, chart.Test_GetRingHead());
        AssertRingMatchesSource(chart, expected);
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

    private static CandleChartControl CreateChart(TemporaryBinaryDataset data)
    {
        var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        return chart;
    }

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
