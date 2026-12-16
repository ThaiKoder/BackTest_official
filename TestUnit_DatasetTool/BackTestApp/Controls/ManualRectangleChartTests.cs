using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class ManualRectangleChartTests
{
    private const long Fixed = ManualDrawingHarness.Fixed;
    private static readonly TemporaryBinaryDataset.Candle[] Candles = ManualDrawingHarness.Candles;

    private static double Dist(Point a, Point b) => ManualDrawingController.Distance(a, b);

    private static Point EmptyPlotPoint(ManualDrawingHarness h)
    {
        Rect plot = h.Chart.Test_GetPlotRect();
        return new Point(plot.Left + 15, plot.Top + 15);
    }

    private static void RightClick(ManualDrawingHarness h, Point chartPoint)
    {
        Point p = h.Win(chartPoint);
        h.Window.MouseMove(p, RawInputModifiers.None);
        h.Window.MouseDown(p, MouseButton.Right, RawInputModifiers.None);
        h.Window.MouseUp(p, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(ManualDrawingHarness h, Point from, Point to, RawInputModifiers m = RawInputModifiers.None)
    {
        h.Window.MouseMove(h.Win(from), m);
        h.Window.MouseDown(h.Win(from), MouseButton.Left, m);
        h.Window.MouseMove(h.Win(to), m);
        h.Window.MouseUp(h.Win(to), MouseButton.Left, m);
        Dispatcher.UIThread.RunJobs();
    }

    private static Point Corner(ManualDrawingHarness h, ManualRectangle r, int index) =>
        h.Chart.Test_ManualToPixel(r.ControlPoint(index));

    [AvaloniaTheory]
    [InlineData(1, 1)]    // gauche->droite, haut->bas
    [InlineData(-1, -1)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    public void Two_Clicks_Create_A_Rectangle_In_Every_Direction(int sx, int sy)
    {
        using var h = new ManualDrawingHarness();
        Point first = h.PixelOf(1, 103, 0);
        var second = new Point(first.X + sx * 120, first.Y + sy * 90);

        h.Chart.ToggleRectangleTool();
        Assert.True(h.Chart.IsRectangleToolActive);
        Assert.Empty(h.Chart.Test_Manual.Objects);
        h.Click(first);
        Assert.Empty(h.Chart.Test_Manual.Objects);   // pas de rectangle avant le deuxième point
        h.Move(second);
        Assert.NotNull(h.Chart.Test_Manual.PreviewObject);
        h.Click(second);

        ManualRectangle r = Assert.IsType<ManualRectangle>(Assert.Single(h.Chart.Test_Manual.Objects));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Same(r, h.Chart.Test_Manual.Selected);
        Assert.True(Dist(new Point(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y)),
            Corner(h, r, ManualRectangle.TopLeft)) < 0.05);
        Assert.True(Dist(new Point(Math.Max(first.X, second.X), Math.Max(first.Y, second.Y)),
            Corner(h, r, ManualRectangle.BottomRight)) < 0.05);
    }

    [AvaloniaFact]
    public void Preview_Follows_The_Mouse_Across_The_First_Point_Without_Creating_Objects()
    {
        using var h = new ManualDrawingHarness();
        Point first = h.PixelOf(1, 103, 0);
        h.Chart.ToggleRectangleTool();
        h.Click(first);

        h.Move(new Point(first.X + 80, first.Y + 40));
        var preview = Assert.IsType<ManualRectangle>(h.Chart.Test_Manual.PreviewObject);
        ChartPoint right = preview.ControlPoint(ManualRectangle.BottomRight);
        h.Move(new Point(first.X - 80, first.Y - 40));

        Assert.Same(preview, h.Chart.Test_Manual.PreviewObject);
        Assert.True(preview.EndTimestampNs < right.TimestampNs);
        Assert.True(preview.IsGeometryValid);
        Assert.Empty(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Right_Click_And_Escape_Cancel_Without_A_Context_Menu_Or_Rectangle()
    {
        using var h = new ManualDrawingHarness();
        var menu = new ContextMenu { Items = { new MenuItem { Header = "x" } } };
        h.Chart.ContextMenu = menu;

        h.Chart.ToggleRectangleTool();
        RightClick(h, h.PixelOf(1, 103, 0));
        Assert.Null(h.Chart.ActiveDrawingTool);

        h.Chart.ToggleRectangleTool();
        h.Click(h.PixelOf(1, 103, 0));
        RightClick(h, h.PixelOf(1, 110, 50));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);
        Assert.False(menu.IsOpen);

        h.Chart.ToggleRectangleTool();
        h.Click(h.PixelOf(1, 103, 0));
        h.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Empty(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Selecting_Another_Tool_Replaces_The_Active_One_And_Cleans_Its_Preview()
    {
        using var h = new ManualDrawingHarness();
        h.Chart.ToggleRectangleTool();
        h.Click(h.PixelOf(1, 103, 0));

        h.Chart.ToggleLineTool();

        Assert.True(h.Chart.IsLineToolActive);
        Assert.False(h.Chart.IsRectangleToolActive);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);
        Assert.Null(h.Chart.Test_Manual.PendingFirst);
    }

    [AvaloniaFact]
    public void Ctrl_Snaps_Both_Creation_Points_Independently_To_Exact_Candle_Levels()
    {
        using var h = new ManualDrawingHarness();
        // Premier point : Low de la bougie 0 (avec CTRL). Second : libre, près du High de la bougie 1 (sans CTRL).
        ManualRectangle snapped = h.DrawRectangle(
            h.Near(0, 90), h.Near(1, 115), RawInputModifiers.Control, RawInputModifiers.None);
        Assert.Equal(Candles[0].Ts, snapped.StartTimestampNs);
        Assert.Equal(90 * Fixed, snapped.LowFixed);
        Assert.NotEqual(115 * Fixed, snapped.HighFixed);   // sans CTRL : aucune accroche

        ManualRectangle both = h.DrawRectangle(
            h.Near(0, 90), h.Near(1, 115), RawInputModifiers.Control, RawInputModifiers.Control);
        Assert.Equal((Candles[0].Ts, Candles[1].Ts, 115 * Fixed, 90 * Fixed),
            (both.StartTimestampNs, both.EndTimestampNs, both.HighFixed, both.LowFixed));
    }

    [AvaloniaTheory]
    [InlineData(ManualRectangle.TopLeft)]
    [InlineData(ManualRectangle.TopRight)]
    [InlineData(ManualRectangle.BottomLeft)]
    [InlineData(ManualRectangle.BottomRight)]
    public void Each_Corner_Drags_Freely_And_Snaps_With_Ctrl_Keeping_The_Opposite_Corner(int corner)
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        ChartPoint opposite = r.ControlPoint(3 - corner);
        Point from = Corner(h, r, corner);
        Point near = h.Near(0, 110);   // High de la bougie 0

        Drag(h, from, near);
        Assert.Contains(opposite, Enumerable.Range(0, 4).Select(r.ControlPoint));
        Assert.NotEqual(110 * Fixed, r.HighFixed);                   // sans CTRL : libre

        // Reprise avec CTRL : le coin manipulé prend exactement (ts0, 110).
        ManualRectangle r2 = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        ChartPoint opposite2 = r2.ControlPoint(3 - corner);
        Drag(h, Corner(h, r2, corner), near, RawInputModifiers.Control);

        var corners = Enumerable.Range(0, 4).Select(r2.ControlPoint).ToArray();
        Assert.Contains(new ChartPoint(Candles[0].Ts, 110 * Fixed), corners);
        Assert.Contains(opposite2, corners);
        Assert.True(r2.IsGeometryValid);
    }

    [AvaloniaFact]
    public void Ctrl_Toggles_Snap_While_Dragging_A_Corner_Without_Moving_The_Mouse()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        ChartPoint anchor = r.ControlPoint(ManualRectangle.BottomLeft);
        Point from = Corner(h, r, ManualRectangle.TopRight);
        h.Window.MouseMove(h.Win(from), RawInputModifiers.None);
        h.Window.MouseDown(h.Win(from), MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(h.Win(h.Near(0, 110)), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        ChartPoint free = FindMoving(r, anchor);
        Assert.NotEqual(110 * Fixed, free.PriceFixed);

        h.CtrlDown();
        Assert.Equal(new ChartPoint(Candles[0].Ts, 110 * Fixed), FindMoving(r, anchor));
        Assert.NotNull(h.Chart.Test_ManualSnap);
        h.CtrlUp();
        Assert.Equal(free, FindMoving(r, anchor));
        Assert.Null(h.Chart.Test_ManualSnap);

        h.Window.MouseUp(h.Win(h.Near(0, 110)), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);
        Assert.Contains(anchor, Enumerable.Range(0, 4).Select(r.ControlPoint));
    }

    private static ChartPoint FindMoving(ManualRectangle r, ChartPoint anchor) =>
        Enumerable.Range(0, 4).Select(r.ControlPoint).Single(p =>
            p.TimestampNs != anchor.TimestampNs && p.PriceFixed != anchor.PriceFixed &&
            p == r.ControlPoint(3 - Enumerable.Range(0, 4).Single(i => r.ControlPoint(i) == anchor)));

    [AvaloniaFact]
    public void Snap_Ignores_Candles_Beyond_The_Replay_Cutoff_For_Rectangles_Too()
    {
        using var h = new ManualDrawingHarness();
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        ManualRectangle r = h.DrawRectangle(
            h.Near(1, 105), h.PixelOf(0, 120, 60), RawInputModifiers.Control, RawInputModifiers.Control);

        Assert.NotEqual(Candles[1].Ts, r.EndTimestampNs);
        Assert.NotEqual(Candles[1].Ts, r.StartTimestampNs);
    }

    [AvaloniaFact]
    public void Selection_Works_On_Border_And_Interior_And_Empty_Click_Deselects()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -70), h.PixelOf(1, 120, 80));
        Point tl = Corner(h, r, 0), br = Corner(h, r, 3);
        var rect = new Rect(tl, br);

        foreach (Point p in new[] { new Point(rect.Center.X, rect.Top + 1), new Point(rect.Right - 1, rect.Center.Y), rect.Center })
        {
            h.Click(EmptyPlotPoint(h));
            Assert.Null(h.Chart.Test_Manual.Selected);
            h.Click(p);
            Assert.Same(r, h.Chart.Test_Manual.Selected);
        }
    }

    [AvaloniaFact]
    public void Line_Inside_A_Rectangle_Is_Selected_Then_Rectangle_Then_Line_Again()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -70), h.PixelOf(1, 120, 90));
        ManualLine line = h.DrawLine(h.PixelOf(1, 105, -30), h.PixelOf(1, 112, 30));
        Point mid = new((h.Chart.Test_ManualToPixel(line.First).X + h.Chart.Test_ManualToPixel(line.Second).X) / 2,
            (h.Chart.Test_ManualToPixel(line.First).Y + h.Chart.Test_ManualToPixel(line.Second).Y) / 2);
        h.Click(EmptyPlotPoint(h));

        h.Click(mid);
        Assert.Same(line, h.Chart.Test_Manual.Selected);
        h.Click(new Point(Corner(h, r, 0).X + 10, Corner(h, r, 0).Y + 60));   // intérieur, loin de la ligne
        Assert.Same(r, h.Chart.Test_Manual.Selected);
        h.Click(mid);
        Assert.Same(line, h.Chart.Test_Manual.Selected);
    }

    [AvaloniaFact]
    public void Clicking_On_The_Control_Point_Of_The_Selected_Rectangle_Does_Not_Pan_The_Chart()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        var before = h.Chart.Test_GetViewState();

        Drag(h, Corner(h, r, ManualRectangle.BottomRight), new Point(Corner(h, r, 3).X + 40, Corner(h, r, 3).Y + 30));

        var after = h.Chart.Test_GetViewState();
        Assert.Equal((before.CenterTimeSec, before.CenterPrice), (after.CenterTimeSec, after.CenterPrice));
    }

    [AvaloniaFact]
    public void Menu_Offers_Outline_Fill_Text_And_Delete_And_Edits_Only_The_Target()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle other = h.DrawRectangle(h.PixelOf(0, 95, -30), h.PixelOf(0, 105, 30));
        ManualRectangle target = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        ManualLine line = h.DrawLine(h.PixelOf(2, 100, -10), h.PixelOf(2, 110, 10));
        var geometry = (target.StartTimestampNs, target.EndTimestampNs, target.HighFixed, target.LowFixed);

        Point center = new(
            (Corner(h, target, 0).X + Corner(h, target, 3).X) / 2,
            (Corner(h, target, 0).Y + Corner(h, target, 3).Y) / 2);
        RightClick(h, center);

        Assert.Same(target, h.Chart.Test_Manual.Selected);
        MenuItem[] items = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(
            ["Outline style", "Outline color", "Outline thickness", "Fill color", "Fill opacity",
             "Add text…", "Text color", "Lock", "Delete"],
            items.Select(i => (string)i.Header!).ToArray());

        void Click(MenuItem item) => item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Click(items[0].Items.OfType<MenuItem>().ElementAt(1));     // tirets
        Click(items[1].Items.OfType<MenuItem>().ElementAt(4));     // couleur du contour
        Click(items[2].Items.OfType<MenuItem>().ElementAt(3));     // 4 px
        Click(items[3].Items.OfType<MenuItem>().ElementAt(3));     // couleur du fond
        Click(items[4].Items.OfType<MenuItem>().ElementAt(0));     // opacité 0 %
        Click(items[6].Items.OfType<MenuItem>().ElementAt(2));     // couleur du texte

        Assert.Equal(StrokePattern.Dashed, target.Stroke.Pattern);
        Assert.Equal(4, target.Stroke.Thickness);
        Assert.NotEqual(ManualStroke.Default.Color, target.Stroke.Color);
        Assert.NotEqual(target.Stroke.Color, target.Fill.Color);      // contour et fond indépendants
        Assert.Equal(0, target.Fill.Opacity);
        Assert.Equal(255, target.Stroke.Color.A);                     // l'opacité du fond n'altère pas le contour
        Assert.NotEqual(Colors.White, target.Text.Color);
        Assert.Equal(ManualStroke.Default, other.Stroke);
        Assert.Equal(ManualFill.Default, other.Fill);
        Assert.Equal(ManualStroke.Default, line.Stroke);
        Assert.Equal(geometry, (target.StartTimestampNs, target.EndTimestampNs, target.HighFixed, target.LowFixed));

        Click(items[^1]);   // Supprimer
        Assert.DoesNotContain(target, h.Chart.Test_Manual.Objects);
        Assert.Equal(2, h.Chart.Test_Manual.Objects.Count);
    }

    [AvaloniaFact]
    public void Opacity_Menu_Keeps_Fill_Color_And_Outline_Untouched()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        ManualStroke stroke = r.Stroke;
        ManualFill fill = r.Fill;
        h.Chart.Test_Manual.SetFill(r, fill with { Opacity = 1 });
        Assert.Equal(1, r.Fill.Opacity);
        h.Chart.Test_Manual.SetFill(r, r.Fill with { Opacity = 0 });
        Assert.Equal((fill.Color, 0.0), (r.Fill.Color, r.Fill.Opacity));
        Assert.Equal(stroke, r.Stroke);
        Assert.Equal(ManualText.Default, r.Text);
    }

    [AvaloniaFact]
    public void Delete_Key_Removes_The_Selected_Rectangle_But_Not_While_Typing_In_A_Text_Box()
    {
        var box = new TextBox();
        using var h = new ManualDrawingHarness(box);
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        box.Focus();
        Dispatcher.UIThread.RunJobs();

        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(r, Assert.Single(h.Chart.Test_Manual.Objects));

        h.Chart.Focus();
        Dispatcher.UIThread.RunJobs();
        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Business_Coordinates_Survive_Zoom_Pan_Resize_And_Replay()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        var geometry = (r.StartTimestampNs, r.EndTimestampNs, r.HighFixed, r.LowFixed);

        h.SetView(Candles[0].Ts / 1e9, 0.1);
        h.SetView(Candles[2].Ts / 1e9, 1.5);
        h.Window.Width = 600;
        h.Window.Height = 400;
        Dispatcher.UIThread.RunJobs();
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(geometry, (r.StartTimestampNs, r.EndTimestampNs, r.HighFixed, r.LowFixed));
        Assert.Same(r, Assert.Single(h.Chart.Test_Manual.Objects));
    }

    [AvaloniaFact]
    public void Rendering_Fill_Outline_Text_Selection_Preview_And_Snap_Does_Not_Throw()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        h.Chart.Test_Manual.SetText(r, new ManualText("Zone de liquidité", Colors.Yellow));
        h.Chart.Test_Manual.SetStroke(r, r.Stroke with { Pattern = StrokePattern.Dotted, Thickness = 4 });
        h.Chart.ToggleRectangleTool();
        h.Click(h.Near(0, 110), RawInputModifiers.Control);
        h.Move(h.Near(1, 95), RawInputModifiers.Control);
        h.CtrlDown();
        Assert.NotNull(h.Chart.Test_ManualSnap);

        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 520));
        bitmap.Render(h.Window);
    }

    [AvaloniaFact]
    public void Rectangles_Are_Isolated_Per_Dataset_Context()
    {
        using var h = new ManualDrawingHarness();
        ManualRectangle r = h.DrawRectangle(h.PixelOf(1, 100, -60), h.PixelOf(1, 120, 80));
        h.Chart.Test_Manual.SetContext("autre-dataset");
        Assert.Empty(h.Chart.Test_Manual.Objects);
        h.Chart.Test_Manual.SetContext(r.ContextKey);
        Assert.Same(r, Assert.Single(h.Chart.Test_Manual.Objects));
    }
}
