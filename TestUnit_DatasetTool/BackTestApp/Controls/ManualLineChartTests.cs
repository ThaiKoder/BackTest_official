using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class ManualLineChartTests
{
    private const long Fixed = 1_000_000_000L;
    private static readonly long Start = new DateTimeOffset(
        2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;

    private static readonly TemporaryBinaryDataset.Candle[] Candles =
    [
        new(Start, 100 * Fixed, 110 * Fixed, 90 * Fixed, 105 * Fixed, 10, 1),
        new(Start + 120_000_000_000L, 105 * Fixed, 115 * Fixed, 95 * Fixed, 95 * Fixed, 11, 1),
        new(Start + 240_000_000_000L, 100 * Fixed, 100 * Fixed, 100 * Fixed, 100 * Fixed, 12, 1) // Doji
    ];

    private sealed class Harness : IDisposable
    {
        public TemporaryBinaryDataset Data { get; } = new();
        public CandleChartControl Chart { get; } = new();
        public Window Window { get; }

        public Harness(Control? extra = null)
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

        public ManualLine DrawLine(Point first, Point second, RawInputModifiers m1 = RawInputModifiers.None,
            RawInputModifiers m2 = RawInputModifiers.None)
        {
            Chart.ToggleLineTool();
            Click(first, m1);
            Click(second, m2);
            return Chart.Test_Manual.Lines[^1];
        }

        public void Dispose()
        {
            Window.Close();
            Chart.Dispose();
            Data.Dispose();
        }
    }

    private static Point EmptyPlotPoint(Harness h)
    {
        Rect plot = h.Chart.Test_GetPlotRect();
        return new Point(plot.Left + 20, plot.Top + 20);
    }

    private static double Dist(Point a, Point b) => ManualDrawingController.Distance(a, b);

    [AvaloniaFact]
    public void Line_Is_Created_With_Two_Clicks_Using_Free_Business_Coordinates()
    {
        using var h = new Harness();
        Point p1 = h.PixelOf(0, 102.3, 37);
        Point p2 = h.PixelOf(1, 98.4, -45);

        h.Chart.ToggleLineTool();
        Assert.True(h.Chart.IsLineToolActive);
        Assert.Empty(h.Chart.Test_Manual.Lines);   // l'activation ne crée rien

        h.Click(p1);
        Assert.Empty(h.Chart.Test_Manual.Lines);   // pas de ligne avant le second point
        Assert.NotNull(h.Chart.Test_Manual.PendingFirst);
        h.Move(p2);
        Assert.NotNull(h.Chart.Test_Manual.Preview);
        h.Click(p2);

        ManualLine line = Assert.Single(h.Chart.Test_Manual.Lines);
        Assert.False(h.Chart.IsLineToolActive);
        Assert.Same(line, h.Chart.Test_Manual.Selected);
        Assert.True(Dist(p1, h.Chart.Test_ManualToPixel(line.First)) < 0.05);
        Assert.True(Dist(p2, h.Chart.Test_ManualToPixel(line.Second)) < 0.05);
        Assert.Equal(ChartObjectOrigin.Manual, line.Origin);
    }

    [AvaloniaFact]
    public void Without_Ctrl_A_Point_Next_To_The_High_Is_Not_Snapped()
    {
        using var h = new Harness();
        Point nearHigh = h.PixelOf(0, 110, 2);
        nearHigh = new Point(nearHigh.X, nearHigh.Y - 2);

        ManualLine line = h.DrawLine(nearHigh, h.PixelOf(1, 100, 40));

        Assert.NotEqual(110 * Fixed, line.First.PriceFixed);
        Assert.NotEqual(Candles[0].Ts, line.First.TimestampNs);
    }

    [AvaloniaTheory]
    [InlineData(0, 110.0, "high")]
    [InlineData(0, 90.0, "low")]
    [InlineData(1, 95.0, "bodylow")]   // baissière : BodyLow = Close
    [InlineData(1, 105.0, "bodyhigh")] // baissière : BodyHigh = Open
    [InlineData(0, 100.0, "bodylow")]  // haussière : BodyLow = Open
    [InlineData(0, 105.0, "bodyhigh")] // haussière : BodyHigh = Close
    [InlineData(2, 100.0, "doji")]
    public void With_Ctrl_The_Point_Takes_The_Exact_Candle_Level(int candle, double price, string _)
    {
        using var h = new Harness();
        // Écart de ~4 px, plus proche que la distance d'accroche.
        Point near = h.Near(candle, price);

        ManualLine line = h.DrawLine(near, h.PixelOf(1, 112, 80), RawInputModifiers.Control);

        Assert.Equal(Candles[candle].Ts, line.First.TimestampNs);
        Assert.Equal((long)(price * Fixed), line.First.PriceFixed);
    }

    [AvaloniaFact]
    public void With_Ctrl_Far_From_Any_Anchor_Positioning_Stays_Free()
    {
        using var h = new Harness();
        Point far = h.PixelOf(0, 101.7, 120);

        ManualLine line = h.DrawLine(far, h.PixelOf(1, 112, 80), RawInputModifiers.Control);

        Assert.True(Dist(far, h.Chart.Test_ManualToPixel(line.First)) < 0.05);
    }

    [AvaloniaFact]
    public void Ctrl_Toggles_The_Snap_Immediately_Without_Mouse_Movement()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        h.Click(h.PixelOf(1, 112, 80));
        Point near = h.Near(0, 110);
        h.Move(near);

        ChartPoint free = h.Chart.Test_Manual.Preview!.Value;
        Assert.NotEqual(110 * Fixed, free.PriceFixed);
        Assert.Null(h.Chart.Test_ManualSnap);

        h.CtrlDown();
        Assert.Equal(new ChartPoint(Candles[0].Ts, 110 * Fixed), h.Chart.Test_Manual.Preview);
        Assert.NotNull(h.Chart.Test_ManualSnap);

        h.CtrlUp();
        Assert.Equal(free, h.Chart.Test_Manual.Preview);   // retour à la position libre
        Assert.Null(h.Chart.Test_ManualSnap);
        Assert.Equal(h.Chart.Test_Manual.PendingFirst!.Value.PriceFixed,
            ChartPointFirst(h).PriceFixed);
    }

    private static ChartPoint ChartPointFirst(Harness h) => h.Chart.Test_Manual.PendingFirst!.Value;

    [AvaloniaFact]
    public void Validated_Snap_Point_Keeps_Its_Coordinates_After_Ctrl_Release_And_Zoom()
    {
        using var h = new Harness();
        Point near = h.Near(0, 110);
        ManualLine line = h.DrawLine(near, h.PixelOf(1, 112, 80), RawInputModifiers.Control);
        ChartPoint snapped = line.First;

        h.CtrlUp();
        h.SetView(Candles[1].Ts / 1e9 + 30, 0.2);

        Assert.Equal(new ChartPoint(Candles[0].Ts, 110 * Fixed), snapped);
        Assert.Equal(snapped, line.First);
    }

    [AvaloniaFact]
    public void Right_Click_Cancels_The_Drawing_Without_Opening_A_Context_Menu()
    {
        using var h = new Harness();
        var menu = new ContextMenu { Items = { new MenuItem { Header = "x" } } };
        h.Chart.ContextMenu = menu;
        ManualLine existing = h.DrawLine(h.PixelOf(0, 100, 10), h.PixelOf(1, 110, 10));

        h.Chart.ToggleLineTool();
        h.Click(h.PixelOf(0, 108, 30));
        Point p = h.Win(h.PixelOf(1, 92, 30));
        h.Window.MouseMove(p, RawInputModifiers.Control);
        h.Window.MouseDown(p, MouseButton.Right, RawInputModifiers.Control);
        h.Window.MouseUp(p, MouseButton.Right, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.False(h.Chart.IsLineToolActive);
        Assert.Null(h.Chart.Test_Manual.PendingFirst);
        Assert.Null(h.Chart.Test_Manual.Preview);
        Assert.Null(h.Chart.Test_ManualSnap);
        Assert.False(menu.IsOpen);
        Assert.Same(existing, Assert.Single(h.Chart.Test_Manual.Lines));
    }

    [AvaloniaFact]
    public void Right_Click_Before_The_First_Point_Deactivates_The_Tool()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        Point p = h.Win(h.PixelOf(0, 100, 10));
        h.Window.MouseDown(p, MouseButton.Right, RawInputModifiers.None);
        h.Window.MouseUp(p, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(h.Chart.IsLineToolActive);
        Assert.Empty(h.Chart.Test_Manual.Lines);
    }

    [AvaloniaFact]
    public void Escape_Cancels_The_Drawing()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        h.Click(h.PixelOf(0, 108, 30));

        h.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(h.Chart.IsLineToolActive);
        Assert.Null(h.Chart.Test_Manual.PendingFirst);
    }

    [AvaloniaFact]
    public void Clicking_A_Button_Or_The_Axis_Does_Not_Create_A_Point()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        Rect plot = h.Chart.Test_GetPlotRect();

        h.Click(new Point(plot.Left - 20, plot.Center.Y));   // axe des prix
        h.Click(new Point(plot.Center.X, plot.Bottom + 10)); // axe du temps

        Assert.Null(h.Chart.Test_Manual.PendingFirst);
        Assert.True(h.Chart.IsLineToolActive);
    }

    [AvaloniaFact]
    public void Selection_Works_Along_The_Segment_And_Empty_Click_Deselects()
    {
        using var h = new Harness();
        Point a = h.PixelOf(0, 100, -20), b = h.PixelOf(2, 110, 20);
        ManualLine line = h.DrawLine(a, b);
        h.Click(EmptyPlotPoint(h));
        Assert.Null(h.Chart.Test_Manual.Selected);

        foreach (double t in new[] { 0.2, 0.5, 0.8 })
        {
            h.Click(new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t + 2));
            Assert.Same(line, h.Chart.Test_Manual.Selected);
            h.Click(EmptyPlotPoint(h));
            Assert.Null(h.Chart.Test_Manual.Selected);
        }
    }

    [AvaloniaFact]
    public void Dragging_Each_End_Moves_Only_That_End_And_Keeps_The_Line_Identity()
    {
        using var h = new Harness();
        Point a = h.PixelOf(0, 100, -20), b = h.PixelOf(2, 110, 20);
        ManualLine line = h.DrawLine(a, b);
        Guid id = line.Id;
        ChartPoint first = line.First, second = line.Second;

        Point target = new(a.X + 40, a.Y - 30);
        Point from = h.Win(a);
        h.Window.MouseMove(from, RawInputModifiers.None);
        h.Window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        Assert.Equal(ManualDrawingState.DraggingFirstPoint, h.Chart.Test_Manual.State);
        h.Window.MouseMove(h.Win(target), RawInputModifiers.None);
        h.Window.MouseUp(h.Win(target), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.NotEqual(first, line.First);
        Assert.Equal(second, line.Second);
        Assert.True(Dist(target, h.Chart.Test_ManualToPixel(line.First)) < 0.05);
        Assert.Equal(id, line.Id);
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);

        Point fromB = h.Win(b);
        Point targetB = new(b.X - 30, b.Y + 25);
        ChartPoint firstAfter = line.First;
        h.Window.MouseMove(fromB, RawInputModifiers.None);
        h.Window.MouseDown(fromB, MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(h.Win(targetB), RawInputModifiers.None);
        h.Window.MouseUp(h.Win(targetB), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(firstAfter, line.First);
        Assert.True(Dist(targetB, h.Chart.Test_ManualToPixel(line.Second)) < 0.05);
    }

    [AvaloniaFact]
    public void Ctrl_Can_Be_Pressed_And_Released_During_A_Drag_And_Escape_Restores()
    {
        using var h = new Harness();
        Point a = h.PixelOf(1, 112, -60), b = h.PixelOf(2, 90, 20);
        ManualLine line = h.DrawLine(a, b);
        ChartPoint original = line.Second;
        Point from = h.Win(b);
        h.Window.MouseMove(from, RawInputModifiers.None);
        h.Window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        Point near = h.Near(0, 110);
        h.Window.MouseMove(h.Win(near), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        ChartPoint free = line.Second;
        Assert.NotEqual(110 * Fixed, free.PriceFixed);

        h.CtrlDown();
        Assert.Equal(new ChartPoint(Candles[0].Ts, 110 * Fixed), line.Second);
        h.CtrlUp();
        Assert.Equal(free, line.Second);
        h.CtrlDown();

        h.Window.KeyPress(Key.Escape, RawInputModifiers.Control, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);
        Assert.Equal(original, line.Second);
    }

    [AvaloniaFact]
    public void Window_Deactivation_Clears_Ctrl_And_Snap_State()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        h.Move(h.Near(0, 110));
        h.CtrlDown();
        Assert.NotNull(h.Chart.Test_ManualSnap);

        h.Chart.Test_SimulateHostDeactivated();

        Assert.False(h.Chart.Test_Modifiers.IsControlDown);
        Assert.Null(h.Chart.Test_ManualSnap);
    }

    [AvaloniaFact]
    public void Delete_Key_Removes_Only_The_Selected_Manual_Line()
    {
        using var h = new Harness();
        ManualLine keep = h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));
        ManualLine target = h.DrawLine(h.PixelOf(0, 112, 0), h.PixelOf(2, 112, 0));
        Assert.Same(target, h.Chart.Test_Manual.Selected);

        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(keep, Assert.Single(h.Chart.Test_Manual.Lines));
        Assert.Null(h.Chart.Test_Manual.Selected);

        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(h.Chart.Test_Manual.Lines);   // rien de sélectionné
    }

    [AvaloniaFact]
    public void Delete_Key_Is_Ignored_While_A_Text_Box_Has_Focus()
    {
        var box = new TextBox();
        using var h = new Harness(box);
        h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));
        box.Focus();
        Dispatcher.UIThread.RunJobs();

        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(h.Chart.Test_Manual.Lines);
    }

    [AvaloniaFact]
    public void Lines_Keep_Business_Coordinates_Through_Zoom_Pan_And_Replay()
    {
        using var h = new Harness();
        ManualLine line = h.DrawLine(h.PixelOf(0, 101, 5), h.PixelOf(1, 104, 5));
        ChartPoint first = line.First, second = line.Second;

        h.SetView(Candles[0].Ts / 1e9, 0.1);
        h.SetView(Candles[2].Ts / 1e9, 0.5);
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(first, line.First);
        Assert.Equal(second, line.Second);
        Assert.Same(line, Assert.Single(h.Chart.Test_Manual.Lines));
    }

    [AvaloniaFact]
    public void Snap_Never_Offers_Candles_Beyond_The_Replay_Cutoff()
    {
        using var h = new Harness();
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        // Haut du corps du second candle (Open = 105) : indisponible dans le Replay.
        ManualLine line = h.DrawLine(
            h.PixelOf(1, 105, 2), h.PixelOf(0, 112, 40), RawInputModifiers.Control);

        Assert.NotEqual(Candles[1].Ts, line.First.TimestampNs);
    }

    [AvaloniaFact]
    public void Existing_Pan_Still_Works_When_No_Tool_Is_Active_And_Nothing_Is_Hit()
    {
        using var h = new Harness();
        var before = h.Chart.Test_GetViewState().CenterTimeSec;
        Point a = h.Win(h.PixelOf(1, 100, 0)), b = new(a.X + 60, a.Y);

        h.Window.MouseMove(a, RawInputModifiers.None);
        h.Window.MouseDown(a, MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(b, RawInputModifiers.None);
        h.Window.MouseUp(b, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.NotEqual(before, h.Chart.Test_GetViewState().CenterTimeSec);
    }

    private static void RightClick(Harness h, Point chartPoint)
    {
        Point p = h.Win(chartPoint);
        h.Window.MouseMove(p, RawInputModifiers.None);
        h.Window.MouseDown(p, MouseButton.Right, RawInputModifiers.None);
        h.Window.MouseUp(p, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Right_Click_On_A_Manual_Line_Opens_Its_Own_Menu_And_Delete_Removes_Only_It()
    {
        using var h = new Harness();
        ManualLine other = h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));
        ManualLine target = h.DrawLine(h.PixelOf(0, 112, 0), h.PixelOf(2, 112, 0));
        h.Click(EmptyPlotPoint(h));
        Assert.Null(h.Chart.Test_Manual.Selected);

        RightClick(h, h.PixelOf(1, 112, 0));

        Assert.Same(target, h.Chart.Test_Manual.Selected);
        ContextMenu menu = Assert.IsType<ContextMenu>(h.Chart.Test_LastManualMenu);
        string[] headers = menu.Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray();
        Assert.Equal(["Line style", "Color", "Thickness", "Delete"], headers);

        menu.Items.OfType<MenuItem>().Last().RaiseEvent(
            new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Same(other, Assert.Single(h.Chart.Test_Manual.Lines));
    }

    [AvaloniaFact]
    public void Menu_Style_Color_And_Thickness_Change_Only_The_Targeted_Line()
    {
        using var h = new Harness();
        ManualLine other = h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));
        ManualLine target = h.DrawLine(h.PixelOf(0, 112, 0), h.PixelOf(2, 112, 0));
        ChartPoint first = target.First, second = target.Second;

        RightClick(h, h.PixelOf(1, 112, 0));
        var items = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().ToArray();
        void Click(MenuItem item) => item.RaiseEvent(
            new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Click(items[0].Items.OfType<MenuItem>().ElementAt(1));   // Dashed
        Click(items[1].Items.OfType<MenuItem>().ElementAt(4));   // 5e couleur
        Click(items[2].Items.OfType<MenuItem>().ElementAt(3));   // 4 px

        Assert.Equal(ManualLineDash.Dashed, target.Appearance.Dash);
        Assert.Equal(4, target.Appearance.Thickness);
        Assert.NotEqual(ManualLineAppearance.Default.Color, target.Appearance.Color);
        Assert.Equal(ManualLineAppearance.Default, other.Appearance);
        Assert.Equal(first, target.First);
        Assert.Equal(second, target.Second);
    }

    [AvaloniaFact]
    public void Right_Click_On_Empty_Chart_Does_Not_Open_The_Manual_Menu()
    {
        using var h = new Harness();
        h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));

        RightClick(h, EmptyPlotPoint(h));

        Assert.Null(h.Chart.Test_LastManualMenu);
    }

    [AvaloniaFact]
    public void Rendering_Lines_Preview_Selection_And_Snap_Indicators_Does_Not_Throw()
    {
        using var h = new Harness();
        h.DrawLine(h.PixelOf(0, 95, 0), h.PixelOf(1, 95, 0));
        ManualLine styled = h.DrawLine(h.PixelOf(0, 112, 0), h.PixelOf(2, 112, 0));
        h.Chart.Test_Manual.SetAppearance(styled, styled.Appearance with { Dash = ManualLineDash.Dotted, Thickness = 4 });
        h.Chart.ToggleLineTool();
        h.Click(h.Near(0, 110), RawInputModifiers.Control);
        h.Move(h.Near(1, 95), RawInputModifiers.Control);
        h.CtrlDown();
        Assert.NotNull(h.Chart.Test_ManualSnap);

        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 520));
        bitmap.Render(h.Window);
    }
}
