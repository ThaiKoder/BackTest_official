using Avalonia.Headless;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Le déplacement de l'objet entier est commun à tous les objets dessinés.</summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class ManualObjectMoveTests
{
    private const long F = 1_000_000_000L;
    private static ChartPoint P(long seconds, decimal price) => new(seconds * F, (long)(price * F));

    private static ManualDrawingController NewController()
    {
        var c = new ManualDrawingController();
        c.SetContext("nq");
        c.CreationSettings = new ManualCreationSettings(FuturesInstrument.Nq, 100 * F);
        return c;
    }

    private static ManualObject Create(ManualDrawingController c, ManualDrawingKind kind)
    {
        c.ActivateTool(kind);
        c.CommitPoint(P(10, 100), 0);
        return c.Objects.Count > 0 && kind == ManualDrawingKind.RiskReward
            ? c.Objects[^1]
            : c.CommitPoint(P(30, 120), 0)!;
    }

    private static (long, long)[] Geometry(ManualObject o) =>
        Enumerable.Range(0, o.ControlPointCount).Select(i => (o.ControlPoint(i).TimestampNs, o.ControlPoint(i).PriceFixed)).ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Every_Object_Type_Moves_As_A_Whole_And_Keeps_Its_Shape(int toolIndex)
    {
        var kind = (ManualDrawingKind)toolIndex;
        var c = NewController();
        ManualObject obj = Create(c, kind);
        (long, long)[] before = Geometry(obj);
        Guid id = obj.Id;

        Assert.True(c.BeginMove(obj, P(20, 110)));
        Assert.True(c.IsMoving);
        c.UpdateDrag(P(25, 115));          // +5 s, +5 prix
        c.UpdateDrag(P(40, 90));           // le décalage est absolu depuis l'origine : -20 prix, +20 s
        Assert.True(c.EndDrag());

        (long, long)[] after = Geometry(obj);
        Assert.Equal(before.Length, after.Length);
        for (int i = 0; i < before.Length; i++)
        {
            Assert.Equal(before[i].Item1 + 20 * F, after[i].Item1);
            Assert.Equal(before[i].Item2 - 20 * F, after[i].Item2);
        }
        Assert.Equal(id, obj.Id);
        Assert.Same(obj, Assert.Single(c.Objects.Where(o => o.Id == id)));
        Assert.True(obj.IsGeometryValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cancelling_A_Move_Restores_The_Exact_Original_Geometry(int toolIndex)
    {
        var kind = (ManualDrawingKind)toolIndex;
        var c = NewController();
        ManualObject obj = Create(c, kind);
        (long, long)[] before = Geometry(obj);

        c.BeginMove(obj, P(20, 110));
        c.UpdateDrag(P(500, 300));
        c.CancelDrag();

        Assert.Equal(before, Geometry(obj));
    }

    [Fact]
    public void A_Moved_Rr_Keeps_Its_Levels_Distances_Ratio_Lock_And_Tick_Alignment()
    {
        var c = NewController();
        var rr = (ManualRiskReward)Create(c, ManualDrawingKind.RiskReward);
        c.ToggleRatioLock(rr);
        (long risk, long reward, decimal ticks) = (rr.RiskFixed, rr.RewardFixed, rr.RiskTicks);

        c.BeginMove(rr, P(20, 110));
        c.UpdateDrag(P(60, 113.1m));       // +3.1 : arrondi au tick le plus proche
        c.EndDrag();

        Assert.Equal((risk, reward, ticks), (rr.RiskFixed, rr.RewardFixed, rr.RiskTicks));
        Assert.True(rr.IsRiskRewardLocked);
        Assert.Equal(0, (rr.EntryFixed - 100 * F) % FuturesInstrument.Nq.TickSizeFixed);
        Assert.Equal(103 * F, rr.EntryFixed);
        Assert.Equal(P(50, 0).TimestampNs, rr.StartTimestampNs);
    }

    [Fact]
    public void Moving_Is_Refused_For_Unknown_Objects_And_While_Another_Interaction_Is_Running()
    {
        var c = NewController();
        var other = new ManualLine(Guid.NewGuid(), "nq", P(0, 1), P(1, 2), 0, ManualStroke.Default);
        Assert.False(c.BeginMove(other, P(0, 1)));

        ManualObject line = Create(c, ManualDrawingKind.Line);
        c.BeginMove(line, P(0, 0));
        Assert.False(c.BeginMove(line, P(0, 0)));
        c.CancelDrag();
    }

    // ------------------------------------------------------------------ souris, graphique réel
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Dragging_The_Body_With_The_Mouse_Moves_The_Object_And_A_Plain_Click_Does_Not(int toolIndex)
    {
        var kind = (ManualDrawingKind)toolIndex;
        using var h = new ManualDrawingHarness();
        h.Chart.Test_SetViewState(ManualDrawingHarness.Candles[1].Ts / 1e9, 1.5, 105, 0.4);
        h.Chart.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        ManualObject obj = kind switch
        {
            ManualDrawingKind.Line => h.DrawLine(h.PixelOf(0, 100), h.PixelOf(1, 115)),
            ManualDrawingKind.Rectangle => h.DrawRectangle(h.PixelOf(0, 95, 0), h.PixelOf(1, 115, -40)),
            ManualDrawingKind.Fibonacci => h.Draw(ManualDrawingKind.Fibonacci, h.PixelOf(0, 95), h.PixelOf(1, 115)),
            _ => PlaceRr(h)
        };
        h.Click(new Point(5, 5));   // désélection
        Point grab = BodyPoint(h, obj);
        (long, long)[] before = Geometry(obj);

        h.Click(grab);
        Assert.Same(obj, h.Chart.Test_Manual.Selected);
        Assert.Equal(before, Geometry(obj));   // un clic simple ne déplace rien

        h.Window.MouseMove(h.Win(grab), RawInputModifiers.None);
        h.Window.MouseDown(h.Win(grab), MouseButton.Left, RawInputModifiers.None);
        var target = new Point(grab.X + 30, grab.Y - 24);
        h.Window.MouseMove(h.Win(target), RawInputModifiers.Control);   // CTRL n'accroche pas un déplacement d'objet
        h.Window.MouseUp(h.Win(target), MouseButton.Left, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        (long, long)[] after = Geometry(obj);
        long dt = after[0].Item1 - before[0].Item1;
        long dp = after[0].Item2 - before[0].Item2;
        Assert.NotEqual(0, dt);
        Assert.NotEqual(0, dp);
        for (int i = 1; i < before.Length; i++)
        {
            Assert.Equal(dt, after[i].Item1 - before[i].Item1);
            Assert.Equal(dp, after[i].Item2 - before[i].Item2);
        }
        Assert.Null(h.Chart.Test_ManualSnap);
        Assert.Equal(ManualDrawingState.Idle, h.Chart.Test_Manual.State);
    }

    private static ManualRiskReward PlaceRr(ManualDrawingHarness h)
    {
        h.Chart.ToggleRiskRewardTool();
        h.Click(h.PixelOf(0, 105));
        return (ManualRiskReward)h.Chart.Test_Manual.Objects[^1];
    }

    /// <summary>Un point du corps qui n'est ni un point de contrôle, ni la ligne d'entrée.</summary>
    private static Point BodyPoint(ManualDrawingHarness h, ManualObject obj)
    {
        Point Px(ChartPoint p) => h.Chart.Test_ManualToPixel(p);
        switch (obj)
        {
            case ManualLine line:
                return new Point((Px(line.First).X * 3 + Px(line.Second).X) / 4, (Px(line.First).Y * 3 + Px(line.Second).Y) / 4);
            case ManualFibonacci fib:
                // Niveau 0.236, aux trois quarts de la largeur : ni ancrage, ni ligne de tendance.
                Point a = Px(fib.First), b = Px(fib.Second);
                return new Point(a.X + (b.X - a.X) * 0.75, h.Chart.Test_PriceToY(fib.PriceAt(0.236)));
            case ManualRectangle r:
                return new Point((Px(r.ControlPoint(0)).X + Px(r.ControlPoint(3)).X) / 2 + 10,
                                 (Px(r.ControlPoint(0)).Y + Px(r.ControlPoint(3)).Y) / 2 + 5);
            default:
                var rr = (ManualRiskReward)obj;
                // Zone de gain, au quart de la largeur : ni coin, ni ligne d'entrée.
                Point tl = Px(rr.ControlPoint(0)), br = Px(rr.ControlPoint(3));
                return new Point(tl.X + (br.X - tl.X) / 4, tl.Y + 4);
        }
    }
}
