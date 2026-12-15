using Avalonia;
using Avalonia.Input;
using BacktestApp.Controls;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class ManualDrawingControllerTests
{
    private static readonly ChartPoint A = new(1_000_000_000L, 100_000_000_000L);
    private static readonly ChartPoint B = new(5_000_000_000L, 120_000_000_000L);

    // Pixel = (secondes * 10, 1000 - prix) pour des tests de hit-testing déterministes.
    private static Point ToPixel(ChartPoint p) =>
        new(p.TimestampNs / 1e8, 1000 - p.PriceFixed / 1e9);

    private static ManualDrawingController NewController()
    {
        var controller = new ManualDrawingController();
        controller.SetContext("nq");
        return controller;
    }

    private static ManualLine Create(ManualDrawingController c, ChartPoint first, ChartPoint second)
    {
        c.ActivateTool(ManualDrawingKind.Line);
        Assert.Null(c.CommitPoint(first, 0));
        return Assert.IsType<ManualLine>(c.CommitPoint(second, 42));
    }

    [Fact]
    public void Activating_The_Tool_Creates_Nothing_And_Waits_For_The_First_Point()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Line);

        Assert.Equal(ManualDrawingState.DrawingAwaitingFirstPoint, c.State);
        Assert.Empty(c.Objects);
        Assert.Null(c.PendingFirst);
    }

    [Fact]
    public void Two_Clicks_Create_A_Manual_Line_Select_It_And_Leave_The_Tool()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);

        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Same(line, c.Selected);
        Assert.Same(line, Assert.Single(c.Objects));
        Assert.Equal(ChartObjectOrigin.Manual, line.Origin);
        Assert.Equal(A, line.First);
        Assert.Equal(B, line.Second);
        Assert.Equal(42, line.CreatedAtDataTimestampNs);
        Assert.Equal("nq", line.ContextKey);
        Assert.Null(c.PendingFirst);
        Assert.Null(c.Preview);
    }

    [Fact]
    public void A_Second_Point_Identical_To_The_First_Is_Ignored()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(A, 0);

        Assert.Null(c.CommitPoint(A, 0));
        Assert.Empty(c.Objects);
        Assert.Equal(ManualDrawingState.DrawingAwaitingSecondPoint, c.State);
    }

    [Theory]
    [InlineData(1, 100, 9, 120)] // ascendante
    [InlineData(1, 120, 9, 100)] // descendante
    [InlineData(1, 100, 9, 100)] // horizontale
    [InlineData(5, 100, 5, 120)] // verticale
    [InlineData(9, 100, 1, 120)] // droite vers gauche
    public void All_Orientations_Are_Accepted(long t1, long p1, long t2, long p2)
    {
        var c = NewController();
        ManualLine line = Create(
            c,
            new ChartPoint(t1 * 1_000_000_000L, p1 * 1_000_000_000L),
            new ChartPoint(t2 * 1_000_000_000L, p2 * 1_000_000_000L));

        Assert.Equal(t1 * 1_000_000_000L, line.First.TimestampNs);
        Assert.Equal(t2 * 1_000_000_000L, line.Second.TimestampNs);
        Assert.Equal(t1 == t2, line.IsVertical);
    }

    [Fact]
    public void Cancel_Before_Or_After_The_First_Point_Removes_Temporary_State_Only()
    {
        var c = NewController();
        ManualLine existing = Create(c, A, B);

        c.ActivateTool(ManualDrawingKind.Line);
        Assert.True(c.CancelInteraction());
        Assert.Equal(ManualDrawingState.Idle, c.State);

        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(A, 0);
        c.SetPreview(B);
        Assert.True(c.CancelInteraction());
        Assert.Null(c.PendingFirst);
        Assert.Null(c.Preview);
        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Same(existing, Assert.Single(c.Objects));
        Assert.False(c.CancelInteraction());
    }

    [Fact]
    public void Line_Math_Exposes_Slope_Level_And_Vertical_Lines()
    {
        var c = NewController();
        ManualLine line = Create(
            c,
            new ChartPoint(0, 100_000_000_000L),
            new ChartPoint(10_000_000_000L, 120_000_000_000L));

        Assert.Equal(2.0, line.SlopePerSecond!.Value, 9);
        Assert.Equal(110.0, line.PriceAt(5_000_000_000L)!.Value, 9);
        Assert.Null(line.PriceAt(11_000_000_000L));

        ManualLine vertical = Create(
            c,
            new ChartPoint(3_000_000_000L, 100_000_000_000L),
            new ChartPoint(3_000_000_000L, 90_000_000_000L));
        Assert.Null(vertical.SlopePerSecond);
        Assert.Null(vertical.PriceAt(3_000_000_000L));
    }

    [Fact]
    public void Hit_Test_Selects_Along_The_Whole_Segment_Within_Tolerance_Only()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);
        c.Select(null);
        Point a = ToPixel(A), b = ToPixel(B);

        foreach (double t in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
        {
            var onLine = new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            Assert.Same(line, c.HitTest(onLine, ToPixel).Object);
        }
        var near = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2 + 4);
        var far = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2 + 40);
        Assert.Same(line, c.HitTest(near, ToPixel).Object);
        Assert.Null(c.HitTest(far, ToPixel).Object);
        // Au-delà des extrémités le segment n'est pas prolongé.
        Assert.Null(c.HitTest(new Point(b.X + 80, b.Y), ToPixel).Object);
    }

    [Fact]
    public void Control_Points_Have_Priority_Only_For_The_Selected_Line()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);

        Assert.Equal(0, c.HitTest(ToPixel(A), ToPixel).ControlPoint);
        Assert.Equal(1, c.HitTest(ToPixel(B), ToPixel).ControlPoint);

        c.Select(null);
        ManualDrawingHit unselected = c.HitTest(ToPixel(A), ToPixel);
        Assert.Same(line, unselected.Object);
        Assert.False(unselected.IsControlPoint);
    }

    [Fact]
    public void Overlapping_Lines_Resolve_To_The_Most_Recent_One()
    {
        var c = NewController();
        ManualLine older = Create(c, A, B);
        ManualLine newer = Create(c, A, B);
        c.Select(null);

        Assert.Same(newer, c.HitTest(new Point(ToPixel(A).X + 1, ToPixel(A).Y - 0.5), ToPixel).Object);
        Assert.NotSame(older, newer);
    }

    [Fact]
    public void Thicker_Lines_Widen_The_Hit_Tolerance_But_Not_The_Coordinates()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);
        c.Select(null);
        Point a = ToPixel(A), b = ToPixel(B);
        var probe = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2 + 9);
        Assert.Null(c.HitTest(probe, ToPixel).Object);

        c.SetStroke(line, line.Stroke with { Thickness = 20 });

        Assert.Same(line, c.HitTest(probe, ToPixel).Object);
        Assert.Equal(A, line.First);
        Assert.Equal(B, line.Second);
    }

    [Fact]
    public void Dragging_Moves_Only_The_Grabbed_End_And_Keeps_The_Identity()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);
        Guid id = line.Id;
        var moved = new ChartPoint(2_000_000_000L, 111_000_000_000L);

        Assert.True(c.BeginDrag(line, 0));
        Assert.Equal(ManualDrawingState.Dragging, c.State);
        Assert.True(c.UpdateDrag(moved));
        Assert.True(c.EndDrag());

        Assert.Equal(moved, line.First);
        Assert.Equal(B, line.Second);
        Assert.Equal(id, line.Id);
        Assert.Single(c.Objects);

        Assert.True(c.BeginDrag(line, 1));
        c.UpdateDrag(A);
        c.EndDrag();
        Assert.Equal(moved, line.First);
        Assert.Equal(A, line.Second);
    }

    [Fact]
    public void Cancelling_A_Drag_Restores_The_Original_Point()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);

        c.BeginDrag(line, 1);
        c.UpdateDrag(new ChartPoint(9, 9));
        Assert.True(c.CancelInteraction());

        Assert.Equal(B, line.Second);
        Assert.Equal(ManualDrawingState.Idle, c.State);
    }

    [Fact]
    public void Style_Changes_Never_Touch_Geometry_Or_Identity()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);
        Guid id = line.Id;

        var red = Avalonia.Media.Color.FromRgb(255, 0, 0);
        c.SetStroke(line, line.Stroke with { Color = red, Thickness = 5, Pattern = StrokePattern.Dotted });

        Assert.Equal(red, line.Stroke.Color);
        Assert.Equal(5, line.Stroke.Thickness);
        Assert.Equal(StrokePattern.Dotted, line.Stroke.Pattern);
        Assert.Equal(A, line.First);
        Assert.Equal(B, line.Second);
        Assert.Equal(id, line.Id);
    }

    [Fact]
    public void Only_The_Targeted_Line_Is_Restyled()
    {
        var c = NewController();
        ManualLine one = Create(c, A, B);
        ManualLine two = Create(c, A, B);

        c.SetStroke(one, one.Stroke with { Thickness = 4 });

        Assert.Equal(4, one.Stroke.Thickness);
        Assert.Equal(ManualStroke.Default, two.Stroke);
    }

    [Fact]
    public void Delete_Removes_Only_The_Target_And_Clears_Selection()
    {
        var c = NewController();
        ManualLine keep = Create(c, A, B);
        ManualLine remove = Create(c, A, B);

        Assert.True(c.DeleteSelected());

        Assert.Same(keep, Assert.Single(c.Objects));
        Assert.Null(c.Selected);
        Assert.DoesNotContain(remove, c.Objects);
        Assert.False(c.DeleteSelected());   // rien de sélectionné : aucune suppression
        Assert.Single(c.Objects);
    }

    [Fact]
    public void Delete_Refuses_Objects_Outside_The_Manual_Collection()
    {
        var c = NewController();
        Create(c, A, B);
        var foreign = new ManualLine(Guid.NewGuid(), "nq", A, B, 0, ManualStroke.Default);

        Assert.False(c.Delete(foreign));
        Assert.False(c.Delete(null));
        Assert.Single(c.Objects);
    }

    [Fact]
    public void Delete_Is_Refused_While_Drawing_Or_Dragging()
    {
        var c = NewController();
        ManualLine line = Create(c, A, B);
        c.BeginDrag(line, 0);

        Assert.False(c.Delete(line));
        Assert.Single(c.Objects);
    }

    [Fact]
    public void Contexts_Keep_Their_Own_Lines_And_Reset_Temporary_State()
    {
        var c = NewController();
        Create(c, A, B);
        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(A, 0);

        Assert.True(c.SetContext("es"));
        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Null(c.PendingFirst);
        Assert.Null(c.Selected);
        Assert.Empty(c.Objects);

        c.SetContext("nq");
        Assert.Single(c.Objects);
        Assert.False(c.SetContext("nq"));
    }

    [Fact]
    public void Only_Drawing_Or_Dragging_Accepts_Snap()
    {
        var c = NewController();
        Assert.False(c.AcceptsSnap);
        c.ActivateTool(ManualDrawingKind.Line);
        Assert.True(c.AcceptsSnap);
        c.CancelInteraction();
        ManualLine line = Create(c, A, B);
        Assert.False(c.AcceptsSnap);
        c.BeginDrag(line, 0);
        Assert.True(c.AcceptsSnap);
    }

    // ---- Modificateurs ----
    [Fact]
    public void Both_Ctrl_Keys_Are_Tracked_Independently()
    {
        var m = new ChartModifierTracker();

        Assert.True(m.OnKeyDown(Key.LeftCtrl, KeyModifiers.Control));
        Assert.False(m.OnKeyDown(Key.RightCtrl, KeyModifiers.Control));
        Assert.False(m.OnKeyUp(Key.LeftCtrl, KeyModifiers.Control));
        Assert.True(m.IsControlDown);
        Assert.True(m.OnKeyUp(Key.RightCtrl, KeyModifiers.None));
        Assert.False(m.IsControlDown);
    }

    [Fact]
    public void Real_Pointer_Modifiers_Override_A_Stale_State()
    {
        var m = new ChartModifierTracker();
        m.OnKeyDown(Key.LeftCtrl, KeyModifiers.Control);

        Assert.True(m.SyncFromModifiers(KeyModifiers.None));
        Assert.False(m.IsControlDown);
        Assert.True(m.SyncFromModifiers(KeyModifiers.Control));
        Assert.True(m.IsControlDown);
    }

    [Fact]
    public void Focus_Loss_Resets_Ctrl()
    {
        var m = new ChartModifierTracker();
        m.OnKeyDown(Key.LeftCtrl, KeyModifiers.Control);
        m.OnKeyDown(Key.RightCtrl, KeyModifiers.Control);

        Assert.True(m.Reset());
        Assert.False(m.IsControlDown);
    }
}
