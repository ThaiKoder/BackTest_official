using Avalonia;
using Avalonia.Media;
using BacktestApp.Controls;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class ManualRectangleTests
{
    private const long F = 1_000_000_000L;
    private static ChartPoint P(long seconds, long price) => new(seconds * F, price * F);

    private static ManualDrawingController NewController()
    {
        var c = new ManualDrawingController();
        c.SetContext("nq");
        return c;
    }

    private static ManualRectangle CreateRect(ManualDrawingController c, ChartPoint a, ChartPoint b)
    {
        c.ActivateTool(ManualDrawingKind.Rectangle);
        Assert.Null(c.CommitPoint(a, 0));
        return Assert.IsType<ManualRectangle>(c.CommitPoint(b, 7));
    }

    // Pixel = (secondes * 10, 1000 - prix * 10)
    private static Point ToPixel(ChartPoint p) => new(p.TimestampNs / 1e8, 1000 - p.PriceFixed / 1e8);

    [Theory]
    [InlineData(10, 100, 20, 120)]   // haut-gauche -> bas-droite : (x1<x2, y1<y2 en prix) bas-gauche -> haut-droite
    [InlineData(20, 120, 10, 100)]   // opposé
    [InlineData(20, 100, 10, 120)]
    [InlineData(10, 120, 20, 100)]
    public void Any_Creation_Direction_Yields_The_Same_Normalised_Limits(long t1, long p1, long t2, long p2)
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(t1, p1), P(t2, p2));

        Assert.Equal(10 * F, r.StartTimestampNs);
        Assert.Equal(20 * F, r.EndTimestampNs);
        Assert.Equal(120 * F, r.HighFixed);
        Assert.Equal(100 * F, r.LowFixed);
        Assert.Equal(P(10, 120), r.ControlPoint(ManualRectangle.TopLeft));
        Assert.Equal(P(20, 120), r.ControlPoint(ManualRectangle.TopRight));
        Assert.Equal(P(10, 100), r.ControlPoint(ManualRectangle.BottomLeft));
        Assert.Equal(P(20, 100), r.ControlPoint(ManualRectangle.BottomRight));
    }

    [Fact]
    public void Creation_Leaves_The_Tool_Selects_The_Rectangle_And_Stores_Defaults()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));

        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Null(c.ActiveTool);
        Assert.Same(r, c.Selected);
        Assert.Equal(7, r.CreatedAtDataTimestampNs);
        Assert.Equal(ChartObjectOrigin.Manual, r.Origin);
        Assert.Equal(4, r.ControlPointCount);
        Assert.Equal(0.15, r.Fill.Opacity);              // même convention que les patterns
        Assert.Equal(Colors.White, r.Text.Color);
        Assert.False(r.Text.HasContent);
    }

    [Fact]
    public void Preview_Is_A_Single_Temporary_Object_Reused_As_The_Final_Rectangle()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Rectangle);
        c.CommitPoint(P(10, 100), 0);
        ManualObject preview = c.PreviewObject!;

        c.SetPreview(P(30, 90));
        c.SetPreview(P(5, 130));
        Assert.Same(preview, c.PreviewObject);
        Assert.Empty(c.Objects);                          // jamais dans la collection définitive
        var r = Assert.IsType<ManualRectangle>(preview);
        Assert.Equal(5 * F, r.StartTimestampNs);          // franchissement du premier point géré
        Assert.Equal(10 * F, r.EndTimestampNs);

        Assert.Same(preview, c.CommitPoint(P(5, 130), 0));
    }

    [Theory]
    [InlineData(10, 120)]  // même instant : largeur nulle
    [InlineData(20, 100)]  // même prix : hauteur nulle
    [InlineData(10, 100)]  // même point
    public void Zero_Width_Or_Height_Is_Never_Created(long t, long p)
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Rectangle);
        c.CommitPoint(P(10, 100), 0);

        Assert.Null(c.CommitPoint(P(t, p), 0));
        Assert.Empty(c.Objects);
        Assert.Equal(ManualDrawingState.DrawingAwaitingSecondPoint, c.State);
    }

    [Fact]
    public void A_Very_Small_Rectangle_Is_Valid()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Rectangle);
        c.CommitPoint(new ChartPoint(1, 1), 0);

        Assert.IsType<ManualRectangle>(c.CommitPoint(new ChartPoint(2, 2), 0));
    }

    [Fact]
    public void Cancel_Discards_The_Preview_Without_Touching_Existing_Objects()
    {
        var c = NewController();
        ManualRectangle existing = CreateRect(c, P(10, 100), P(20, 120));
        c.ActivateTool(ManualDrawingKind.Rectangle);
        c.CommitPoint(P(30, 100), 0);

        Assert.True(c.CancelInteraction());

        Assert.Null(c.PreviewObject);
        Assert.Null(c.ActiveTool);
        Assert.Same(existing, Assert.Single(c.Objects));
    }

    [Fact]
    public void Switching_Tool_Abandons_The_Previous_Drawing()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Rectangle);
        c.CommitPoint(P(10, 100), 0);

        c.ActivateTool(ManualDrawingKind.Line);

        Assert.Equal(ManualDrawingKind.Line, c.ActiveTool);
        Assert.Equal(ManualDrawingState.DrawingAwaitingFirstPoint, c.State);
        Assert.Null(c.PendingFirst);
        Assert.Null(c.PreviewObject);
        Assert.Empty(c.Objects);
    }

    [Theory]
    [InlineData(ManualRectangle.TopLeft)]
    [InlineData(ManualRectangle.TopRight)]
    [InlineData(ManualRectangle.BottomLeft)]
    [InlineData(ManualRectangle.BottomRight)]
    public void Dragging_A_Corner_Keeps_The_Opposite_Corner_Fixed_And_Moves_The_Adjacent_Ones(int corner)
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));
        ChartPoint opposite = r.ControlPoint(3 - corner);
        ChartPoint start = r.ControlPoint(corner);
        // Déplacement vers l'extérieur dans la direction du coin, sans franchissement.
        var target = new ChartPoint(
            start.TimestampNs + (start.TimestampNs > opposite.TimestampNs ? 5 * F : -5 * F),
            start.PriceFixed + (start.PriceFixed > opposite.PriceFixed ? 7 * F : -7 * F));

        Assert.True(c.BeginDrag(r, corner));
        c.UpdateDrag(target);
        c.EndDrag();

        Assert.Equal(target, r.ControlPoint(corner));
        Assert.Equal(opposite, r.ControlPoint(3 - corner));
        // Les coins adjacents partagent une limite avec chacun des deux.
        int adjacentA = corner ^ 1, adjacentB = corner ^ 2;
        AdjacentOf(target, opposite, r, adjacentA);
        AdjacentOf(target, opposite, r, adjacentB);
        Assert.True(r.IsGeometryValid);
        Assert.NotEqual(adjacentA, adjacentB);
    }

    private static void AdjacentOf(ChartPoint moved, ChartPoint opposite, ManualRectangle r, int index)
    {
        // Chaque coin adjacent combine une coordonnée du coin déplacé et une du coin opposé.
        ChartPoint p = r.ControlPoint(index);
        bool a = p.TimestampNs == moved.TimestampNs && p.PriceFixed == opposite.PriceFixed;
        bool b = p.TimestampNs == opposite.TimestampNs && p.PriceFixed == moved.PriceFixed;
        Assert.True(a || b);
    }

    [Theory]
    [InlineData(5, 130)]   // franchissement horizontal seul : gauche du coin opposé
    [InlineData(25, 90)]   // franchissement vertical seul : sous le coin opposé
    [InlineData(5, 90)]    // les deux
    public void Crossing_The_Opposite_Corner_Renormalises_Without_Moving_The_Anchor(long seconds, long price)
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));
        // Coin haut-droit saisi : l'ancre est le coin bas-gauche (10, 100).
        c.BeginDrag(r, ManualRectangle.TopRight);

        c.UpdateDrag(P(seconds, price));

        Assert.True(r.StartTimestampNs <= r.EndTimestampNs);
        Assert.True(r.LowFixed <= r.HighFixed);
        Assert.Equal(P(10, 100), ClosestCornerTo(r, P(10, 100)));   // l'ancre est toujours un coin
        Assert.Contains(P(seconds, price), Corners(r));             // le coin manipulé suit la souris
        Assert.Equal(ManualDrawingState.Dragging, c.State);
        Assert.Equal(ManualRectangle.TopRight, c.DraggedControlPoint);
    }

    [Fact]
    public void Dragging_Back_And_Forth_Across_The_Anchor_Never_Jumps()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));
        c.BeginDrag(r, ManualRectangle.TopRight);

        foreach (var (s, p) in new[] { (15L, 110L), (5L, 110L), (5L, 90L), (15L, 90L), (25L, 130L) })
        {
            c.UpdateDrag(P(s, p));
            Assert.Contains(P(10, 100), Corners(r));
            Assert.Contains(P(s, p), Corners(r));
        }
        c.EndDrag();
        Assert.Equal((10 * F, 25 * F, 130 * F, 100 * F), (r.StartTimestampNs, r.EndTimestampNs, r.HighFixed, r.LowFixed));
    }

    [Fact]
    public void Ending_A_Drag_On_A_Degenerate_Geometry_Restores_The_Previous_Rectangle()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));
        c.BeginDrag(r, ManualRectangle.TopRight);
        c.UpdateDrag(P(10, 130));        // largeur nulle

        Assert.False(r.IsGeometryValid);
        c.EndDrag();

        Assert.True(r.IsGeometryValid);
        Assert.Equal((10 * F, 20 * F, 120 * F, 100 * F), (r.StartTimestampNs, r.EndTimestampNs, r.HighFixed, r.LowFixed));
    }

    [Fact]
    public void Cancelling_A_Drag_Restores_The_Original_Geometry()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(20, 120));
        c.BeginDrag(r, ManualRectangle.BottomLeft);
        c.UpdateDrag(P(40, 50));

        Assert.True(c.CancelInteraction());

        Assert.Equal((10 * F, 20 * F, 120 * F, 100 * F), (r.StartTimestampNs, r.EndTimestampNs, r.HighFixed, r.LowFixed));
    }

    [Fact]
    public void Mathematical_Characteristics_Ignore_Style_And_Text()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(70, 120));
        Assert.Equal(60 * F, r.DurationNs);
        Assert.Equal(20 * F, r.HeightFixed);
        Assert.Equal(20.0, r.HeightPrice);
        Assert.Equal(110.0, r.MidpointPrice);
        Assert.Equal(120.0, r.HighPrice);
        Assert.Equal(100.0, r.LowPrice);

        c.SetStroke(r, r.Stroke with { Thickness = 5, Color = Colors.Red });
        c.SetFill(r, new ManualFill(Colors.Green, 1));
        c.SetText(r, new ManualText("Order Block", Colors.Yellow));

        Assert.Equal((60 * F, 20 * F, 110.0), (r.DurationNs, r.HeightFixed, r.MidpointPrice));
    }

    [Fact]
    public void Style_Is_Per_Object_And_Capabilities_Are_Respected()
    {
        var c = NewController();
        ManualRectangle a = CreateRect(c, P(10, 100), P(20, 120));
        ManualRectangle b = CreateRect(c, P(30, 100), P(40, 120));
        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(P(1, 1), 0);
        var line = Assert.IsType<ManualLine>(c.CommitPoint(P(5, 5), 0));

        Assert.True(c.SetStroke(a, a.Stroke with { Color = Colors.Red, Pattern = StrokePattern.Dashed }));
        Assert.True(c.SetFill(a, a.Fill with { Color = Colors.Orange, Opacity = 0.5 }));
        Assert.True(c.SetText(a, a.Text with { Content = "FVG" }));
        Assert.True(c.SetText(a, a.Text with { Color = Colors.Yellow }));

        Assert.Equal(ManualStroke.Default, b.Stroke);
        Assert.Equal(ManualFill.Default, b.Fill);
        Assert.Equal(ManualText.Default, b.Text);
        Assert.Equal(ManualStroke.Default, line.Stroke);
        Assert.Equal(("FVG", Colors.Yellow), (a.Text.Content, a.Text.Color));   // la couleur survit au changement de contenu
        Assert.Equal(Colors.Red, a.Stroke.Color);                              // contour indépendant du fond
        Assert.False(c.SetFill(line, ManualFill.Default));                     // une ligne n'a pas de fond
        Assert.False(c.SetText(line, ManualText.Default));
    }

    [Fact]
    public void Hit_Test_Distinguishes_Border_Interior_And_Corners()
    {
        var c = NewController();
        ManualRectangle r = CreateRect(c, P(10, 100), P(50, 140));   // pixels x 100..500, y -400..0 -> décalé
        c.Select(null);
        Point tl = ToPixel(r.ControlPoint(0)), br = ToPixel(r.ControlPoint(3));
        var rect = new Rect(tl, br);

        Assert.Same(r, c.HitTest(new Point(rect.Center.X, rect.Top + 2), ToPixel).Object);    // bordure
        Assert.Same(r, c.HitTest(new Point(rect.Left + 3, rect.Center.Y), ToPixel).Object);
        Assert.Same(r, c.HitTest(rect.Center, ToPixel).Object);                                // intérieur
        Assert.Null(c.HitTest(new Point(rect.Right + 40, rect.Center.Y), ToPixel).Object);
        Assert.Null(c.HitTest(new Point(rect.Center.X, rect.Bottom + 40), ToPixel).Object);

        c.Select(r);
        for (int i = 0; i < 4; i++)
        {
            ManualDrawingHit hit = c.HitTest(ToPixel(r.ControlPoint(i)), ToPixel);
            Assert.True(hit.IsControlPoint);
            Assert.Equal(i, hit.ControlPoint);
        }
    }

    [Fact]
    public void A_Line_Inside_A_Rectangle_Stays_Selectable_And_Interior_Is_Weaker_Than_Strokes()
    {
        var c = NewController();
        ManualRectangle big = CreateRect(c, P(10, 100), P(90, 180));
        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(P(30, 120), 0);
        var line = Assert.IsType<ManualLine>(c.CommitPoint(P(70, 160), 0));
        c.Select(null);
        Point a = ToPixel(line.First), b = ToPixel(line.Second);
        var onLine = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);

        Assert.Same(line, c.HitTest(onLine, ToPixel).Object);                   // trait prioritaire sur la surface
        Assert.Same(big, c.HitTest(new Point(onLine.X + 60, onLine.Y), ToPixel).Object);
    }

    [Fact]
    public void Overlapping_Rectangles_Resolve_Deterministically_To_The_Most_Recent_Border()
    {
        var c = NewController();
        ManualRectangle older = CreateRect(c, P(10, 100), P(50, 140));
        ManualRectangle newer = CreateRect(c, P(10, 100), P(50, 140));
        c.Select(null);
        Point tl = ToPixel(older.ControlPoint(0));

        Assert.Same(newer, c.HitTest(new Point(tl.X + 40, tl.Y + 1), ToPixel).Object);
    }

    [Fact]
    public void Delete_Removes_The_Rectangle_With_Its_Text_And_Selection_And_Spares_Others()
    {
        var c = NewController();
        ManualRectangle keep = CreateRect(c, P(10, 100), P(20, 120));
        ManualRectangle target = CreateRect(c, P(30, 100), P(40, 120));
        c.SetText(target, new ManualText("à supprimer", Colors.White));

        Assert.True(c.DeleteSelected());

        Assert.Same(keep, Assert.Single(c.Objects));
        Assert.Null(c.Selected);
        Assert.False(c.DeleteSelected());
    }

    [Fact]
    public void Text_Origin_Is_Centred_Under_The_Bottom_Border()
    {
        var rect = new Rect(100, 50, 200, 80);

        Point origin = ManualObjectRenderer.TextOrigin(rect, strokeThickness: 2, textWidth: 60);

        Assert.Equal(200 - 30, origin.X);
        Assert.True(origin.Y > rect.Bottom);
        Assert.Equal(rect.Bottom + 1 + 4, origin.Y);
        // Le décalage suit la géométrie : un rectangle plus large décale le centre, pas l'espacement.
        Point wider = ManualObjectRenderer.TextOrigin(new Rect(100, 50, 400, 80), 2, 60);
        Assert.Equal(300 - 30, wider.X);
        Assert.Equal(origin.Y, wider.Y);
    }

    private static ChartPoint[] Corners(ManualRectangle r) =>
        [r.ControlPoint(0), r.ControlPoint(1), r.ControlPoint(2), r.ControlPoint(3)];

    private static ChartPoint ClosestCornerTo(ManualRectangle r, ChartPoint p) =>
        Corners(r).Single(corner => corner == p);
}
