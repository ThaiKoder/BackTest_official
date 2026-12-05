using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;

namespace TestUnit_DatasetTool.BackTestApp.Controls;

public sealed class CvdChartControlTests
{
    [Fact]
    public void Aggregator_Builds_A_Higher_Timeframe_Without_Recomputing_The_Cvd()
    {
        long start = new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero)
            .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;
        var instrument = new CvdInstrumentKey(1, 42, "NQZ6");
        CvdCandle[] seconds =
        [
            Candle(start, instrument, 0, 3, -1, 2, buy: 3, sell: 1),
            Candle(start + MarketDataFormat.NanosecondsPerSecond, instrument,
                2, 5, 1, 4, buy: 2, sell: 0),
            Candle(start + 2 * MarketDataFormat.NanosecondsPerSecond, instrument,
                4, 6, 2, 3, buy: 0, sell: 1)
        ];

        IReadOnlyList<CvdCandle> result = CvdCandleAggregator.Aggregate(
            seconds,
            timeframeSeconds: 300);

        CvdCandle candle = Assert.Single(result);
        Assert.Equal(0, candle.Open);
        Assert.Equal(6, candle.High);
        Assert.Equal(-1, candle.Low);
        Assert.Equal(3, candle.Close);
        Assert.Equal((ulong)5, candle.BuyVolume);
        Assert.Equal((ulong)2, candle.SellVolume);
        Assert.Equal(3, candle.Delta);
    }

    [Fact]
    public void DatasetLoader_Reads_Mbo_Binary_And_Produces_Cvd_Candles()
    {
        using var data = new TemporaryBinaryDataset();
        var progress = new List<int>();
        string path = data.PathFor("trades.mbo.bin");
        long start = new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero)
            .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;
        using (var writer = new MboBinaryWriter(path))
        {
            writer.Write(new MboEvent(
                start, start, 160, 1, 42, 'T', 'B', 0, 6, 0, 0, 0, 0, 1, "NQZ6"));
            writer.Write(new MboEvent(
                start + 1, start + 1, 160, 1, 42, 'F', 'A', 0, 6, 0, 1, 0, 0, 1, "NQZ6"));
            writer.Write(new MboEvent(
                start + 2, start + 2, 160, 1, 42, 'T', 'A', 0, 2, 0, 2, 0, 0, 2, "NQZ6"));
            writer.Complete();
        }

        IReadOnlyList<CvdCandle> candles = CvdDatasetLoader.Load(
            data.DirectoryPath,
            "mbo",
            timeframeSeconds: 60,
            primarySymbol: "NQ front contract",
            progress: progress.Add);

        CvdCandle candle = Assert.Single(candles);
        Assert.Equal(0, candle.Open);
        Assert.Equal(6, candle.High);
        Assert.Equal(4, candle.Close);
        Assert.Equal((ulong)2, candle.TradeCount);
        Assert.Equal(100, progress[^1]);
    }

    [Fact]
    public void DatasetLoader_Reads_Mbp10_Trades_And_Produces_Cvd()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("trades.mbp-10.bin");
        long start = new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero)
            .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;
        Mbp10Level[] levels = Enumerable.Repeat(
            new Mbp10Level(20_000, 20_001, 1, 1, 1, 1),
            10).ToArray();
        using (var writer = new Mbp10BinaryWriter(path))
        {
            writer.Write(new Mbp10Event(
                start, start, 10, 1, 42, 'T', 'B', 0, 20_000, 7,
                0, 0, 1, "NQZ6", levels));
            writer.Write(new Mbp10Event(
                start + 1, start + 1, 10, 1, 42, 'T', 'A', 0, 20_001, 2,
                0, 0, 2, "NQZ6", levels));
            writer.Complete();
        }

        IReadOnlyList<CvdCandle> candles = CvdDatasetLoader.Load(
            data.DirectoryPath,
            "mbp-10",
            timeframeSeconds: 1,
            primarySymbol: "NQZ6");

        CvdCandle candle = Assert.Single(candles);
        Assert.Equal(5, candle.Close);
        Assert.Equal((ulong)2, candle.TradeCount);
    }

    [AvaloniaFact]
    public void Chart_Uses_Shared_X_Viewport_And_Its_Own_Panel_Height_For_Y()
    {
        long start = new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero)
            .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;
        var instrument = new CvdInstrumentKey(1, 42, "NQZ6");
        CvdCandle[] candles = Enumerable.Range(0, 10)
            .Select(index => new CvdCandle(
                start + index * 60L * MarketDataFormat.NanosecondsPerSecond,
                instrument,
                CvdSourceSchema.Mbo,
                index * 2,
                index * 2 + 3,
                index * 2 - 1,
                index * 2 + 2,
                2,
                0,
                0,
                2,
                2,
                1,
                false))
            .ToArray();
        var viewport = new ChartTimeViewport();
        viewport.Set(start / (double)MarketDataFormat.NanosecondsPerSecond + 270, 1);
        var chart = new CvdChartControl { TimeViewport = viewport };
        chart.SetCandles(candles);
        var window = new Window { Width = 900, Height = 260, Content = chart };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Rect firstPlot = chart.Test_GetPlotRect();
            var firstRange = chart.Test_GetVisibleValueRange();

            window.Height = 520;
            Dispatcher.UIThread.RunJobs();
            Rect secondPlot = chart.Test_GetPlotRect();
            var secondRange = chart.Test_GetVisibleValueRange();
            double centerBeforeDrag = viewport.CenterTimeSec;
            Point localStart = secondPlot.Center;
            Point startPointer = chart.TranslatePoint(localStart, window)!.Value;
            Point movedPointer = new(startPointer.X + 30, startPointer.Y);
            window.MouseDown(startPointer, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(movedPointer, RawInputModifiers.LeftMouseButton);
            window.MouseUp(movedPointer, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(10, chart.Test_CandleCount);
            Assert.True(secondPlot.Height > firstPlot.Height);
            Assert.Equal(firstRange, secondRange);
            Assert.Equal(centerBeforeDrag - 30, viewport.CenterTimeSec, precision: 8);
            Assert.Equal(
                viewport.CenterTimeSec,
                chart.Test_TimeViewport.CenterTimeSec);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Changing_Display_Timeframe_Reuses_The_Loaded_Base_Candles()
    {
        long start = new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero)
            .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;
        var instrument = new CvdInstrumentKey(1, 42, "NQZ6");
        CvdCandle[] seconds = Enumerable.Range(0, 600)
            .Select(index => Candle(
                start + index * MarketDataFormat.NanosecondsPerSecond,
                instrument,
                index,
                index + 1,
                index,
                index + 1,
                buy: 1,
                sell: 0))
            .ToArray();
        using var chart = new CvdChartControl();
        chart.SetBaseCandles(seconds);

        chart.SetDisplayTimeframe(300);

        Assert.Equal(600, chart.Test_BaseCandleCount);
        Assert.Equal(2, chart.Test_CandleCount);
    }

    [AvaloniaFact]
    public void Configuring_Another_Timeframe_Does_Not_Restart_The_Source_Load()
    {
        using var data = new TemporaryBinaryDataset();
        using var chart = new CvdChartControl();
        chart.ConfigureDataset(
            data.DirectoryPath,
            "mbo",
            timeframeSeconds: 1,
            primarySymbol: "NQZ6");
        int firstGeneration = chart.Test_SourceLoadGeneration;

        chart.ConfigureDataset(
            data.DirectoryPath,
            "mbo",
            timeframeSeconds: 300,
            primarySymbol: "NQZ6");

        Assert.Equal(firstGeneration, chart.Test_SourceLoadGeneration);
    }

    private static CvdCandle Candle(
        long timestamp,
        CvdInstrumentKey instrument,
        long open,
        long high,
        long low,
        long close,
        ulong buy,
        ulong sell) => new(
            timestamp,
            instrument,
            CvdSourceSchema.Mbo,
            open,
            high,
            low,
            close,
            buy,
            sell,
            0,
            checked((long)buy - (long)sell),
            buy + sell,
            buy + sell,
            false);
}
