using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Fibonacci Retracement piloté à la souris sur un vrai graphique headless.</summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class ManualFibonacciChartTests
{
    private const long Fixed = ManualDrawingHarness.Fixed;

    private static double Dist(Point a, Point b) => ManualDrawingController.Distance(a, b);

    private static ManualFibonacci DrawFib(ManualDrawingHarness h, Point first, Point second) =>
        (ManualFibonacci)h.Draw(ManualDrawingKind.Fibonacci, first, second);

    /// <summary>Point d'un niveau aux trois quarts de la largeur (loin des ancrages et de la ligne de tendance).</summary>
    private static Point LevelPoint(ManualDrawingHarness h, ManualFibonacci fib, double ratio)
    {
        Point a = h.Chart.Test_ManualToPixel(fib.First), b = h.Chart.Test_ManualToPixel(fib.Second);
        double x = Math.Min(a.X, b.X) + Math.Abs(b.X - a.X) * 0.75;
        return new Point(x, h.Chart.Test_PriceToY(fib.PriceAt(ratio)));
    }

    private static void Drag(ManualDrawingHarness h, Point from, Point to)
    {
        h.Window.MouseMove(h.Win(from), RawInputModifiers.None);
        h.Window.MouseDown(h.Win(from), MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(h.Win(to), RawInputModifiers.None);
        h.Window.MouseUp(h.Win(to), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void RightClick(ManualDrawingHarness h, Point chartPoint)
    {
        Point p = h.Win(chartPoint);
        h.Window.MouseMove(p, RawInputModifiers.None);
        h.Window.MouseDown(p, MouseButton.Right, RawInputModifiers.None);
        h.Window.MouseUp(p, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Invoke(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static string HeaderText(MenuItem item) => item.Header switch
    {
        string text => text,
        StackPanel panel => panel.Children.OfType<TextBlock>().Single().Text!,
        _ => string.Empty
    };

    [AvaloniaTheory]
    [InlineData(95, 112)]    // haussier
    [InlineData(112, 95)]    // baissier
    public void Two_Clicks_Create_A_Fibonacci_Whose_Anchors_And_Levels_Match_The_Pixels(double firstPrice, double secondPrice)
    {
        using var h = new ManualDrawingHarness();
        Point first = h.PixelOf(0, firstPrice);
        Point second = h.PixelOf(1, secondPrice);

        h.Chart.ToggleFibonacciTool();
        Assert.True(h.Chart.IsFibonacciToolActive);
        h.Click(first);
        Assert.Empty(h.Chart.Test_Manual.Objects);
        h.Move(second);
        Assert.IsType<ManualFibonacci>(h.Chart.Test_Manual.PreviewObject);
        h.Click(second);

        var fib = Assert.IsType<ManualFibonacci>(Assert.Single(h.Chart.Test_Manual.Objects));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Same(fib, h.Chart.Test_Manual.Selected);
        Assert.True(Dist(first, h.Chart.Test_ManualToPixel(fib.First)) < 0.05);
        Assert.True(Dist(second, h.Chart.Test_ManualToPixel(fib.Second)) < 0.05);
        Assert.Equal(secondPrice > firstPrice, fib.IsBullish);
        // 0 au second point, 1 au premier, 0.618 au prorata.
        Assert.Equal(second.Y, h.Chart.Test_PriceToY(fib.PriceAt(0)), 1);
        Assert.Equal(first.Y, h.Chart.Test_PriceToY(fib.PriceAt(1)), 1);
        Assert.Equal(second.Y + (first.Y - second.Y) * 0.618, h.Chart.Test_PriceToY(fib.PriceAt(0.618)), 1);
    }

    [AvaloniaFact]
    public void Anchors_Stay_In_Business_Coordinates_Across_Zoom_And_Scroll_And_Levels_Remain_Clickable()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci fib = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        (ChartPoint a, ChartPoint b) = (fib.First, fib.Second);
        Rect plot = h.Chart.Test_GetPlotRect();
        h.Click(new Point(plot.Left + 15, plot.Top + 15));   // zone vide : désélection
        Assert.Null(h.Chart.Test_Manual.Selected);

        h.Chart.Test_SetViewState(ManualDrawingHarness.Candles[0].Ts / 1e9 + 30, 0.3, 100, 0.05);   // zoom + défilement
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((a, b), (fib.First, fib.Second));
        Assert.True(Dist(h.PixelOf(0, 95), h.Chart.Test_ManualToPixel(fib.First)) < 0.05);
        h.Click(LevelPoint(h, fib, 0.382));
        Assert.Same(fib, h.Chart.Test_Manual.Selected);
        Assert.Equal((a, b), (fib.First, fib.Second));   // un clic simple ne déplace rien
    }

    [AvaloniaFact]
    public void Dragging_An_Anchor_Moves_Only_That_Anchor_And_Recomputes_The_Levels()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci fib = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        ChartPoint first = fib.First;
        long before = fib.PriceFixedAt(0.5);

        Point anchor = h.Chart.Test_ManualToPixel(fib.Second);
        Point target = h.PixelOf(2, 110);
        Drag(h, anchor, target);

        Assert.Equal(first, fib.First);
        Assert.True(Dist(target, h.Chart.Test_ManualToPixel(fib.Second)) < 0.05);
        Assert.NotEqual(before, fib.PriceFixedAt(0.5));
        Assert.InRange(fib.PriceFixedAt(0.5) - (fib.First.PriceFixed + fib.Second.PriceFixed) / 2, -1, 1);
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);
    }

    [AvaloniaFact]
    public void Dragging_A_Level_Moves_The_Whole_Fibonacci()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci fib = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        (ChartPoint a, ChartPoint b) = (fib.First, fib.Second);
        Point grab = LevelPoint(h, fib, 0.236);

        Drag(h, grab, new Point(grab.X + 40, grab.Y + 30));

        long dt = fib.First.TimestampNs - a.TimestampNs, dp = fib.First.PriceFixed - a.PriceFixed;
        Assert.NotEqual(0, dt);
        Assert.NotEqual(0, dp);
        Assert.Equal(new ChartPoint(b.TimestampNs + dt, b.PriceFixed + dp), fib.Second);
    }

    [AvaloniaFact]
    public void The_Context_Menu_Exposes_Levels_Global_Settings_Lock_And_Delete()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci other = DrawFib(h, h.PixelOf(0, 92), h.PixelOf(0, 98, 60));
        ManualFibonacci fib = DrawFib(h, h.PixelOf(1, 100), h.PixelOf(2, 114));

        RightClick(h, LevelPoint(h, fib, 0.618));
        Assert.Same(fib, h.Chart.Test_Manual.Selected);
        MenuItem[] items = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(
            ["Levels", "Extend lines", "Reverse", "Fill between levels  ✓", "Fill opacity", "Labels position",
             "Trend line", "Lock", "Delete"],
            items.Select(HeaderText));
        MenuItem Item(string header) => items.Single(i => HeaderText(i).StartsWith(header, StringComparison.Ordinal));

        // Un sous-menu par niveau, plus ajout et réinitialisation.
        MenuItem[] levels = Item("Levels").Items.OfType<MenuItem>().ToArray();
        Assert.Equal(["0", "0.236", "0.382", "0.5", "0.618", "0.705", "0.786", "1", "Add level…", "Reset default levels"],
            levels.Select(HeaderText));
        MenuItem[] level0 = levels[0].Items.OfType<MenuItem>().ToArray();
        Assert.Equal(["Visible  ✓", "Ratio…", "Line style", "Color", "Thickness", "Opacity", "Show ratio  ✓",
            "Show price  ✓", "Remove level"], level0.Select(HeaderText));

        Invoke(level0[0]);                                              // masque le niveau 0
        Assert.False(fib.Style.Levels[0].Enabled);
        Invoke(level0[4].Items.OfType<MenuItem>().ElementAt(2));        // épaisseur 3 px
        Assert.Equal(3, fib.Style.Levels[0].Stroke.Thickness);
        Invoke(levels[7].Items.OfType<MenuItem>().Last());              // supprime le niveau 1
        Assert.Equal(7, fib.Style.Levels.Length);
        Invoke(Item("Extend lines").Items.OfType<MenuItem>().Single(i => HeaderText(i) == "Both"));
        Assert.Equal(FibonacciExtension.Both, fib.Style.Extension);
        Invoke(Item("Reverse"));
        Assert.True(fib.Style.Reversed);
        Invoke(Item("Lock"));
        Assert.True(fib.IsLocked);

        Assert.Same(FibonacciStyle.Default, other.Style);   // seule la cible est modifiée
        Assert.False(other.IsLocked);
    }

    [AvaloniaFact]
    public void A_Locked_Fibonacci_Resists_Anchor_And_Body_Drags_And_The_Menu_Unlocks_It()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci fib = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        h.Chart.Test_Manual.ToggleLock(fib);
        (ChartPoint a, ChartPoint b) = (fib.First, fib.Second);

        Drag(h, h.Chart.Test_ManualToPixel(fib.Second), h.PixelOf(2, 110));
        Point level = LevelPoint(h, fib, 0.5);
        Drag(h, level, new Point(level.X + 40, level.Y + 30));

        Assert.Equal((a, b), (fib.First, fib.Second));
        Assert.Same(fib, h.Chart.Test_Manual.Selected);

        RightClick(h, LevelPoint(h, fib, 0.5));
        MenuItem unlock = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().Single(i => HeaderText(i) == "Unlock");
        Invoke(unlock);
        Assert.False(fib.IsLocked);
    }

    [AvaloniaFact]
    public void Hovering_Any_Drawn_Object_Shows_The_Hand_Cursor_Locked_Or_Not()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci fib = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        ManualLine line = h.DrawLine(h.PixelOf(1, 100, 80), h.PixelOf(2, 108));
        Rect plot = h.Chart.Test_GetPlotRect();
        Point empty = new(plot.Left + 15, plot.Top + 15);
        Point onLine = new((h.Chart.Test_ManualToPixel(line.First).X + h.Chart.Test_ManualToPixel(line.Second).X) / 2,
                           (h.Chart.Test_ManualToPixel(line.First).Y + h.Chart.Test_ManualToPixel(line.Second).Y) / 2);

        h.Move(empty);
        Assert.Null(h.Chart.Cursor);
        h.Move(LevelPoint(h, fib, 0.5));
        Assert.NotNull(h.Chart.Cursor);   // main sur un niveau
        h.Move(onLine);
        Assert.NotNull(h.Chart.Cursor);

        h.Chart.Test_Manual.ToggleLock(line);
        h.Move(empty);
        h.Move(onLine);
        Assert.NotNull(h.Chart.Cursor);   // verrouillé : toujours la main
        h.Move(empty);
        Assert.Null(h.Chart.Cursor);
    }

    [AvaloniaFact]
    public void Escape_And_Right_Click_Cancel_Creation_And_Delete_Removes_The_Selection()
    {
        using var h = new ManualDrawingHarness();
        h.Chart.ToggleFibonacciTool();
        h.Click(h.PixelOf(0, 95));
        h.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);

        h.Chart.ToggleFibonacciTool();
        h.Click(h.PixelOf(0, 95));
        RightClick(h, h.PixelOf(1, 110));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Empty(h.Chart.Test_Manual.Objects);

        DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        h.Chart.Focus();
        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Rendering_Several_Styled_Fibonacci_With_Selection_Preview_And_Extension_Does_Not_Throw()
    {
        using var h = new ManualDrawingHarness();
        ManualFibonacci a = DrawFib(h, h.PixelOf(0, 95), h.PixelOf(1, 112));
        h.Chart.Test_Manual.Update(a, f => f.Style = f.Style with
        {
            Extension = FibonacciExtension.Both,
            LabelHorizontal = FibonacciLabelHorizontal.Right,
            LabelVertical = FibonacciLabelVertical.Middle,
            Levels = f.Style.Levels.Add(new FibonacciLevel(-0.27, true, ManualStroke.Default, 0.5))
        });
        ManualFibonacci b = DrawFib(h, h.PixelOf(1, 100), h.PixelOf(2, 90));
        h.Chart.Test_Manual.Update(b, f => f.Style = f.Style with { Reversed = true, FillBetweenLevels = false });
        h.Chart.Test_Manual.ToggleLock(b);
        h.Chart.ToggleFibonacciTool();
        h.Click(h.PixelOf(0, 100));
        h.Move(h.PixelOf(2, 108));

        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 520));
        bitmap.Render(h.Window);
        Assert.NotNull(h.Chart.Test_Manual.PreviewObject);
        Assert.Equal(2, h.Chart.Test_Manual.Objects.Count);
    }
}
