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
    public void DatasetLoader_Reads_Mbo_Binary_And_Produces_Cvd_Candles()
    {
        using var data = new TemporaryBinaryDataset();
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
            primarySymbol: "NQ front contract");

        CvdCandle candle = Assert.Single(candles);
        Assert.Equal(0, candle.Open);
        Assert.Equal(6, candle.High);
        Assert.Equal(4, candle.Close);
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
}
