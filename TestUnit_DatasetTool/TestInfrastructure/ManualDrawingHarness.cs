using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;

namespace DatasetToolTest.TestInfrastructure;

/// <summary>Fenêtre headless avec un graphique de trois bougies (haussière, baissière, Doji) et des helpers souris/clavier.</summary>
internal sealed class ManualDrawingHarness : IDisposable
{
    public const long Fixed = 1_000_000_000L;
    public static readonly long Start = new DateTimeOffset(
        2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;

    public static readonly TemporaryBinaryDataset.Candle[] Candles =
    [
        new(Start, 100 * Fixed, 110 * Fixed, 90 * Fixed, 105 * Fixed, 10, 1),
        new(Start + 120_000_000_000L, 105 * Fixed, 115 * Fixed, 95 * Fixed, 95 * Fixed, 11, 1),
        new(Start + 240_000_000_000L, 100 * Fixed, 100 * Fixed, 100 * Fixed, 100 * Fixed, 12, 1) // Doji
    ];

    public TemporaryBinaryDataset Data { get; } = new();
    public CandleChartControl Chart { get; } = new();
    public Window Window { get; }

    public ManualDrawingHarness(Control? extra = null)
    {
        Data.WriteCandles("glbx-mdp3-20240101-20240101.ohlcv-1m.bin", Candles);
        File.Move(Data.WriteIndex((20240101, 20240101)), Data.PathFor("_index.bin"));
        Chart.Test_SetDataDirectory(Data.DirectoryPath);
        Control content = Chart;
        if (extra is not null)
        {
            var panel = new DockPanel();
            DockPanel.SetDock(extra, Avalonia.Controls.Dock.Top);
            panel.Children.Add(extra);
            panel.Children.Add(Chart);
            content = panel;
        }
        Window = new Window { Width = 800, Height = 520, Content = content };
        Window.Show();
        Dispatcher.UIThread.RunJobs();
        SetView();
    }

    public void SetView(double centerSec = double.NaN, double secondsPerPixel = 0.6)
    {
        Chart.Test_SetViewState(
            double.IsNaN(centerSec) ? (Candles[1].Ts / 1e9) : centerSec,
            secondsPerPixel,
            105,
            0.08);
        Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();
    }

    public Point Win(Point chartPoint) => Chart.TranslatePoint(chartPoint, Window)!.Value;

    public Point PixelOf(int candle, double price, double dx = 0)
        => new(Chart.Test_GetCandleCenterX(candle) + dx, Chart.Test_PriceToY(price));

    public Point Near(int candle, double price)
    {
        Point p = PixelOf(candle, price);
        return new Point(p.X + 3, p.Y - 3);   // ~4 px d'écart : dans la distance d'accroche
    }

    public void Click(Point chartPoint, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Point p = Win(chartPoint);
        Window.MouseMove(p, modifiers);
        Window.MouseDown(p, MouseButton.Left, modifiers);
        Window.MouseUp(p, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    public void Move(Point chartPoint, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.MouseMove(Win(chartPoint), modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    public void CtrlDown()
    {
        Window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, null);
        Dispatcher.UIThread.RunJobs();
    }

    public void CtrlUp()
    {
        Window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        Dispatcher.UIThread.RunJobs();
    }

    public ManualObject Draw(ManualDrawingKind kind, Point first, Point second,
        RawInputModifiers m1 = RawInputModifiers.None, RawInputModifiers m2 = RawInputModifiers.None)
    {
        Chart.ToggleDrawingTool(kind);
        Click(first, m1);
        Click(second, m2);
        return Chart.Test_Manual.Objects[^1];
    }

    public ManualLine DrawLine(Point first, Point second,
        RawInputModifiers m1 = RawInputModifiers.None, RawInputModifiers m2 = RawInputModifiers.None) =>
        (ManualLine)Draw(ManualDrawingKind.Line, first, second, m1, m2);

    public ManualRectangle DrawRectangle(Point first, Point second,
        RawInputModifiers m1 = RawInputModifiers.None, RawInputModifiers m2 = RawInputModifiers.None) =>
        (ManualRectangle)Draw(ManualDrawingKind.Rectangle, first, second, m1, m2);

    public void Dispose()
    {
        Window.Close();
        Chart.Dispose();
        Data.Dispose();
    }
}
