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
public sealed class ManualRiskRewardChartTests
{
    private const long Fixed = ManualDrawingHarness.Fixed;
    private static readonly TemporaryBinaryDataset.Candle[] Candles = ManualDrawingHarness.Candles;
    private const long TickFixed = Fixed / 4;

    /// <summary>Vue large (0.4 prix/pixel, 1.5 s/pixel) : un RR de 250 ticks et ses 10 bougies tiennent à l'écran.</summary>
    private static ManualDrawingHarness NewHarness(Control? extra = null)
    {
        var h = new ManualDrawingHarness(extra);
        h.Chart.Test_SetViewState(Candles[1].Ts / 1e9, 1.5, 105, 0.4);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();
        return h;
    }

    private static ManualRiskReward PlaceRr(ManualDrawingHarness h, Point at, RawInputModifiers m = RawInputModifiers.None)
    {
        h.Chart.ToggleRiskRewardTool();
        h.Click(at, m);
        return Assert.IsType<ManualRiskReward>(h.Chart.Test_Manual.Objects[^1]);
    }

    private static Point Handle(ManualDrawingHarness h, ManualRiskReward rr, int index) =>
        h.Chart.Test_ManualToPixel(rr.ControlPoint(index));

    private static void Drag(ManualDrawingHarness h, Point from, Point to, RawInputModifiers m = RawInputModifiers.None)
    {
        h.Window.MouseMove(h.Win(from), m);
        h.Window.MouseDown(h.Win(from), MouseButton.Left, m);
        h.Window.MouseMove(h.Win(to), m);
        h.Window.MouseUp(h.Win(to), MouseButton.Left, m);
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

    private static Point LockButtonCenter(ManualDrawingHarness h, ManualRiskReward rr) =>
        RiskRewardLayout.Compute(rr, pt => h.Chart.Test_ManualToPixel(pt)).LockButton.Center;

    private static Point EmptyPlotPoint(ManualDrawingHarness h)
    {
        Rect plot = h.Chart.Test_GetPlotRect();
        return new Point(plot.Right - 15, plot.Top + 15);
    }

    // ------------------------------------------------------------------ création
    [AvaloniaFact]
    public void The_Rr_Tool_Previews_Completely_Then_One_Click_Creates_The_Object_And_Leaves_The_Tool()
    {
        using var h = NewHarness();
        Point click = h.PixelOf(0, 105);

        h.Chart.ToggleRiskRewardTool();
        Assert.True(h.Chart.IsRiskRewardToolActive);
        Assert.False(h.Chart.IsLineToolActive);
        h.Move(click);

        var preview = Assert.IsType<ManualRiskReward>(h.Chart.Test_Manual.PreviewObject);
        Assert.Empty(h.Chart.Test_Manual.Objects);
        Assert.Equal(250m, preview.RiskTicks);
        Assert.Equal(250m, preview.RewardTicks);

        h.Move(new Point(click.X + 30, click.Y - 40));
        Assert.Same(preview, h.Chart.Test_Manual.PreviewObject);   // suit la souris, sans nouvel objet

        h.Click(click);

        ManualRiskReward rr = Assert.IsType<ManualRiskReward>(Assert.Single(h.Chart.Test_Manual.Objects));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.False(h.Chart.IsRiskRewardToolActive);
        Assert.Same(rr, h.Chart.Test_Manual.Selected);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);
        Assert.InRange(rr.EntryFixed, 104 * Fixed, 106 * Fixed);
        Assert.Equal(0, rr.EntryFixed % TickFixed);
        Assert.Equal(250m, rr.RiskTicks);
        Assert.Equal(250m, rr.RewardTicks);
        Assert.Equal(1.0, rr.RiskRewardRatio);
        Assert.Equal(RiskRewardDirection.Long, rr.Direction);
        Assert.False(rr.IsRiskRewardLocked);
        // Largeur : dix intervalles du timeframe affiché (1 minute), vers la droite.
        Assert.Equal(10 * 60 * 1_000_000_000L, rr.DurationNs);
        Assert.InRange(rr.StartTimestampNs, Candles[0].Ts - 2_000_000_000L, Candles[0].Ts + 2_000_000_000L);
        Assert.Equal(5, rr.ControlPointCount);

        // Un clic suivant n'en crée pas un second (l'outil est désactivé).
        h.Click(EmptyPlotPoint(h));
        Assert.Single(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Right_Click_And_Escape_Cancel_The_Rr_Creation_Without_A_Context_Menu()
    {
        using var h = NewHarness();
        var menu = new ContextMenu { Items = { new MenuItem { Header = "x" } } };
        h.Chart.ContextMenu = menu;

        h.Chart.ToggleRiskRewardTool();
        h.Move(h.PixelOf(0, 105));
        RightClick(h, h.PixelOf(0, 105));
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);
        Assert.Empty(h.Chart.Test_Manual.Objects);
        Assert.False(menu.IsOpen);

        h.Chart.ToggleRiskRewardTool();
        h.Move(h.PixelOf(0, 105));
        h.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(h.Chart.ActiveDrawingTool);
        Assert.Empty(h.Chart.Test_Manual.Objects);
    }

    [AvaloniaFact]
    public void Switching_Between_Line_Rectangle_And_Rr_Keeps_One_Active_Tool_And_Clean_Previews()
    {
        using var h = NewHarness();
        h.Chart.ToggleRiskRewardTool();
        h.Move(h.PixelOf(0, 105));
        Assert.NotNull(h.Chart.Test_Manual.PreviewObject);

        h.Chart.ToggleRectangleTool();
        Assert.True(h.Chart.IsRectangleToolActive);
        Assert.False(h.Chart.IsRiskRewardToolActive);
        Assert.Null(h.Chart.Test_Manual.PreviewObject);

        h.Chart.ToggleLineTool();
        h.Click(h.PixelOf(0, 100));
        Assert.Empty(h.Chart.Test_Manual.Objects);   // Ligne : toujours deux clics
        h.Chart.ToggleRiskRewardTool();
        Assert.Null(h.Chart.Test_Manual.PendingFirst);
    }

    [AvaloniaFact]
    public void Ctrl_Snaps_The_Creation_Point_To_The_Exact_Ohlc_Level_And_Time()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.Near(0, 110), RawInputModifiers.Control);

        Assert.Equal(110 * Fixed, rr.EntryFixed);
        Assert.Equal(Candles[0].Ts, rr.StartTimestampNs);
        Assert.Equal(110 * Fixed - 250 * TickFixed, rr.StopLossFixed);   // SL/TP : 250 ticks de l'entrée, sans autre accroche
        Assert.Equal(110 * Fixed + 250 * TickFixed, rr.TakeProfitFixed);

        // Sans CTRL, aucune accroche : la position suit la souris à ~3 pixels près.
        ManualRiskReward free = PlaceRr(h, h.Near(1, 115));
        Assert.NotEqual(Candles[1].Ts, free.StartTimestampNs);
    }

    [AvaloniaFact]
    public void An_Rr_Created_During_Replay_Never_Snaps_To_Unavailable_Candles()
    {
        using var h = NewHarness();
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        ManualRiskReward rr = PlaceRr(h, h.Near(1, 115), RawInputModifiers.Control);

        Assert.NotEqual(Candles[1].Ts, rr.StartTimestampNs);
        Assert.NotEqual(115 * Fixed, rr.EntryFixed);
        Assert.Equal(Candles[0].Ts + 59_000_000_000L, rr.CreatedAtDataTimestampNs);
    }

    // ------------------------------------------------------------------ coins
    [AvaloniaTheory]
    [InlineData(ManualRiskReward.TopLeft)]
    [InlineData(ManualRiskReward.TopRight)]
    [InlineData(ManualRiskReward.BottomLeft)]
    [InlineData(ManualRiskReward.BottomRight)]
    public void All_Four_Corners_Are_Really_Draggable_With_The_Mouse(int corner)
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        ChartPoint opposite = rr.ControlPoint(3 - corner);
        long entry = rr.EntryFixed;
        bool top = corner is ManualRiskReward.TopLeft or ManualRiskReward.TopRight;
        bool left = corner is ManualRiskReward.TopLeft or ManualRiskReward.BottomLeft;
        Point from = Handle(h, rr, corner);
        ChartPoint before = rr.ControlPoint(corner);

        Drag(h, from, new Point(from.X + (left ? 30 : -30), from.Y + (top ? 40 : -40)));

        ChartPoint after = rr.ControlPoint(corner);
        Assert.NotEqual(before.TimestampNs, after.TimestampNs);
        Assert.NotEqual(before.PriceFixed, after.PriceFixed);
        Assert.Equal(opposite, rr.ControlPoint(3 - corner));   // coin diagonalement opposé fixe
        Assert.Equal(entry, rr.EntryFixed);
        Assert.True(rr.IsGeometryValid);
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);
    }

    [AvaloniaFact]
    public void Ctrl_Snaps_A_Dragged_Corner_And_Recomputes_The_Locked_Opposite_Level_Without_A_Second_Snap()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        long entry = rr.EntryFixed;
        h.Chart.Test_Manual.ToggleRatioLock(rr);

        // Coin du stop (Long : bas) accroché au Low de la bougie 1 (95) : risque = entrée - 95.
        Point from = Handle(h, rr, ManualRiskReward.BottomRight);
        Drag(h, from, h.Near(1, 95), RawInputModifiers.Control);

        Assert.Equal(95 * Fixed, rr.StopLossFixed);
        Assert.Equal(Candles[1].Ts, rr.EndTimestampNs);
        Assert.Equal(entry, rr.EntryFixed);
        Assert.Equal(1.0, rr.RiskRewardRatio, 9);                       // 1:1 verrouillé
        Assert.Equal(entry + (entry - 95 * Fixed), rr.TakeProfitFixed);  // conséquence mathématique, pas une accroche
    }

    [AvaloniaFact]
    public void An_Ohlc_Snap_Beyond_The_Entry_Is_Corrected_And_Not_Reported_As_Exact()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.Near(0, 90), RawInputModifiers.Control);
        Assert.Equal(90 * Fixed, rr.EntryFixed);

        // Le stop d'un Long glissé vers le High de la bougie 1 (115) traverserait l'entrée.
        Point from = Handle(h, rr, ManualRiskReward.BottomRight);
        h.Window.MouseMove(h.Win(from), RawInputModifiers.None);
        h.Window.MouseDown(h.Win(from), MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(h.Win(h.Near(1, 115)), RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.False(h.Chart.Test_Manual.LastDragExact);
        Assert.Null(h.Chart.Test_ManualSnap);
        Assert.Equal(rr.EntryFixed - TickFixed, rr.StopLossFixed);   // bloqué à un tick de l'entrée
        h.Window.MouseUp(h.Win(h.Near(1, 115)), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(rr.IsGeometryValid);
        Assert.Equal(RiskRewardDirection.Long, rr.Direction);
    }

    // ------------------------------------------------------------------ entrée et cadenas
    [AvaloniaFact]
    public void The_Entry_Line_And_Its_Center_Handle_Move_Only_The_Entry_Vertically()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        (long sl, long tp, long s, long e) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.StartTimestampNs, rr.EndTimestampNs);

        // Par le point central, avec un mouvement horizontal parasite.
        Point center = Handle(h, rr, ManualRiskReward.EntryHandle);
        Drag(h, center, new Point(center.X + 60, center.Y - 40));
        Assert.Equal((sl, tp, s, e), (rr.StopLossFixed, rr.TakeProfitFixed, rr.StartTimestampNs, rr.EndTimestampNs));
        long afterHandle = rr.EntryFixed;
        Assert.InRange(afterHandle, 105 * Fixed + 10 * Fixed, 105 * Fixed + 22 * Fixed);   // ~16 points plus haut

        // Par la ligne, loin du point central.
        Point onLine = new(Handle(h, rr, ManualRiskReward.TopLeft).X + 40, h.Chart.Test_ManualToPixel(new ChartPoint(rr.StartTimestampNs, rr.EntryFixed)).Y);
        Drag(h, onLine, new Point(onLine.X - 25, onLine.Y + 20));
        Assert.True(rr.EntryFixed < afterHandle);
        Assert.Equal((sl, tp, s, e), (rr.StopLossFixed, rr.TakeProfitFixed, rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.True(rr.IsGeometryValid);
    }

    [AvaloniaFact]
    public void The_Lock_Button_Only_Toggles_The_Lock_And_Never_Moves_Selects_Or_Pans()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        (long sl, long tp, long entry) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed);
        var view = h.Chart.Test_GetViewState();
        Point button = LockButtonCenter(h, rr);

        h.Click(button);
        Assert.True(rr.IsRiskRewardLocked);
        Assert.Equal(1.0, rr.LockedRiskRewardRatio);
        Assert.Same(rr, h.Chart.Test_Manual.Selected);
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);

        // Appuyer sur le cadenas (même suivi d'une glissée) ne déplace ni le graphique ni les niveaux.
        Drag(h, button, new Point(button.X + 80, button.Y + 50));
        var after = h.Chart.Test_GetViewState();
        Assert.Equal((view.CenterTimeSec, view.CenterPrice), (after.CenterTimeSec, after.CenterPrice));
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));
        Assert.False(rr.IsRiskRewardLocked);   // un seul basculement : le cadenas se comporte comme un bouton

        h.Click(button);
        Assert.True(rr.IsRiskRewardLocked);
        h.Click(button);
        Assert.False(rr.IsRiskRewardLocked);
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));

        // Le cadenas d'un objet non sélectionné reste actif sans changer la sélection.
        h.Click(EmptyPlotPoint(h));
        Assert.Null(h.Chart.Test_Manual.Selected);
        h.Click(button);
        Assert.True(rr.IsRiskRewardLocked);
        Assert.Null(h.Chart.Test_Manual.Selected);
    }

    [AvaloniaFact]
    public void The_Lock_Tooltip_Names_The_Action_And_Disappears_Away_From_The_Button()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        Point button = LockButtonCenter(h, rr);

        h.Move(button);
        Assert.Equal("Verrouiller le ratio Risk/Reward", h.Chart.Test_HoverTooltip);
        h.Click(button);
        h.Move(new Point(button.X + 1, button.Y));
        Assert.Equal("Déverrouiller le ratio Risk/Reward", h.Chart.Test_HoverTooltip);
        h.Move(EmptyPlotPoint(h));
        Assert.Null(h.Chart.Test_HoverTooltip);
    }

    // ------------------------------------------------------------------ menu, suppression
    [AvaloniaFact]
    public void The_Context_Menu_Exposes_The_Rr_Settings_And_Edits_Only_The_Target()
    {
        using var h = NewHarness();
        ManualRiskReward other = PlaceRr(h, h.PixelOf(0, 100));
        ManualRiskReward target = PlaceRr(h, h.PixelOf(1, 108));
        Point inside = new((Handle(h, target, 0).X + Handle(h, target, 3).X) / 2,
                           Handle(h, target, 0).Y + 30);

        RightClick(h, inside);

        Assert.Same(target, h.Chart.Test_Manual.Selected);
        MenuItem[] items = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().ToArray();
        string[] headers = items.Select(i => (string)i.Header!).ToArray();
        Assert.Equal(
            ["Direction", "Quantity", "Outline style", "Outline color", "Outline thickness",
             "Gain zone color", "Gain zone opacity", "Loss zone color", "Loss zone opacity",
             "Entry line style", "Entry line color", "Entry line thickness", "Label color",
             "Add text…", "Text color", "Delete"],
            headers);

        void Click(string header, int entry)
        {
            MenuItem item = items.Single(i => (string)i.Header! == header);
            item.Items.OfType<MenuItem>().ElementAt(entry)
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        }

        long entryPrice = target.EntryFixed;
        Click("Direction", 1);   // Short
        Assert.Equal(RiskRewardDirection.Short, target.Direction);
        Assert.Equal(entryPrice, target.EntryFixed);
        Assert.Equal(250m, target.RiskTicks);
        Click("Quantity", 3);    // 5
        Assert.Equal(5, target.Quantity);
        Assert.Equal(6250m, target.PotentialLoss);
        Click("Gain zone color", 2);
        Click("Gain zone opacity", 4);
        Click("Loss zone opacity", 0);
        Click("Entry line thickness", 3);
        Click("Label color", 4);

        Assert.NotEqual(RiskRewardDefaults.GainFill.Color, target.GainFill.Color);
        Assert.Equal(0.5, target.GainFill.Opacity);
        Assert.Equal(RiskRewardDefaults.LossFill.Color, target.LossFill.Color);   // indépendante
        Assert.Equal(0, target.LossFill.Opacity);
        Assert.Equal(4, target.EntryStroke.Thickness);
        Assert.NotEqual(Colors.White, target.LabelColor);
        Assert.Equal(RiskRewardDefaults.GainFill, other.GainFill);
        Assert.Equal(RiskRewardDirection.Long, other.Direction);
        Assert.Equal(1, other.Quantity);

        Assert.Equal(2, h.Chart.Test_Manual.Objects.Count);   // aucune suppression involontaire
    }

    [AvaloniaFact]
    public void Delete_Menu_Item_And_Delete_Key_Remove_The_Whole_Rr_Through_The_Same_Path()
    {
        var box = new TextBox();
        using var h = NewHarness(box);
        ManualRiskReward a = PlaceRr(h, h.PixelOf(0, 100));
        ManualRiskReward b = PlaceRr(h, h.PixelOf(1, 110));

        // Suppr dans un champ de saisie : ignorée.
        box.Focus();
        Dispatcher.UIThread.RunJobs();
        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, h.Chart.Test_Manual.Objects.Count);

        h.Chart.Focus();
        Dispatcher.UIThread.RunJobs();
        h.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(a, Assert.Single(h.Chart.Test_Manual.Objects));
        Assert.Null(h.Chart.Test_Manual.Selected);

        h.Chart.Test_Manual.Select(a);
        Point inside = new((Handle(h, a, 0).X + Handle(h, a, 3).X) / 2, Handle(h, a, 0).Y + 30);
        RightClick(h, inside);
        MenuItem delete = h.Chart.Test_LastManualMenu!.Items.OfType<MenuItem>().Single(i => (string)i.Header! == "Delete");
        delete.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Empty(h.Chart.Test_Manual.Objects);
        _ = b;
    }

    // ------------------------------------------------------------------ vue, Replay, rendu
    [AvaloniaFact]
    public void Business_Values_Survive_Zoom_Pan_Resize_And_Replay_Without_Any_Automatic_Action()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        h.Chart.Test_Manual.ToggleRatioLock(rr);
        var snapshot = (rr.StartTimestampNs, rr.EndTimestampNs, rr.EntryFixed, rr.StopLossFixed, rr.TakeProfitFixed,
            rr.RiskTicks, rr.RewardTicks, rr.PotentialLoss, rr.PotentialGain, rr.LockedRiskRewardRatio);

        h.Chart.Test_SetViewState(Candles[0].Ts / 1e9, 0.2, 100, 0.1);
        h.Chart.Test_SetViewState(Candles[2].Ts / 1e9, 3, 130, 1.2);
        h.Window.Width = 600;
        h.Window.Height = 400;
        Dispatcher.UIThread.RunJobs();
        h.Chart.Test_SetReplayCutoff(Candles[0].Ts + 59_000_000_000L);   // le marché « traverse » les niveaux
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(snapshot, (rr.StartTimestampNs, rr.EndTimestampNs, rr.EntryFixed, rr.StopLossFixed, rr.TakeProfitFixed,
            rr.RiskTicks, rr.RewardTicks, rr.PotentialLoss, rr.PotentialGain, rr.LockedRiskRewardRatio));
        Assert.Same(rr, Assert.Single(h.Chart.Test_Manual.Objects));
    }

    [AvaloniaFact]
    public void Rendering_Preview_Locked_And_Unlocked_Rr_With_Text_Selection_And_Snap_Does_Not_Throw()
    {
        using var h = NewHarness();
        ManualRiskReward rr = PlaceRr(h, h.PixelOf(0, 105));
        h.Chart.Test_Manual.SetText(rr, new ManualText("Setup A", Colors.Yellow));
        h.Chart.Test_Manual.ToggleRatioLock(rr);
        h.Chart.Test_Manual.Update(rr, r => r.ChangeDirection(RiskRewardDirection.Short));
        PlaceRr(h, h.PixelOf(1, 100));
        h.Chart.ToggleRiskRewardTool();
        h.Move(h.Near(1, 110), RawInputModifiers.Control);
        h.CtrlDown();

        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 520));
        bitmap.Render(h.Window);
        Assert.NotNull(h.Chart.Test_Manual.PreviewObject);
    }
}
